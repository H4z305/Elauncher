using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Scanner.Sources;
using EmilyLauncher.Modules.Services;

namespace EmilyLauncher.Modules.Scanner;

/// <param name="Exe">What starts it. Kept as it is, with its arguments, because an updater stub must stay the way in.</param>
/// <param name="File">The real program file (or its folder), or "" when it could not be found.</param>
/// <param name="Helper">A runtime, driver, updater or uninstaller: hidden until asked for.</param>
/// <param name="Suggested">Worth ticking for somebody who sees this list for the first time.</param>
public sealed record ProgramRecord(
    string Key,
    string Name,
    string Publisher,
    string Exe,
    string Args,
    string Kind,
    string[] Sources,
    string? WingetId,
    string? Aumid,
    string SuggestedCat,
    string[] Tags,
    bool InCatalog = false,
    bool RecentStartMenu = false,
    string File = "",
    bool Helper = false,
    bool Suggested = false,
    bool IsMicrosoft = false);

public interface IProgramSource
{
    string Id { get; }
    Task<IReadOnlyList<ProgramRecord>> ScanAsync(CancellationToken ct);
}

public sealed record ProgramScanOptions(
    bool IncludeWinget = true,
    bool IncludeRepos = true,
    IReadOnlyList<string>? ExtraDevRoots = null);

public sealed record ProgramScanResult(
    IReadOnlyList<ProgramRecord> Items,
    IReadOnlyDictionary<string, long> TimingsMs,
    long TotalMs);

internal sealed partial class ProgramScanner : ILauncherModule
{
    public string Id => "scanner";
    public string Name => "Program scanner";
    public bool Optional => false;
    public bool DefaultEnabled => true;

    private static readonly HashSet<string> GenericHostExes = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "conhost.exe",
        "msiexec.exe", "rundll32.exe", "wscript.exe", "cscript.exe", "javaw.exe", "java.exe",
    };

    private static readonly HttpClient LocalProbeHttp = new() { Timeout = TimeSpan.FromMilliseconds(800) };

    [GeneratedRegex(@"\s+(?:v?\d+(?:\.\d+)+(?:\s|$).*|\((?:x64|x86|64-bit|32-bit|user)\))$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionSuffixRegex();

    private ModuleContext? _ctx;
    private Func<IReadOnlyList<(PackCategoryRule Rule, Dictionary<string, string> Vars)>>? _getPackRules;
    private readonly IReadOnlyList<IProgramSource>? _customSources;

    public ProgramScanner(
        IReadOnlyList<IProgramSource>? customSources = null,
        Func<IReadOnlyList<(PackCategoryRule Rule, Dictionary<string, string> Vars)>>? getPackRules = null)
    {
        _customSources = customSources;
        _getPackRules = getPackRules;
    }

    public void SetPackRulesProvider(Func<IReadOnlyList<(PackCategoryRule Rule, Dictionary<string, string> Vars)>> provider) =>
        _getPackRules = provider;

    public Task StartAsync(ModuleContext ctx, CancellationToken ct)
    {
        _ctx = ctx;
        return Task.CompletedTask;
    }

    public Task StopAsync() => Task.CompletedTask;

    public async Task<object?> HandleAsync(string verb, JsonElement args, CancellationToken ct)
    {
        switch (verb)
        {
            case "scan":
            {
                bool includeWinget = args.TryGetProperty("includeWinget", out var iw) && iw.ValueKind == JsonValueKind.True;
                var extraRoots = new List<string>();
                if (args.TryGetProperty("devRoots", out var dr) && dr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in dr.EnumerateArray())
                        if (el.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(el.GetString()))
                            extraRoots.Add(el.GetString()!);
                }

                var cfg = _ctx?.Config();
                var res = await ScanAsync(new ProgramScanOptions(includeWinget, true, extraRoots), cfg, ct).ConfigureAwait(false);
                return new
                {
                    @event = "scanDone",
                    items = res.Items,
                    timingsMs = res.TimingsMs,
                    totalMs = res.TotalMs,
                    includeWinget,
                };
            }

            case "addSelected":
            {
                if (_ctx is null) return new { ok = false, message = "Scanner not initialized." };
                if (!args.TryGetProperty("items", out var itemsEl) || itemsEl.ValueKind != JsonValueKind.Array)
                    return new { ok = false, message = "No items provided." };

                var cfg = _ctx.Config();
                int added = AddSelectedToCatalog(cfg, itemsEl);
                if (added > 0) _ctx.Save();
                return new
                {
                    @event = "added",
                    ok = true,
                    added,
                    config = cfg,
                };
            }

            // An app moved: what on this PC could it be now?
            case "findAgain":
            {
                var id = args.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? idEl.GetString() : "";
                var entry = _ctx?.Config().Apps.FirstOrDefault(a => a.Id == id);
                if (entry is null) return new { @event = "foundAgain", id, matches = Array.Empty<object>() };
                var scan = await ScanAsync(new ProgramScanOptions(false, false), null, ct).ConfigureAwait(false);
                return new
                {
                    @event = "foundAgain",
                    id,
                    matches = Matches(entry, scan.Items).Select(r => new { name = r.Name, exe = r.Exe, args = r.Args, file = r.File, kind = r.Kind }).ToList(),
                };
            }

            case "detectAi":
                return await DetectAiConnectionsAsync(ct).ConfigureAwait(false);

            case "detectPkgManagers":
                return new { @event = "pkgManagers", sources = DetectPackageManagers() };

            case "categorizeAi":
                return await CategorizeScanItemsWithAiAsync(args, ct).ConfigureAwait(false);

            case "uninstallInspect":
            {
                string S(string k) => args.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() ?? "" : "";
                var name = S("name");
                var target = CleanUninstaller.InspectTarget(name, S("exe"), S("publisher"), S("wingetId"), S("aumid"), S("kind"));
                // Another name than the one clicked, or the same name in another place: ask before anything else happens.
                bool sure = !target.PathDiffers &&
                    NormalizeName(ShortName(target.DisplayName)) == NormalizeName(ShortName(name));
                _uninstall = new UninstallSession(name, target) { Confirmed = sure };
                return UninstallReply("uninstallInfo", _uninstall);
            }

            // From here on everything is about the program found above. It is never searched for again: once it is
            // uninstalled, a second search would find the next program with a similar name.
            case "uninstallConfirm":
            case "uninstallRescan":
            {
                if (SessionOf(args) is not { } session) return SessionLost;
                if (verb == "uninstallConfirm") session.Confirmed = true;
                return UninstallReply("uninstallInfo", session);
            }

            case "uninstallRun":
            {
                if (SessionOf(args) is not { } session) return SessionLost;
                if (!session.Confirmed) return UninstallReply("uninstallInfo", session);
                bool quiet = args.TryGetProperty("quiet", out var qEl) && qEl.ValueKind == JsonValueKind.True;
                var (ok, code, hasCmd, msg) = await PcEdge.Uninstaller(session.Target, quiet, ct).ConfigureAwait(false);
                return UninstallReply("uninstallRan", session, new { ok, exitCode = code, hasCommand = hasCmd, message = msg });
            }

            case "uninstallClean":
            {
                if (SessionOf(args) is not { } session) return SessionLost;
                if (!session.Confirmed) return UninstallReply("uninstallInfo", session);
                string S(string k) => args.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() ?? "" : "";
                var appId = S("appId");
                bool removeFromCatalog = args.TryGetProperty("removeFromCatalog", out var rEl) && rEl.ValueKind == JsonValueKind.True;

                // The page names items by ID only. They must be from the list it was shown, and a fresh look must still find them.
                var wanted = new HashSet<string>(StringComparer.Ordinal);
                if (args.TryGetProperty("ids", out var idsEl) && idsEl.ValueKind == JsonValueKind.Array)
                    foreach (var el in idsEl.EnumerateArray())
                        if (el.ValueKind == JsonValueKind.String) wanted.Add(el.GetString()!);
                var shown = session.Items.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
                var now = CleanUninstaller.Scan(session.Target, KnownExes());
                var fresh = now.Items;
                // What goes is what was shown. If the program is back, or an item is no longer the same, the user gets the new list first.
                if (wanted.Count > 0 && (now.Gone != session.Gone ||
                    session.Items.Any(was => wanted.Contains(was.Id) && fresh.FirstOrDefault(i => i.Id == was.Id) is { } it && !it.IsAsShown(was))))
                    return UninstallReply("uninstallInfo", session, new { changed = true });
                var items = fresh.Where(i => wanted.Contains(i.Id) && shown.Contains(i.Id)).ToList();
                var found = items.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);

                var outcomes = (await CleanUninstaller.CleanResiduesAsync(items, session.Target.DisplayName, ct).ConfigureAwait(false))
                    .Concat(wanted.Where(id => !found.Contains(id)).Select(id => new CleanOutcomeItem(id, "", id, false, "Left alone: it is not in the current list."))).ToList();
                int okCount = outcomes.Count(o => o.Ok);
                int failCount = outcomes.Count(o => !o.Ok);

                bool removed = false;
                if (removeFromCatalog && _ctx is not null && appId.Length > 0)
                {
                    removed = _ctx.Config().Apps.RemoveAll(a => a.Id.Equals(appId, StringComparison.OrdinalIgnoreCase)) > 0;
                    if (removed) _ctx.Save();
                }

                bool backedUp = outcomes.Any(o => o.Ok && (o.Id.StartsWith("reg", StringComparison.Ordinal) || o.Kind == "task"));
                return UninstallReply("uninstallCleaned", session, new
                {
                    ok = failCount == 0,
                    okCount,
                    failCount,
                    outcomes,
                    removedFromCatalog = removed,
                    config = removed ? _ctx?.Config() : null,
                    backupDir = backedUp ? CleanUninstaller.BackupDir : "",
                });
            }

            case "uninstallOpenRevo":
            {
                var revo = CleanUninstaller.DetectRevoPath();
                if (string.IsNullOrWhiteSpace(revo))
                    return new { @event = "uninstallRevoOpened", ok = false, message = "Revo Uninstaller was not found on this PC." };
                Process.Start(new ProcessStartInfo(revo) { UseShellExecute = true })?.Dispose();
                return new { @event = "uninstallRevoOpened", ok = true, message = "Opened Revo Uninstaller (app name copied to clipboard)." };
            }

            case "startupList":
                return new { @event = "startupList", ok = true, items = CleanUninstaller.ScanAllStartupEntries() };

            case "startupSet":
            {
                var id = args.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? idEl.GetString() : "";
                bool on = args.TryGetProperty("on", out var onEl) && onEl.ValueKind == JsonValueKind.True;
                var entry = CleanUninstaller.ScanAllStartupEntries().FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                if (entry is null)
                    return new { @event = "startupSet", ok = false, message = "Startup entry no longer exists.", allStartup = CleanUninstaller.ScanAllStartupEntries() };
                var (ok, message) = await CleanUninstaller.SwitchStartupAsync(entry, on, ct).ConfigureAwait(false);
                return new { @event = "startupSet", ok, message, allStartup = CleanUninstaller.ScanAllStartupEntries() };
            }
        }

        return new { error = $"Unknown scanner verb '{verb}'." };
    }

    // ------------------------------------------------------------------ clean uninstall: one program at a time

    private sealed class UninstallSession(string asked, UninstallTargetInfo target)
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public string Asked { get; } = asked;
        public UninstallTargetInfo Target { get; } = target;
        public bool Confirmed { get; set; }
        public bool Gone { get; set; }
        public IReadOnlyList<ResidueItem> Items { get; set; } = [];
    }

    private UninstallSession? _uninstall;

    private static object SessionLost => new { error = "This list is out of date. Open Clean Uninstall again." };

    private UninstallSession? SessionOf(JsonElement args) =>
        _uninstall is { } s && args.TryGetProperty("session", out var id) && id.ValueKind == JsonValueKind.String && id.GetString() == s.Id ? s : null;

    private IEnumerable<string> KnownExes() =>
        _ctx?.Config().Apps.Where(a => a.Kind == "app").Select(a => Catalog.Expand(a.Path)).Where(Path.IsPathRooted).ToList() ?? [];

    /// <summary>Looks at the PC again and answers with the whole state. Until the program is confirmed, nothing is listed.</summary>
    private Dictionary<string, object?> UninstallReply(string evt, UninstallSession session, object? extra = null)
    {
        var report = session.Confirmed ? CleanUninstaller.Scan(session.Target, KnownExes()) : new ScanReport([], [], false);
        (session.Items, session.Gone) = (report.Items, report.Gone);
        var listed = report.Items.Where(i => i.Kind == "startup").Select(i => i.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var reply = new Dictionary<string, object?>
        {
            ["event"] = evt,
            ["ok"] = true,
            ["session"] = session.Id,
            ["asked"] = session.Asked,
            ["needsConfirm"] = !session.Confirmed,
            ["target"] = session.Target,
            ["gone"] = report.Gone,
            ["residues"] = report.Items,
            ["leftAlone"] = report.LeftAlone,
            ["startup"] = CleanUninstaller.ScanAllStartupEntries().Where(s => listed.Contains(s.Id) || listed.Contains("startup:" + s.ValueNameOrFile)).ToList(),
            ["revoPath"] = CleanUninstaller.DetectRevoPath() ?? "",
        };
        if (extra is not null)
            foreach (var p in extra.GetType().GetProperties()) reply[p.Name] = p.GetValue(extra);
        return reply;
    }

    internal async Task<object> CategorizeScanItemsWithAiAsync(JsonElement args, CancellationToken ct, Ai.Providers.IAskProvider? providerOverride = null)
    {
        var cfg = _ctx?.Config() ?? new Config();
        var mapped = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var aiInputs = new List<Ai.OrganizeAppInput>();
        var surrogateToRawKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var packRules = _getPackRules?.Invoke();

        if (args.TryGetProperty("items", out var arrEl) && arrEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in arrEl.EnumerateArray())
            {
                string E(string k) => el.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                var rawKey = E("key");
                var rawName = E("name");
                var rawPub = E("publisher");
                var rawExe = E("exe");
                var rawKind = E("kind");
                var rawCat = E("cat");
                var rawWinget = E("wingetId");
                var rawAumid = E("aumid");
                var name = Ai.Organizer.SanitizeField(rawName);
                var pub = Ai.Organizer.SanitizeField(rawPub);
                var kind = Ai.Organizer.SanitizeField(rawKind);
                var cat = Ai.Organizer.SanitizeField(rawCat);
                if (string.IsNullOrWhiteSpace(rawKey) || string.IsNullOrWhiteSpace(name)) continue;

                var resolvedKind = string.IsNullOrWhiteSpace(kind) ? "app" : kind;
                var localCat = Categorizer.Categorize(rawName, rawExe, "", resolvedKind, rawPub, packRules, rawWinget, rawAumid.Length > 0 ? rawAumid : null);
                if (localCat != Categorizer.Other)
                {
                    if (!localCat.Equals(cat, StringComparison.OrdinalIgnoreCase))
                        mapped[rawKey] = localCat;
                    continue;
                }

                // Never send rawKey (often "exe:c:\...") to AI; map via an opaque surrogate key instead.
                var surrogateId = $"item-{aiInputs.Count}";
                surrogateToRawKey[surrogateId] = rawKey;
                aiInputs.Add(new Ai.OrganizeAppInput(
                    surrogateId,
                    name,
                    pub,
                    resolvedKind,
                    string.IsNullOrWhiteSpace(cat) ? Categorizer.Other : cat));
            }
        }

        if (mapped.Count == 0 && aiInputs.Count == 0)
            return new { @event = "categorized", ok = true, moves = Array.Empty<object>(), error = "" };

        var cats = Ai.Organizer.BuildCategoryList(cfg, packRules);
        var aiErr = "";
        var usedProviderId = "";
        if (aiInputs.Count > 0)
        {
            var provId = args.TryGetProperty("providerId", out var pEl) && pEl.ValueKind == JsonValueKind.String
                ? (pEl.GetString() ?? "").Trim()
                : "";
            if (string.IsNullOrWhiteSpace(provId))
                provId = !string.IsNullOrWhiteSpace(cfg.Settings.Ai?.DefaultAsk)
                    ? cfg.Settings.Ai!.DefaultAsk
                    : cfg.Settings.AskBackend;
            if (string.IsNullOrWhiteSpace(provId)) provId = "ollama";

            var provider = providerOverride ?? Ai.AiHub.ResolveAskProvider(cfg, provId, null);
            if (provider is null)
            {
                aiErr = $"AI provider '{provId}' is unavailable. Pick an available provider in AI Hub.";
                if (mapped.Count == 0)
                    return new { @event = "categorized", ok = false, moves = Array.Empty<object>(), error = aiErr };
            }
            else
            {
                usedProviderId = provider.Id;
                var fakeApps = aiInputs.Select(i => new AppEntry { Id = i.Key, Name = i.Name, Cat = i.CurrentCat, Kind = i.Kind }).ToList();
                try
                {
                    foreach (var chunk in Ai.Organizer.ChunkPayload(aiInputs, 35))
                    {
                        var prompt = Ai.Organizer.SerializeSafePrompt(chunk, cats);
                        var raw = await provider.AskAsync(prompt, null, ct).ConfigureAwait(false);
                        foreach (var res in Ai.Organizer.ParseAiResponse(raw, fakeApps, cats))
                        {
                            var targetKey = surrogateToRawKey.TryGetValue(res.Key, out var origKey) ? origKey : res.Key;
                            if (!string.IsNullOrWhiteSpace(res.Cat))
                                mapped[targetKey] = res.Cat;
                        }
                    }
                }
                catch (Exception ex)
                {
                    aiErr = ex.Message;
                }
            }
        }

        var outMoves = mapped.Select(kv => new { key = kv.Key, cat = kv.Value }).ToList();
        return new { @event = "categorized", ok = string.IsNullOrEmpty(aiErr) || outMoves.Count > 0, moves = outMoves, error = aiErr, providerId = usedProviderId };
    }

    public async Task<ProgramScanResult> ScanAsync(
        ProgramScanOptions? options = null,
        Config? cfg = null,
        CancellationToken ct = default)
    {
        options ??= new ProgramScanOptions();
        var totalSw = Stopwatch.StartNew();

        var sources = _customSources ?? BuildDefaultSources(options, cfg);
        var activeSources = sources
            .Where(s => options.IncludeWinget || !string.Equals(s.Id, "winget", StringComparison.OrdinalIgnoreCase))
            .Where(s => options.IncludeRepos || !string.Equals(s.Id, "repos", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var timings = new ConcurrentDictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var buckets = new ConcurrentDictionary<string, IReadOnlyList<ProgramRecord>>(StringComparer.OrdinalIgnoreCase);

        await Task.WhenAll(activeSources.Select(async src =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var found = await src.ScanAsync(ct).ConfigureAwait(false);
                buckets[src.Id] = found;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _ctx?.Log($"scanner source {src.Id} failed", ex);
                buckets[src.Id] = Array.Empty<ProgramRecord>();
            }
            finally
            {
                sw.Stop();
                timings[src.Id] = sw.ElapsedMilliseconds;
            }
        })).ConfigureAwait(false);

        var orderedRecords = new List<ProgramRecord>();
        foreach (var src in activeSources)
        {
            if (buckets.TryGetValue(src.Id, out var list))
                orderedRecords.AddRange(list);
        }

        var packRules = _getPackRules?.Invoke();
        var located = orderedRecords.AsParallel().AsOrdered().WithDegreeOfParallelism(4).WithCancellation(ct)
            .Select(r => r.File.Length > 0 || r.Exe.Length == 0 ? r : r with { File = RealFile.Of(r.Exe, r.Args) }).ToList();
        var merged = MergeAndCategorize(located, cfg, packRules);
        totalSw.Stop();

        return new ProgramScanResult(merged, new Dictionary<string, long>(timings), totalSw.ElapsedMilliseconds);
    }

    private IReadOnlyList<IProgramSource> BuildDefaultSources(ProgramScanOptions options, Config? cfg)
    {
        var roots = new List<string>();
        if (cfg?.Settings.ScannerRoots is { Count: > 0 } savedRoots) roots.AddRange(savedRoots);
        if (options.ExtraDevRoots is { Count: > 0 } extra) roots.AddRange(extra);

        return
        [
            new StartMenuSource(),
            new RegistryUninstallSource(),
            new AppxSource(),
            new GamesSource(),
            new CliPathSource(),
            new ReposSource(() => roots.Distinct(StringComparer.OrdinalIgnoreCase).ToList()),
            new WingetSource(),
        ];
    }

    internal static IReadOnlyList<ProgramRecord> MergeAndCategorize(
        IEnumerable<ProgramRecord> records,
        Config? cfg = null,
        IReadOnlyList<(PackCategoryRule Rule, Dictionary<string, string> Vars)>? packRules = null)
    {
        var primary = new List<ProgramRecord>();
        var wingetOnly = new List<ProgramRecord>();

        foreach (var r in records)
        {
            if (r.Sources.Length == 1 && r.Sources[0] == "winget" && string.IsNullOrWhiteSpace(r.Exe))
                wingetOnly.Add(r);
            else
                primary.Add(r);
        }

        var byKey = new Dictionary<string, ProgramRecord>(StringComparer.OrdinalIgnoreCase);
        var orderedKeys = new List<string>();

        foreach (var rec in primary)
        {
            var mergeKey = ComputePrimaryMergeKey(rec);
            if (byKey.TryGetValue(mergeKey, out var existing))
            {
                byKey[mergeKey] = MergeTwo(existing, rec, mergeKey);
            }
            else
            {
                var initialized = rec with { Key = mergeKey };
                byKey[mergeKey] = initialized;
                orderedKeys.Add(mergeKey);
            }
        }

        // Windows' list of installed programs often names another file than the Start menu does. The same name is the same program.
        bool OnlyRegistry(ProgramRecord r) => r.Sources.Length == 1 && r.Sources[0] == "registry";
        string Plain(ProgramRecord r) => KnownPrograms.Key(Categorizer.Simplify(r.Name));
        var listed = orderedKeys.Where(k => !OnlyRegistry(byKey[k]) && byKey[k].Kind is "app" or "store").GroupBy(k => Plain(byKey[k])).Where(g => g.Key.Length > 1).ToDictionary(g => g.Key, g => g.First());
        foreach (var key in orderedKeys.Where(k => OnlyRegistry(byKey[k])).ToList())
        {
            if (!listed.TryGetValue(Plain(byKey[key]), out var same)) continue;
            byKey[same] = MergeTwo(byKey[same], byKey[key], same);
            byKey.Remove(key);
            orderedKeys.Remove(key);
        }

        // Attach WingetId and "winget" source tag to matching primary records.
        if (wingetOnly.Count > 0)
        {
            var index = BuildWingetLookup(orderedKeys.Select(k => byKey[k]).ToList());
            foreach (var wg in wingetOnly)
            {
                var hitKey = FindWingetMatch(wg, index, byKey);
                if (hitKey is not null && byKey.TryGetValue(hitKey, out var existing))
                    byKey[hitKey] = MergeTwo(existing, wg, hitKey);
            }
        }

        var catalogMatcher = BuildCatalogMatcher(cfg);
        var result = new List<ProgramRecord>(orderedKeys.Count);
        foreach (var key in orderedKeys)
        {
            var r = byKey[key] with { Name = byKey[key].Name.Trim() };
            if (r.File.Length > 0 && r.File.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) || r.Name == Paths.DefaultBrandName) continue;
            var facts = new ProgramFacts(r.Name, r.Exe, r.Args, r.Kind, r.Publisher, r.WingetId, r.Aumid, r.File);
            var v = Categorizer.Judge(facts, packRules);
            // A console program nobody vouches for as an app belongs with the command line tools.
            if (r.Kind == "app" && v.Why is "words" or "none" && !v.Helper && RealFile.IsConsole(r.File) == true)
            {
                r = r with { Kind = "cli" };
                v = Categorizer.Judge(facts with { Kind = "cli" }, packRules);
                if (OnlyRegistry(r)) v = v with { Helper = true };   // no Start menu entry either: a part of something else
            }
            if (r.File.Contains(@"\Package Cache\", StringComparison.OrdinalIgnoreCase)) v = v with { Helper = true };   // an installer that stayed behind
            result.Add(r with
            {
                SuggestedCat = v.Cat,
                InCatalog = catalogMatcher(r),
                Helper = v.Helper,
                Suggested = IsSuggested(r, v),
                IsMicrosoft = Categorizer.IsMicrosoftApp(r.Name, r.Exe, r.Args, r.Kind, r.Publisher, r.WingetId, r.Aumid),
            });
        }

        return result
            .OrderBy(r => Array.IndexOf(Categorizer.All, r.SuggestedCat) is >= 0 and var i ? i : int.MaxValue)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Programs a person installed and opens. Parts of Windows, helpers and command line tools are listed, but not ticked.</summary>
    private static bool IsSuggested(ProgramRecord r, Verdict v)
    {
        if (v.Helper || v.Cat is "System and drivers" or Categorizer.CommandLine || r.Kind is "cli" or "repo") return false;
        if (r.Kind == "game") return true;
        if (r.Kind == "store" && (r.Aumid ?? "").StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase)) return false;   // most came with Windows
        var windows = PcEdge.Folder(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
        if ((r.File.Length > 0 ? r.File : r.Exe).StartsWith(windows, StringComparison.OrdinalIgnoreCase)) return false;
        return r.Sources.Any(s => s is "startmenu" or "appx") || v.Known is not null;   // something without a Start menu entry is rarely opened by hand
    }

    /// <summary>The same name first, then the same program file, then the same known program.</summary>
    internal static List<ProgramRecord> Matches(AppEntry entry, IReadOnlyList<ProgramRecord> scan)
    {
        var name = NormalizeName(Categorizer.Simplify(entry.Name));
        var stem = NormalizeName(ExtractExeStem(Catalog.Expand(entry.Path)));
        var known = KnownPrograms.ByName(Categorizer.Simplify(entry.Name));
        int Rank(ProgramRecord r) =>
            NormalizeName(Categorizer.Simplify(r.Name)) == name ? 0
            : stem.Length > 2 && (NormalizeName(ExtractExeStem(r.File)) == stem || NormalizeName(ExtractExeStem(r.Exe)) == stem) ? 1
            : known is not null && KnownPrograms.ByName(Categorizer.Simplify(r.Name)) == known ? 2 : 9;
        return scan.Where(r => r.Exe.Length > 0).Select(r => (r, rank: Rank(r))).Where(x => x.rank < 9).OrderBy(x => x.rank).Take(8).Select(x => x.r).ToList();
    }

    /// <summary>Web apps share one browser file; only these arguments tell them apart.</summary>
    [GeneratedRegex(@"--app(?:-id)?=\S+", RegexOptions.IgnoreCase)]
    private static partial Regex WebAppRegex();
    internal static bool IsWebApp(string args) => WebAppRegex().IsMatch(args);

    internal static string ComputePrimaryMergeKey(ProgramRecord rec)
    {
        // The real file joins what different sources start differently: Update.exe, a shim, a link.
        var normExe = rec.Kind != "store" && rec.File.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? NormalizeExe(rec.File) : "";
        if (normExe.Length == 0) normExe = NormalizeExe(rec.Exe);
        if (!string.IsNullOrEmpty(normExe))
            return "exe:" + normExe + (WebAppRegex().Match(rec.Args) is { Success: true } web ? "|" + web.Value.ToLowerInvariant() : "");

        var aumid = !string.IsNullOrWhiteSpace(rec.Aumid)
            ? rec.Aumid.Trim().ToLowerInvariant()
            : ExtractAumid(rec.Exe, rec.Args)?.ToLowerInvariant();
        if (!string.IsNullOrEmpty(aumid))
            return "aumid:" + aumid;

        var normName = NormalizeName(rec.Name);
        var normPub = NormalizeName(rec.Publisher);
        if (!string.IsNullOrEmpty(normPub))
            return $"namepub:{normName}|{normPub}";

        return !string.IsNullOrEmpty(rec.Key) ? rec.Key.ToLowerInvariant() : $"name:{normName}|{rec.Kind}";
    }

    private static ProgramRecord MergeTwo(ProgramRecord a, ProgramRecord b, string mergeKey)
    {
        var sources = a.Sources.Concat(b.Sources).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var name = ChooseBetterName(a, b);
        var publisher = !string.IsNullOrWhiteSpace(a.Publisher) ? a.Publisher : b.Publisher;
        // What starts it, together with its own arguments. A store knows best how to start its game.
        var start = b.Kind == "game" && a.Kind != "game" || string.IsNullOrWhiteSpace(a.Exe) ? b : a;
        var (exe, args) = (start.Exe, start.Args);
        var kind = ChooseKind(a.Kind, b.Kind);
        var wingetId = !string.IsNullOrWhiteSpace(a.WingetId) ? a.WingetId : b.WingetId;
        var aumid = !string.IsNullOrWhiteSpace(a.Aumid) ? a.Aumid : b.Aumid;
        var tags = a.Tags.Concat(b.Tags).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var recent = a.RecentStartMenu || b.RecentStartMenu;

        return new ProgramRecord(
            Key: mergeKey,
            Name: name,
            Publisher: publisher,
            Exe: exe,
            Args: args,
            Kind: kind,
            Sources: sources,
            WingetId: wingetId,
            Aumid: aumid,
            SuggestedCat: a.SuggestedCat,
            Tags: tags,
            InCatalog: a.InCatalog || b.InCatalog,
            RecentStartMenu: recent,
            File: a.File.Length > 0 ? a.File : b.File);
    }

    private static string ChooseBetterName(ProgramRecord a, ProgramRecord b)
    {
        int Score(ProgramRecord r)
        {
            if (r.Sources.Contains("startmenu", StringComparer.OrdinalIgnoreCase)) return 5;
            if (r.Sources.Contains("games", StringComparer.OrdinalIgnoreCase)) return 4;
            if (r.Sources.Contains("appx", StringComparer.OrdinalIgnoreCase)) return 3;
            if (r.Sources.Contains("cli", StringComparer.OrdinalIgnoreCase)) return 2;
            if (r.Sources.Contains("registry", StringComparer.OrdinalIgnoreCase)) return 1;
            return 0;
        }
        return Score(b) > Score(a) && !string.IsNullOrWhiteSpace(b.Name) ? b.Name : a.Name;
    }

    private static string ChooseKind(string a, string b)
    {
        int Rank(string k) => k switch
        {
            "game" => 5,
            "app" => 4,
            "store" => 3,
            "cli" => 2,
            "repo" => 1,
            _ => 0,
        };
        return Rank(b) > Rank(a) ? b : a;
    }

    private sealed record WingetLookup(
        Dictionary<string, string> ByAumid,
        Dictionary<string, string> ByBaseName,
        Dictionary<string, string> ByExeStem);

    private static WingetLookup BuildWingetLookup(List<ProgramRecord> items)
    {
        var byAumid = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var byBaseName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var byExeStem = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            if (!string.IsNullOrWhiteSpace(item.Aumid))
            {
                byAumid.TryAdd(item.Aumid, item.Key);
                int bang = item.Aumid.IndexOf('!');
                if (bang > 0) byAumid.TryAdd(item.Aumid[..bang], item.Key);
            }

            var stripped = StripVersionSuffix(item.Name);
            var normStripped = NormalizeName(stripped);
            if (normStripped.Length >= 2)
                byBaseName.TryAdd(normStripped, item.Key);

            var normRaw = NormalizeName(item.Name);
            if (normRaw.Length >= 2)
                byBaseName.TryAdd(normRaw, item.Key);

            var stem = NormalizeName(ExtractExeStem(item.Exe));
            if (stem.Length >= 2)
                byExeStem.TryAdd(stem, item.Key);
        }

        return new WingetLookup(byAumid, byBaseName, byExeStem);
    }

    private static string? FindWingetMatch(
        ProgramRecord wg,
        WingetLookup lookup,
        Dictionary<string, ProgramRecord> byKey)
    {
        if (!string.IsNullOrWhiteSpace(wg.Aumid))
        {
            if (lookup.ByAumid.TryGetValue(wg.Aumid, out var k)) return k;
        }

        var strippedName = NormalizeName(StripVersionSuffix(wg.Name));
        if (strippedName.Length >= 2 && lookup.ByBaseName.TryGetValue(strippedName, out var byNameKey))
            return byNameKey;

        var rawName = NormalizeName(wg.Name);
        if (rawName.Length >= 2 && lookup.ByBaseName.TryGetValue(rawName, out var byRawKey))
            return byRawKey;

        if (!string.IsNullOrWhiteSpace(wg.WingetId) &&
            !wg.WingetId.StartsWith("ARP\\", StringComparison.OrdinalIgnoreCase) &&
            !wg.WingetId.StartsWith("MSIX\\", StringComparison.OrdinalIgnoreCase))
        {
            var tail = wg.WingetId.Split('.').LastOrDefault() ?? "";
            var normTail = NormalizeName(tail);
            if (normTail.Length >= 2)
            {
                if (lookup.ByExeStem.TryGetValue(normTail, out var stemKey)) return stemKey;
                if (lookup.ByBaseName.TryGetValue(normTail, out var tailNameKey)) return tailNameKey;
            }
        }

        return null;
    }

    private static Func<ProgramRecord, bool> BuildCatalogMatcher(Config? cfg)
    {
        if (cfg is null || cfg.Apps.Count == 0) return _ => false;

        var exes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var aumids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var gameIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var urls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var a in cfg.Apps)
        {
            if (a.Archived) continue;
            var normExe = NormalizeExe(a.Path);
            if (!string.IsNullOrEmpty(normExe)) exes.Add(normExe);

            var aumid = ExtractAumid(a.Path, a.Args);
            if (!string.IsNullOrEmpty(aumid)) aumids.Add(aumid);

            if (!string.IsNullOrWhiteSpace(a.GameId)) gameIds.Add(a.GameId);
            if (a.Kind == "url" && !string.IsNullOrWhiteSpace(a.Path)) urls.Add(a.Path.Trim());
            var nn = NormalizeName(a.Name);
            if (!string.IsNullOrEmpty(nn)) names.Add(nn);
        }

        return rec =>
        {
            if (IsWebApp(rec.Args)) return names.Contains(NormalizeName(rec.Name));
            foreach (var file in new[] { NormalizeExe(rec.Exe), rec.Kind == "cli" ? "" : NormalizeExe(rec.File) })
                if (file.Length > 0 && exes.Contains(file)) return true;

            if (!string.IsNullOrWhiteSpace(rec.Aumid) && aumids.Contains(rec.Aumid)) return true;

            if (rec.Kind == "game" && !string.IsNullOrWhiteSpace(rec.Exe) && urls.Contains(rec.Exe)) return true;

            foreach (var tag in rec.Tags)
            {
                if (tag.StartsWith("gameid:", StringComparison.OrdinalIgnoreCase) &&
                    gameIds.Contains(tag[7..]))
                    return true;
            }

            var nn = NormalizeName(rec.Name);
            return nn.Length >= 2 && names.Contains(nn) && rec.Kind != "cli";
        };
    }

    internal static string NormalizeExe(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var s = Catalog.Expand(raw).Trim().Trim('"');
        if (s.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ||
            s.StartsWith("steam://", StringComparison.OrdinalIgnoreCase) ||
            s.StartsWith("com.epicgames.launcher://", StringComparison.OrdinalIgnoreCase))
            return "";

        var file = Path.GetFileName(s);
        if (GenericHostExes.Contains(file)) return "";

        try
        {
            if (Path.IsPathRooted(s))
                return Path.GetFullPath(s).TrimEnd('\\').ToLowerInvariant();
        }
        catch { }

        return s.ToLowerInvariant();
    }

    internal static string? ExtractAumid(string? exe, string? args)
    {
        foreach (var raw in new[] { exe, args })
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var s = Catalog.Expand(raw).Trim().Trim('"');
            const string prefix = "shell:AppsFolder\\";
            int idx = s.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                var rest = s[(idx + prefix.Length)..].Trim().Trim('"');
                if (!string.IsNullOrWhiteSpace(rest)) return rest;
            }
        }
        return null;
    }

    internal static string NormalizeName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw.ToLowerInvariant())
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
        return sb.ToString();
    }

    internal static string StripVersionSuffix(string name) =>
        VersionSuffixRegex().Replace(name.Trim(), "").Trim();

    /// <summary>"Foo (x64) version 2.2.0" is Foo. Strips every such ending, for Clean Uninstall.</summary>
    internal static string ShortName(string name)
    {
        for (var s = name.Trim(); ;)
        {
            var next = StripVersionSuffix(s);
            if (next.EndsWith(" version", StringComparison.OrdinalIgnoreCase)) next = next[..^8].TrimEnd();
            if (next.Length == 0 || next == s) return s;
            s = next;
        }
    }

    private static string ExtractExeStem(string? exe)
    {
        if (string.IsNullOrWhiteSpace(exe)) return "";
        if (exe.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ||
            exe.Contains("://", StringComparison.Ordinal))
            return "";
        try { return Path.GetFileNameWithoutExtension(exe.Trim('"')); }
        catch { return ""; }
    }

    internal static int AddSelectedToCatalog(Config cfg, JsonElement itemsEl)
    {
        int added = 0;
        var usedIds = new HashSet<string>(cfg.Apps.Select(a => a.Id), StringComparer.OrdinalIgnoreCase);
        // The same file with other arguments is another program: web apps, LibreOffice, one Update.exe for several apps.
        static string Same(string path, string args) => NormalizeExe(path) is { Length: > 0 } exe ? exe + "|" + Catalog.Expand(args).Trim() : "";
        var existing = new HashSet<string>(
            cfg.Apps.Where(a => !a.Archived).Select(a => Same(a.Path, a.Args)).Where(x => x.Length > 0),
            StringComparer.OrdinalIgnoreCase);
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        foreach (var el in itemsEl.EnumerateArray())
        {
            string S(string k) => el.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            var name = S("name").Trim();
            var exe = S("exe").Trim();
            var args = S("args").Trim();
            var kind = S("kind").Trim();
            var cat = S("suggestedCat").Trim();
            if (string.IsNullOrEmpty(cat)) cat = S("cat").Trim();
            if (string.IsNullOrEmpty(cat)) cat = Categorizer.Other;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(exe)) continue;

            var same = Same(exe, args);
            if (same.Length > 0 && !existing.Add(same)) continue;

            var entryKind = kind switch
            {
                "game" when exe.Contains("://", StringComparison.Ordinal) => "url",
                "repo" => "folder",
                _ => "app",
            };

            var id = Store.Slug(name);
            var baseId = id;
            for (int n = 2; !usedIds.Add(id); n++) id = baseId + "-" + n;

            var known = KnownPrograms.ByName(Categorizer.Simplify(name));
            var publisher = S("publisher").Trim();
            var note = kind == "cli" ? "CLI tool"
                : kind == "repo" ? "Repository"
                : !string.IsNullOrEmpty(publisher) ? publisher
                : "";

            cfg.Apps.Add(new AppEntry
            {
                Id = id,
                Name = name,
                Cat = cat,
                AutoCat = cat,
                Kind = entryKind,
                Path = exe,
                Args = args,
                Note = note,
                Icon = entryKind == "url" && S("file").EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? S("file") : "",
                GameId = kind == "game" ? GameIdOf(el) : "",
                GpuHeavy = known?.Gpu == true,
                Port = known?.Port ?? 0,
                Added = now,
            });
            added++;
        }

        return added;
    }

    /// <summary>The Steam id, for cover art and play time.</summary>
    private static string GameIdOf(JsonElement el)
    {
        if (!el.TryGetProperty("tags", out var tags) || tags.ValueKind != JsonValueKind.Array) return "";
        var all = tags.EnumerateArray().Where(t => t.ValueKind == JsonValueKind.String).Select(t => t.GetString()!).ToList();
        return all.Contains("steam") ? all.FirstOrDefault(t => t.StartsWith("gameid:", StringComparison.Ordinal))?[7..] ?? "" : "";
    }

    private static async Task<object> DetectAiConnectionsAsync(CancellationToken ct)
    {
        var snap = await Ai.AiHub.DetectAsync(new Config(), null, ct).ConfigureAwait(false);
        var clis = snap.Providers
            .Where(p => p.Kind == "cli" && !p.Id.Equals("ollama", StringComparison.OrdinalIgnoreCase))
            .Select(p => new { id = p.Id, detected = p.Status == "ok", path = p.Target })
            .ToList();

        return new
        {
            @event = "aiDetected",
            clis,
            ollama = new { available = snap.OllamaAvailable, models = snap.OllamaModels },
            lmStudio = new { available = snap.LmStudioAvailable },
        };
    }

    private static List<object> DetectPackageManagers()
    {
        var managers = new (string Id, string Name)[]
        {
            ("winget", "WinGet"),
            ("choco", "Chocolatey"),
            ("scoop", "Scoop"),
            ("npm", "npm"),
            ("pnpm", "pnpm"),
            ("rustup", "rustup"),
            ("cargo", "Cargo"),
            ("uv", "uv"),
            ("topgrade", "Topgrade"),
        };

        return managers.Select(m =>
        {
            var path = Catalog.OnPath(m.Id);
            return (object)new { id = m.Id, name = m.Name, detected = path is not null, path = path ?? "" };
        }).ToList();
    }
}
