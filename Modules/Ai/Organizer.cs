using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Ai.Providers;
using EmilyLauncher.Modules.Scanner;

namespace EmilyLauncher.Modules.Ai;

public sealed record OrganizeAppInput(
    string Key,
    string Name,
    string Publisher,
    string Kind,
    string CurrentCat);

public sealed record OrganizeMove(
    string Key,
    string Name,
    string CurrentCat,
    string ProposedCat,
    string[] Tags,
    string? Group,
    string Source);

public sealed record OrganizeGroupProposal(
    string Name,
    string Cat,
    string[] MemberKeys,
    string[] MemberNames,
    string Source);

public sealed record DuplicateProposal(
    string KeepId,
    string KeepName,
    string DuplicateId,
    string DuplicateName,
    string Exe);

public sealed record DeadEntryProposal(
    string AppId,
    string Name,
    string Path);

public sealed record ShortcutCleanupProposal(
    string File,
    string Name,
    string CoveredAppId,
    string CoveredAppName,
    bool Public);

public sealed record OrganizeCleanupProposals(
    IReadOnlyList<DuplicateProposal> Duplicates,
    IReadOnlyList<DeadEntryProposal> Dead,
    IReadOnlyList<ShortcutCleanupProposal> Shortcuts);

public sealed record OrganizePlan(
    IReadOnlyList<OrganizeMove> Moves,
    IReadOnlyList<OrganizeGroupProposal> SmartGroups,
    OrganizeCleanupProposals Cleanup,
    bool UsedAi,
    string AiProviderId,
    string AiError);

public sealed class OrganiseBatchChange
{
    public string AppId { get; set; } = "";
    public string PreviousCat { get; set; } = "";
}

public sealed class OrganiseBatchRecord
{
    public string BatchId { get; set; } = "";
    public long AppliedAtUtc { get; set; }
    public List<OrganiseBatchChange> Changes { get; set; } = new();
    public List<string> CreatedGroupIds { get; set; } = new();
    public List<string> ArchivedIds { get; set; } = new();
    public string TidyBatch { get; set; } = "";
}

internal static partial class Organizer
{
    public static readonly string[] DefaultCategories =
    [
        "Local AI", "Dev", "Microsoft", "System", "Content", "Browsers", "Network", "Productivity",
        "Games", "Game tools", "Emulators", "Web", "Folders", "Workspaces", "Apps", "Other",
    ];

    private static readonly HashSet<string> GenericHostExes = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "wt.exe",
        "conhost.exe", "rundll32.exe", "msiexec.exe", "wscript.exe", "cscript.exe",
    };

    [GeneratedRegex(@"https?://[^\s,;""']+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    [GeneratedRegex(@"[A-Za-z]:[\\/][^\s,;""']*")]
    private static partial Regex DrivePathRegex();

    [GeneratedRegex(@"\\\\[^\s,;""']+")]
    private static partial Regex UncPathRegex();

    [GeneratedRegex(@"(?:[\\/]|^)Users[\\/][^\\/\s,;""']+", RegexOptions.IgnoreCase)]
    private static partial Regex UsersSegmentRegex();

    [GeneratedRegex(@"(?:[\\/]|^)home[\\/][^\\/\s,;""']+", RegexOptions.IgnoreCase)]
    private static partial Regex HomeSegmentRegex();

    [GeneratedRegex(@"%[A-Za-z0-9_]+%")]
    private static partial Regex EnvVarRegex();

    public static string SanitizeField(string? value, string? username = null)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var s = value.Trim();
        s = UrlRegex().Replace(s, "");
        s = DrivePathRegex().Replace(s, "");
        s = UncPathRegex().Replace(s, "");
        s = UsersSegmentRegex().Replace(s, "");
        s = HomeSegmentRegex().Replace(s, "");
        s = EnvVarRegex().Replace(s, "");

        var user = string.IsNullOrWhiteSpace(username) ? Environment.UserName : username.Trim();
        if (user.Length >= 2)
            s = Regex.Replace(s, $@"\b{Regex.Escape(user)}\b", "", RegexOptions.IgnoreCase);

        // Strip any residual path separators or :/-style fragments left when DrivePathRegex stops at spaces.
        s = s.Replace(":\\", " ").Replace(":/", " ").Replace('\\', ' ').Replace('/', ' ');
        s = Regex.Replace(s, @"\s{2,}", " ").Trim(' ', '-', '|', ':');
        return s;
    }

    public static bool ContainsSensitiveToken(string text, string? username = null)
    {
        if (string.IsNullOrEmpty(text)) return false;
        if (text.Contains(":\\", StringComparison.Ordinal) ||
            text.Contains(":/", StringComparison.Ordinal) ||
            text.Contains(@"\Users\", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("/Users/", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("/home/", StringComparison.OrdinalIgnoreCase) ||
            text.Contains(@"\\", StringComparison.Ordinal))
            return true;

        var user = string.IsNullOrWhiteSpace(username) ? Environment.UserName : username.Trim();
        if (user.Length >= 2 && Regex.IsMatch(text, $@"\b{Regex.Escape(user)}\b", RegexOptions.IgnoreCase))
            return true;

        return false;
    }

    public static IReadOnlyList<OrganizeAppInput> BuildSanitizedPayload(
        IEnumerable<AppEntry> apps,
        IReadOnlyDictionary<string, string>? publishers = null,
        string? username = null)
    {
        var list = new List<OrganizeAppInput>();
        foreach (var app in apps)
        {
            if (app.Archived) continue;
            var key = SanitizeField(app.Id, username);
            var name = SanitizeField(app.Name, username);
            var pub = publishers is not null && publishers.TryGetValue(app.Id, out var p)
                ? SanitizeField(p, username)
                : "";
            var kind = SanitizeField(app.Kind, username);
            var currentCat = SanitizeField(app.Cat, username);

            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(name))
                continue;

            var item = new OrganizeAppInput(key, name, pub, string.IsNullOrEmpty(kind) ? "app" : kind,
                string.IsNullOrEmpty(currentCat) ? "Other" : currentCat);
            ValidateItemSafe(item, username);
            list.Add(item);
        }
        return list;
    }

    public static void ValidateItemSafe(OrganizeAppInput item, string? username = null)
    {
        if (ContainsSensitiveToken(item.Key, username) ||
            ContainsSensitiveToken(item.Name, username) ||
            ContainsSensitiveToken(item.Publisher, username) ||
            ContainsSensitiveToken(item.Kind, username) ||
            ContainsSensitiveToken(item.CurrentCat, username))
        {
            throw new InvalidOperationException("AI payload sanitizer rejected an entry containing path or username tokens.");
        }
    }

    public static IEnumerable<IReadOnlyList<OrganizeAppInput>> ChunkPayload(IReadOnlyList<OrganizeAppInput> payload, int maxChunk = 40)
    {
        if (payload.Count <= maxChunk + 5)
        {
            if (payload.Count > 0) yield return payload;
            yield break;
        }
        for (int i = 0; i < payload.Count; i += maxChunk)
            yield return payload.Skip(i).Take(maxChunk).ToList();
    }

    public static string SerializeSafePrompt(IReadOnlyList<OrganizeAppInput> payload, IReadOnlyList<string> categories, string? username = null)
    {
        foreach (var item in payload)
            ValidateItemSafe(item, username);

        var safeCategories = categories
            .Select(c => SanitizeField(c, username))
            .Where(c => !string.IsNullOrWhiteSpace(c) && !ContainsSensitiveToken(c, username))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var body = JsonSerializer.Serialize(new { categories = safeCategories, apps = payload }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (ContainsSensitiveToken(body, username))
            throw new InvalidOperationException("AI payload failed final privacy gate.");

        return "Categorize every launcher app using the most specific provided category (avoid leaving 'Apps' or 'Other' if any real category fits). " +
               "Return ONLY a JSON array of objects: [{\"key\":\"...\",\"cat\":\"...\",\"tags\":[\"...\"],\"group\":\"optional group name\"}].\n" +
               body;
    }

    public static async Task<OrganizePlan> AnalyzeAsync(
        Config cfg,
        bool useAi,
        IAskProvider? aiProvider = null,
        IReadOnlyList<(PackCategoryRule Rule, Dictionary<string, string> Vars)>? packRules = null,
        IReadOnlyList<DeskItem>? desktopItems = null,
        CancellationToken ct = default)
    {
        var activeApps = cfg.Apps.Where(a => !a.Archived).ToList();
        var ruleCats = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var a in activeApps)
        {
            if (a.Kind == "group") continue;
            var cat = Categorizer.Categorize(a.Name, a.Path, a.Args, a.Kind, a.Note, null, packRules);
            ruleCats[a.Id] = cat;
        }

        var movesByKey = new Dictionary<string, OrganizeMove>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in activeApps)
        {
            if (a.Kind == "group") continue;
            var proposed = ruleCats.TryGetValue(a.Id, out var rc) ? rc : a.Cat;
            if (!string.Equals(a.Cat, proposed, StringComparison.OrdinalIgnoreCase) &&
                !(a.Cat == "Apps" && proposed == "Apps"))
            {
                movesByKey[a.Id] = new OrganizeMove(a.Id, a.Name, a.Cat, proposed, Array.Empty<string>(), null, "rules");
            }
        }

        var aiUsed = false;
        var aiError = "";
        var providerId = aiProvider?.Id ?? "";

        if (useAi && aiProvider is not null)
        {
            try
            {
                var nonGroupApps = activeApps.Where(a => a.Kind != "group").ToList();
                var payload = BuildSanitizedPayload(nonGroupApps);
                var safeKeyToApp = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (var app in nonGroupApps)
                {
                    var sk = SanitizeField(app.Id);
                    if (!string.IsNullOrWhiteSpace(sk)) safeKeyToApp.TryAdd(sk, app);
                }
                if (payload.Count > 0)
                {
                    var categories = BuildCategoryList(cfg, packRules);
                    var allParsed = new List<(string Key, string Cat, string[] Tags, string? Group)>();
                    foreach (var chunk in ChunkPayload(payload, 40))
                    {
                        var prompt = SerializeSafePrompt(chunk, categories);
                        var raw = await aiProvider.AskAsync(prompt, null, ct).ConfigureAwait(false);
                        var validAppsForParse = chunk.Select(c => new AppEntry { Id = c.Key, Name = c.Name, Cat = c.CurrentCat, Kind = c.Kind }).ToList();
                        allParsed.AddRange(ParseAiResponse(raw, validAppsForParse, categories));
                    }
                    aiUsed = true;

                    foreach (var p in allParsed)
                    {
                        var app = activeApps.FirstOrDefault(x => x.Id.Equals(p.Key, StringComparison.OrdinalIgnoreCase))
                            ?? (safeKeyToApp.TryGetValue(p.Key, out var mappedApp) ? mappedApp : null);
                        if (app is null) continue;
                        var cat = string.IsNullOrWhiteSpace(p.Cat) ? (ruleCats.TryGetValue(app.Id, out var rc) ? rc : app.Cat) : p.Cat;
                        var changedCat = !string.Equals(app.Cat, cat, StringComparison.OrdinalIgnoreCase);
                        if (changedCat || p.Tags.Length > 0 || !string.IsNullOrWhiteSpace(p.Group))
                        {
                            movesByKey[app.Id] = new OrganizeMove(app.Id, app.Name, app.Cat, cat, p.Tags, p.Group, "ai");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                aiError = ex.Message;
            }
        }

        var moves = movesByKey.Values
            .Where(m => !string.Equals(m.CurrentCat, m.ProposedCat, StringComparison.OrdinalIgnoreCase) || m.Tags.Length > 0)
            .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var smartGroups = BuildSmartGroupProposals(activeApps, movesByKey.Values.ToList());
        var cleanup = BuildCleanupProposals(cfg, activeApps, packRules, desktopItems);

        return new OrganizePlan(moves, smartGroups, cleanup, aiUsed, providerId, aiError);
    }

    public static IReadOnlyList<(string Key, string Cat, string[] Tags, string? Group)> ParseAiResponse(
        string raw,
        IReadOnlyList<AppEntry> validApps,
        IReadOnlyList<string> allowedCategories)
    {
        var results = new List<(string Key, string Cat, string[] Tags, string? Group)>();
        if (string.IsNullOrWhiteSpace(raw)) return results;

        var json = StripCodeFences(raw.Trim());
        var start = json.IndexOf('[');
        var end = json.LastIndexOf(']');
        if (start < 0 || end <= start) return results;
        json = json[start..(end + 1)];

        var validKeys = new HashSet<string>(validApps.Select(a => a.Id), StringComparer.OrdinalIgnoreCase);
        var catLookup = allowedCategories.ToDictionary(c => c, c => c, StringComparer.OrdinalIgnoreCase);

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return results;

            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                var key = el.TryGetProperty("key", out var kEl) && kEl.ValueKind == JsonValueKind.String ? (kEl.GetString() ?? "").Trim() : "";
                if (string.IsNullOrEmpty(key) || !validKeys.Contains(key)) continue;

                var rawCat = el.TryGetProperty("cat", out var cEl) && cEl.ValueKind == JsonValueKind.String ? (cEl.GetString() ?? "").Trim() : "";
                var cat = "";
                if (!string.IsNullOrEmpty(rawCat))
                {
                    if (catLookup.TryGetValue(rawCat, out var canonical)) cat = canonical;
                    else if (!ContainsSensitiveToken(rawCat) && rawCat.Length <= 32) cat = rawCat;
                }

                var tags = new List<string>();
                if (el.TryGetProperty("tags", out var tEl) && tEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var t in tEl.EnumerateArray())
                    {
                        if (t.ValueKind != JsonValueKind.String) continue;
                        var tv = (t.GetString() ?? "").Trim().ToLowerInvariant();
                        if (tv.Length is >= 2 and <= 24 && !ContainsSensitiveToken(tv))
                            tags.Add(tv);
                        if (tags.Count >= 3) break;
                    }
                }

                string? group = null;
                if (el.TryGetProperty("group", out var gEl) && gEl.ValueKind == JsonValueKind.String)
                {
                    var gv = (gEl.GetString() ?? "").Trim();
                    if (gv.Length is >= 2 and <= 40 && !ContainsSensitiveToken(gv))
                        group = gv;
                }

                if (cat.Length == 0 && tags.Count == 0 && group is null) continue;
                results.Add((key, cat, tags.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), group));
            }
        }
        catch { }

        return results;
    }

    private static List<OrganizeGroupProposal> BuildSmartGroupProposals(
        IReadOnlyList<AppEntry> activeApps,
        IReadOnlyList<OrganizeMove> moves)
    {
        var existingGroupNames = new HashSet<string>(
            activeApps.Where(a => a.Kind == "group").Select(a => a.Name),
            StringComparer.OrdinalIgnoreCase);

        var byGroup = new Dictionary<string, List<(string Key, string Name, string Cat)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in moves)
        {
            if (string.IsNullOrWhiteSpace(m.Group)) continue;
            if (existingGroupNames.Contains(m.Group)) continue;
            if (!byGroup.TryGetValue(m.Group, out var list))
                byGroup[m.Group] = list = new();
            list.Add((m.Key, m.Name, m.ProposedCat));
        }

        // Heuristic smart group proposals when AI didn't already propose them
        void TrySuggest(string groupName, string cat, Func<AppEntry, bool> match)
        {
            if (existingGroupNames.Contains(groupName) || byGroup.ContainsKey(groupName)) return;
            var hits = activeApps.Where(a => a.Kind != "group" && match(a)).ToList();
            if (hits.Count >= 2)
                byGroup[groupName] = hits.Select(a => (a.Id, a.Name, cat)).ToList();
        }

        TrySuggest("Streaming kit", "Content", a =>
            a.Name.Contains("OBS", StringComparison.OrdinalIgnoreCase) ||
            a.Name.Contains("Elgato", StringComparison.OrdinalIgnoreCase) ||
            a.Name.Contains("Voicemeeter", StringComparison.OrdinalIgnoreCase) ||
            a.Name.Contains("Stream Deck", StringComparison.OrdinalIgnoreCase));

        TrySuggest("Local AI stack", "Local AI", a =>
            a.Name.Contains("Ollama", StringComparison.OrdinalIgnoreCase) ||
            a.Name.Contains("ComfyUI", StringComparison.OrdinalIgnoreCase) ||
            a.Name.Contains("LM Studio", StringComparison.OrdinalIgnoreCase));

        return byGroup
            .Where(kv => kv.Value.Count >= 2)
            .Select(kv => new OrganizeGroupProposal(
                kv.Key,
                kv.Value[0].Cat,
                kv.Value.Select(x => x.Key).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                kv.Value.Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                "ai"))
            .ToList();
    }

    private static OrganizeCleanupProposals BuildCleanupProposals(
        Config cfg,
        IReadOnlyList<AppEntry> activeApps,
        IReadOnlyList<(PackCategoryRule Rule, Dictionary<string, string> Vars)>? packRules,
        IReadOnlyList<DeskItem>? desktopItems)
    {
        var dupes = new List<DuplicateProposal>();
        var seenByExe = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (var app in activeApps)
        {
            if (app.Kind != "app" || string.IsNullOrWhiteSpace(app.Path)) continue;
            var expanded = Catalog.Expand(app.Path).Trim().Trim('"');
            if (expanded.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) continue;
            var file = Path.GetFileName(expanded);
            if (GenericHostExes.Contains(file)) continue;

            string norm;
            try { norm = Path.IsPathRooted(expanded) ? Path.GetFullPath(expanded).ToLowerInvariant() : expanded.ToLowerInvariant(); }
            catch { norm = expanded.ToLowerInvariant(); }

            var key = norm + "|" + Catalog.Expand(app.Args).Trim().ToLowerInvariant();
            if (seenByExe.TryGetValue(key, out var keeper))
                dupes.Add(new DuplicateProposal(keeper.Id, keeper.Name, app.Id, app.Name, expanded));
            else
                seenByExe[key] = app;
        }

        var dead = activeApps
            .Where(a => a.Kind != "group" && !Catalog.Exists(a))
            .Select(a => new DeadEntryProposal(a.Id, a.Name, a.Path))
            .ToList();

        var desk = desktopItems ?? Desktop.Scan(cfg, packRules);
        var shortcuts = desk
            .Where(d => !string.IsNullOrEmpty(d.Covered))
            .Select(d =>
            {
                var target = cfg.Apps.FirstOrDefault(a => a.Id == d.Covered);
                return new ShortcutCleanupProposal(d.File, d.Name, d.Covered, target?.Name ?? d.Covered, d.Public);
            })
            .ToList();

        return new OrganizeCleanupProposals(dupes, dead, shortcuts);
    }

    public static (OrganiseBatchRecord Batch, int UpdatedApps, int CreatedGroups, int ArchivedEntries, int TidiedShortcuts) Apply(
        Config cfg,
        IReadOnlyList<(string AppId, string ProposedCat)> acceptedMoves,
        IReadOnlyList<OrganizeGroupProposal>? acceptedGroups = null,
        IReadOnlyList<string>? archiveIds = null,
        IReadOnlyList<string>? tidyShortcutFiles = null,
        string? undoFilePath = null)
    {
        var batchId = "organise-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var rec = new OrganiseBatchRecord
        {
            BatchId = batchId,
            AppliedAtUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        };

        int updated = 0;
        foreach (var (appId, proposedCat) in acceptedMoves)
        {
            if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(proposedCat)) continue;
            var app = cfg.Apps.FirstOrDefault(a => a.Id.Equals(appId, StringComparison.OrdinalIgnoreCase));
            if (app is null || string.Equals(app.Cat, proposedCat, StringComparison.OrdinalIgnoreCase)) continue;
            rec.Changes.Add(new OrganiseBatchChange { AppId = app.Id, PreviousCat = app.Cat });
            app.Cat = proposedCat;
            updated++;
        }

        int createdGroups = 0;
        if (acceptedGroups is not null)
        {
            var usedIds = new HashSet<string>(cfg.Apps.Select(a => a.Id), StringComparer.OrdinalIgnoreCase);
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach (var grp in acceptedGroups)
            {
                if (string.IsNullOrWhiteSpace(grp.Name) || grp.MemberKeys.Length < 2) continue;
                var items = grp.MemberKeys
                    .Select(k => cfg.Apps.FirstOrDefault(a => a.Id.Equals(k, StringComparison.OrdinalIgnoreCase)))
                    .Where(a => a is not null)
                    .Select(a => new SubItem { Label = a!.Name, Ref = a.Id, Kind = a.Kind })
                    .ToList();
                if (items.Count < 2) continue;

                var id = Store.Slug(grp.Name);
                var baseId = id;
                for (int n = 2; !usedIds.Add(id); n++) id = baseId + "-" + n;

                cfg.Apps.Add(new AppEntry
                {
                    Id = id,
                    Name = grp.Name,
                    Cat = string.IsNullOrWhiteSpace(grp.Cat) ? "Workspaces" : grp.Cat,
                    Kind = "group",
                    Mode = "menu",
                    Note = $"{items.Count} actions",
                    Items = items,
                    Batch = batchId,
                    Added = now,
                });
                rec.CreatedGroupIds.Add(id);
                createdGroups++;
            }
        }

        int archived = 0;
        if (archiveIds is not null)
        {
            foreach (var id in archiveIds)
            {
                var app = cfg.Apps.FirstOrDefault(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                if (app is null || app.Archived) continue;
                app.Archived = true;
                rec.ArchivedIds.Add(app.Id);
                archived++;
            }
        }

        int tidied = 0;
        if (tidyShortcutFiles is { Count: > 0 })
        {
            var folder = string.IsNullOrWhiteSpace(cfg.Settings.TidyFolder)
                ? Paths.ShortcutsDefault
                : cfg.Settings.TidyFolder;
            var res = Desktop.Tidy(tidyShortcutFiles, folder, batchId);
            tidied = res.Count(r => string.IsNullOrEmpty(r.Error) && !string.IsNullOrEmpty(r.To));
            if (tidied > 0) rec.TidyBatch = batchId;
        }

        SaveBatchRecord(rec, undoFilePath ?? Paths.OrganizeUndoPath);
        return (rec, updated, createdGroups, archived, tidied);
    }

    public static (bool Ok, string BatchId, int RevertedApps, int RemovedGroups, int RestoredArchived, int RestoredShortcuts) Undo(
        Config cfg,
        string? batchId = null,
        string? undoFilePath = null)
    {
        var path = undoFilePath ?? Paths.OrganizeUndoPath;
        var list = LoadBatchRecords(path);
        if (list.Count == 0) return (false, "", 0, 0, 0, 0);

        var target = string.IsNullOrWhiteSpace(batchId)
            ? list[^1]
            : list.LastOrDefault(b => b.BatchId.Equals(batchId, StringComparison.OrdinalIgnoreCase));
        if (target is null) return (false, "", 0, 0, 0, 0);

        int reverted = 0;
        foreach (var ch in target.Changes)
        {
            var app = cfg.Apps.FirstOrDefault(a => a.Id.Equals(ch.AppId, StringComparison.OrdinalIgnoreCase));
            if (app is null) continue;
            app.Cat = ch.PreviousCat;
            reverted++;
        }

        int removedGroups = 0;
        if (target.CreatedGroupIds.Count > 0)
        {
            var set = new HashSet<string>(target.CreatedGroupIds, StringComparer.OrdinalIgnoreCase);
            removedGroups = cfg.Apps.RemoveAll(a => set.Contains(a.Id));
        }

        int unarchived = 0;
        foreach (var id in target.ArchivedIds)
        {
            var app = cfg.Apps.FirstOrDefault(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (app is null || !app.Archived) continue;
            app.Archived = false;
            unarchived++;
        }

        int shortcuts = 0;
        if (!string.IsNullOrWhiteSpace(target.TidyBatch))
        {
            var undone = Desktop.Undo(target.TidyBatch);
            shortcuts = undone.Count(u => string.IsNullOrEmpty(u.Error));
        }

        list.Remove(target);
        SaveBatchRecords(list, path);
        return (true, target.BatchId, reverted, removedGroups, unarchived, shortcuts);
    }

    public static string? LatestUndoBatchId(string? undoFilePath = null)
    {
        var list = LoadBatchRecords(undoFilePath ?? Paths.OrganizeUndoPath);
        return list.Count > 0 ? list[^1].BatchId : null;
    }

    public static List<string> BuildCategoryList(
        Config cfg,
        IReadOnlyList<(PackCategoryRule Rule, Dictionary<string, string> Vars)>? packRules)
    {
        var set = new HashSet<string>(DefaultCategories, StringComparer.OrdinalIgnoreCase);
        foreach (var a in cfg.Apps)
            if (!a.Archived && !string.IsNullOrWhiteSpace(a.Cat)) set.Add(a.Cat);
        if (packRules is not null)
            foreach (var (r, _) in packRules)
                if (!string.IsNullOrWhiteSpace(r.Cat)) set.Add(r.Cat);
        return set.ToList();
    }

    private static string StripCodeFences(string s)
    {
        if (!s.StartsWith("```", StringComparison.Ordinal)) return s;
        var firstNl = s.IndexOf('\n');
        if (firstNl > 0) s = s[(firstNl + 1)..];
        var endFence = s.LastIndexOf("```", StringComparison.Ordinal);
        if (endFence >= 0) s = s[..endFence];
        return s.Trim();
    }

    private static List<OrganiseBatchRecord> LoadBatchRecords(string path)
    {
        try
        {
            if (!File.Exists(path)) return new();
            return JsonSerializer.Deserialize<List<OrganiseBatchRecord>>(File.ReadAllText(path), Store.Json) ?? new();
        }
        catch { return new(); }
    }

    private static void SaveBatchRecord(OrganiseBatchRecord rec, string path)
    {
        var list = LoadBatchRecords(path);
        list.Add(rec);
        if (list.Count > 10) list.RemoveRange(0, list.Count - 10);
        SaveBatchRecords(list, path);
    }

    private static void SaveBatchRecords(List<OrganiseBatchRecord> list, string path)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(list, Store.Json));
        }
        catch { }
    }
}
