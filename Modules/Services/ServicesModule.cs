using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Services;

public sealed record ServiceItemStatus(
    string PackId,
    string Id,
    string Name,
    string Group,
    string State,
    string Detail,
    string[] Actions);

public sealed record BoardSnapshot(string Title, string SourceName, List<string> Lines);

internal sealed class ServicesModule : ILauncherModule
{
    public string Id => "services";
    public string Name => "Services";
    public bool Optional => true;
    public bool DefaultEnabled => true;

    private static readonly HttpClient ProbeHttp = new() { Timeout = TimeSpan.FromSeconds(3) };

    private ModuleContext? _ctx;
    private List<LoadedPack> _active = new();
    private List<PackLoadStatus> _statuses = new();
    private List<ServiceItemStatus> _lastItems = new();

    public IReadOnlyList<LoadedPack> ActivePacks => _active;
    public IReadOnlyList<PackLoadStatus> PackStatuses => _statuses;
    public bool HasActivePacks => _active.Count > 0;

    public string EffectiveBrandName
    {
        get
        {
            foreach (var p in _active)
                if (!string.IsNullOrWhiteSpace(p.Def.BrandName))
                    return p.Def.BrandName!;
            return Paths.DefaultBrandName;
        }
    }

    public IEnumerable<(LoadedPack Pack, PackAskProvider Provider)> AskProviders =>
        _active.SelectMany(p => p.Def.Ask.Select(a => (p, a)));

    public (LoadedPack Pack, PackCapture Capture)? CaptureTarget
    {
        get
        {
            foreach (var p in _active)
                if (p.Def.Capture is not null)
                    return (p, p.Def.Capture);
            return null;
        }
    }

    public IReadOnlyList<(PackCategoryRule Rule, Dictionary<string, string> Vars)> CategoryRules =>
        _active.SelectMany(p => (p.Def.Catalog?.CategoryRules ?? []).Select(r => (r, p.EffectiveVars))).ToList();

    public Task StartAsync(ModuleContext ctx, CancellationToken ct)
    {
        _ctx = ctx;
        ReloadPacks();
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        _active.Clear();
        _statuses.Clear();
        _lastItems.Clear();
        return Task.CompletedTask;
    }

    public void ReloadPacks()
    {
        var cfg = _ctx?.Config();
        var refs = cfg?.Settings.Packs ?? new List<PackRef>();
        (_active, _statuses) = PackLoader.LoadAll(refs);
    }

    public IEnumerable<StatusChip> Chips()
    {
        if (_lastItems.Count == 0) yield break;
        var watch = _lastItems.Where(i => i.State != "off").ToList();
        int up = watch.Count(i => i.State == "up");
        string tone = watch.Any(i => i.State == "down") ? "bad" : watch.Any(i => i.State == "warn") ? "warn" : "ok";
        yield return new StatusChip("services", $"{EffectiveBrandName} {up}/{watch.Count}", tone, "Services — click for details");
    }

    public async Task<object?> HandleAsync(string verb, JsonElement args, CancellationToken ct)
    {
        string S(string k) => args.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        bool B(string k) => args.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;

        switch (verb)
        {
            case "status":
            case "check":
                return await CheckAsync(ct);

            case "act":
                return await ActAsync(S("packId"), S("id"), S("action"), B("approved"), ct);

            case "listPacks":
                ReloadPacks();
                return new { @event = "packs", packs = _statuses, brandName = EffectiveBrandName };

            case "inspectPack":
            {
                var info = PackLoader.Inspect(S("path"));
                return new { @event = "packInspected", info };
            }

            case "approvePack":
            {
                var path = S("path");
                Dictionary<string, string>? vars = null;
                if (args.TryGetProperty("vars", out var varsEl) && varsEl.ValueKind == JsonValueKind.Object)
                {
                    vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var prop in varsEl.EnumerateObject())
                        if (prop.Value.ValueKind == JsonValueKind.String) vars[prop.Name] = prop.Value.GetString() ?? "";
                }
                var (ok, msg, addedSeeds) = ApprovePack(path, S("sha256"), vars, B("mergeSeed"));
                var snap = await CheckAsync(ct);
                return new { @event = "packApproved", ok, message = msg, addedSeeds, brandName = EffectiveBrandName, status = snap };
            }

            case "togglePack":
            {
                var id = S("id");
                var on = B("enabled");
                var cfg = _ctx!.Config();
                var pr = cfg.Settings.Packs.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                if (pr is null) return new { ok = false, message = "Pack not found." };
                pr.Enabled = on;
                _ctx.Save();
                ReloadPacks();
                var snap = await CheckAsync(ct);
                return new { @event = "packToggled", ok = true, brandName = EffectiveBrandName, packs = _statuses, status = snap };
            }

            case "removePack":
            {
                var id = S("id");
                var cfg = _ctx!.Config();
                cfg.Settings.Packs.RemoveAll(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                _ctx.Save();
                ReloadPacks();
                var snap = await CheckAsync(ct);
                return new { @event = "packRemoved", ok = true, brandName = EffectiveBrandName, packs = _statuses, status = snap };
            }
        }
        return new { error = $"Unknown services verb '{verb}'." };
    }

    /// <param name="shownSha256">The SHA-256 of the content the user saw. If the file is different by now, nothing is approved.</param>
    public (bool Ok, string Message, int AddedSeeds) ApprovePack(string filePath, string shownSha256, Dictionary<string, string>? varOverrides = null, bool mergeSeed = true)
    {
        if (_ctx is null) return (false, "Services module not initialized.", 0);
        var full = Path.GetFullPath(filePath);
        var (def, sha) = PackLoader.Read(full);
        if (!sha.Equals(shownSha256, StringComparison.OrdinalIgnoreCase))
            return (false, "The pack file changed after you looked at it, so it was not approved. Open it again to see what is in it now.", 0);
        var info = PackLoader.Describe(full, def, sha, varOverrides);
        var cfg = _ctx.Config();
        cfg.Settings.Packs ??= new List<PackRef>();

        var existing = cfg.Settings.Packs.FirstOrDefault(p => p.Id.Equals(info.Id, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            existing = new PackRef { Id = info.Id };
            cfg.Settings.Packs.Add(existing);
        }
        // "Approve & run" was given for the old commands. Other content or other variables mean asking again.
        if (!info.Sha256.Equals(existing.Sha256, StringComparison.OrdinalIgnoreCase) || !SameVars(existing.Vars, info.Vars))
            existing.ApprovedActions = new List<string>();
        existing.Path = info.Path;
        existing.Sha256 = info.Sha256;
        existing.Enabled = true;
        existing.Vars = info.Vars;

        int added = 0;
        if (mergeSeed)
        {
            if (def.Catalog?.Seed is { Count: > 0 } seeds)
            {
                var haveNames = new HashSet<string>(cfg.Apps.Select(a => a.Name), StringComparer.OrdinalIgnoreCase);
                var usedIds = new HashSet<string>(cfg.Apps.Select(a => a.Id), StringComparer.OrdinalIgnoreCase);
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

                foreach (var s in seeds)
                {
                    if (string.IsNullOrWhiteSpace(s.Name) || haveNames.Contains(s.Name)) continue;
                    var id = Store.Slug(s.Name);
                    var baseId = id;
                    for (int n = 2; !usedIds.Add(id); n++) id = baseId + "-" + n;
                    haveNames.Add(s.Name);

                    cfg.Apps.Add(new AppEntry
                    {
                        Id = id,
                        Name = s.Name,
                        Cat = string.IsNullOrWhiteSpace(s.Cat) ? "Other" : s.Cat,
                        Kind = string.IsNullOrWhiteSpace(s.Kind) ? "app" : s.Kind,
                        Path = PackLoader.Expand(s.Path, info.Vars),
                        Args = PackLoader.Expand(s.Args, info.Vars),
                        Note = PackLoader.Expand(s.Note, info.Vars),
                        Pinned = s.Pinned,
                        Port = s.Port,
                        Mode = string.IsNullOrWhiteSpace(s.Mode) ? "menu" : s.Mode,
                        Items = s.Items ?? new List<SubItem>(),
                        Pack = info.Id,
                        Added = now,
                    });
                    added++;
                }
            }
        }

        _ctx.Save();
        ReloadPacks();
        return (true, $"Approved pack '{info.Name}'.", added);
    }

    private static bool SameVars(Dictionary<string, string>? a, Dictionary<string, string> b) =>
        a is not null && a.Count == b.Count && a.All(x => b.TryGetValue(x.Key, out var v) && v == x.Value);

    public async Task<object> CheckAsync(CancellationToken ct = default)
    {
        ReloadPacks();
        var items = new List<ServiceItemStatus>();
        BoardSnapshot? board = null;

        foreach (var pack in _active)
        {
            foreach (var svc in pack.Def.Services)
            {
                ct.ThrowIfCancellationRequested();
                items.Add(await ProbeServiceAsync(pack, svc, ct).ConfigureAwait(false));
            }
            if (board is null && pack.Def.Board is not null && !string.IsNullOrWhiteSpace(pack.Def.Board.File))
            {
                board = ReadBoard(pack.Def.Board, pack.EffectiveVars);
            }
        }

        _lastItems = items;
        var payload = new
        {
            @event = "status",
            at = DateTime.Now.ToString("HH:mm:ss"),
            brandName = EffectiveBrandName,
            hasPacks = HasActivePacks,
            packs = _statuses,
            items,
            board,
        };
        _ctx?.Post("mod:services", payload);
        return payload;
    }

    private static async Task<ServiceItemStatus> ProbeServiceAsync(LoadedPack pack, PackService svc, CancellationToken ct)
    {
        var vars = pack.EffectiveVars;
        var p = svc.Probe;
        if (p is null)
            return new ServiceItemStatus(pack.Def.Id, svc.Id, svc.Name, svc.Group, "off", "no probe", Array.Empty<string>());

        if (string.Equals(p.ForceState, "off", StringComparison.OrdinalIgnoreCase))
        {
            var note = svc.Detail?.TextDown ?? "";
            if (!string.IsNullOrWhiteSpace(p.Schtask))
            {
                var st = QuerySchtask(p.Schtask);
                var taskDesc = st.Exists ? $"task {st.State}" : "not registered";
                note = note.Length > 0 ? $"{taskDesc} — {note}" : taskDesc;
            }
            return new ServiceItemStatus(pack.Def.Id, svc.Id, svc.Name, svc.Group, "off", note, Array.Empty<string>());
        }

        bool alive = false;
        string state = "off";
        string detail = "";

        if (!string.IsNullOrWhiteSpace(p.Pidfile))
        {
            var pidFile = PackLoader.Expand(p.Pidfile, vars);
            alive = PidAlive(pidFile, p.Process ?? "");
            bool paused = svc.PausedIf?.FileExists is not null && File.Exists(PackLoader.Expand(svc.PausedIf.FileExists, vars));
            state = alive ? "up" : paused ? "off" : "down";
            detail = alive ? "running" : paused ? (svc.Detail?.TextPaused ?? "paused on purpose") : (svc.Detail?.TextDown ?? "not running");
        }
        else if (p.Port is int port)
        {
            var open = await Catalog.OpenPorts(new[] { port }).ConfigureAwait(false);
            alive = open.Contains(port);
            state = alive ? "up" : "down";
            detail = alive ? $"listening on :{port}" : $"not listening on :{port}";
        }
        else if (!string.IsNullOrWhiteSpace(p.Process))
        {
            alive = Process.GetProcessesByName(p.Process).Length > 0;
            state = alive ? "up" : "off";
            detail = alive ? (svc.Detail?.TextUp ?? $"{p.Process} running") : (svc.Detail?.TextDown ?? "not running");
        }
        else if (!string.IsNullOrWhiteSpace(p.Ping))
        {
            var host = PackLoader.Expand(p.Ping, vars);
            try
            {
                using var ping = new Ping();
                var r = await ping.SendPingAsync(host, p.TimeoutMs ?? 600).ConfigureAwait(false);
                alive = r.Status == IPStatus.Success;
                state = alive ? "up" : "down";
                detail = alive ? $"reachable on the LAN · {r.RoundtripTime} ms" : $"not answering on {host}";
            }
            catch
            {
                state = "down";
                detail = $"not answering on {host}";
            }
        }
        else if (!string.IsNullOrWhiteSpace(p.Http))
        {
            var url = PackLoader.Expand(p.Http, vars);
            try
            {
                using var resp = await ProbeHttp.GetAsync(url, ct).ConfigureAwait(false);
                alive = (int)resp.StatusCode is >= 200 and < 400;
                state = alive ? "up" : "warn";
                detail = $"HTTP {(int)resp.StatusCode}";
            }
            catch (Exception ex)
            {
                state = "down";
                detail = ex.Message;
            }
        }
        else if (!string.IsNullOrWhiteSpace(p.FileExists))
        {
            var path = PackLoader.Expand(p.FileExists, vars);
            alive = File.Exists(path) || Directory.Exists(path);
            state = alive ? "up" : "off";
            detail = alive ? (svc.Detail?.TextUp ?? "present") : (svc.Detail?.TextDown ?? "missing");
        }
        else if (!string.IsNullOrWhiteSpace(p.Schtask))
        {
            var ti = QuerySchtask(p.Schtask);
            if (p.CheckLastResult)
            {
                bool ok = ti.Exists && ti.LastResult == 0;
                state = !ti.Exists ? "off" : ok ? "up" : "warn";
                detail = ti.Exists ? $"last run {Ago(ti.LastRun)}" + (ok ? "" : $" · result 0x{ti.LastResult:X}") : "task not registered";
            }
            else
            {
                bool active = ti.Exists && ti.State != "disabled";
                state = active ? "up" : (p.WarnIfInactive ? "warn" : "off");
                detail = ti.Exists ? $"task {ti.State} · last run {Ago(ti.LastRun)}" : "task not registered";
            }
            alive = state == "up";
        }

        if (svc.Detail is not null)
        {
            if (!string.IsNullOrWhiteSpace(svc.Detail.Schtask))
            {
                var ti = QuerySchtask(svc.Detail.Schtask);
                detail = detail.Length > 0 ? $"{detail} · task {ti.State}" : $"task {ti.State}";
                if (svc.Detail.DownIfTaskExists && !alive)
                    state = ti.Exists ? "down" : "off";
            }
            if (!string.IsNullOrWhiteSpace(svc.Detail.JsonFile) && alive)
            {
                var jf = PackLoader.Expand(svc.Detail.JsonFile, vars);
                ApplyJsonDetail(jf, svc.Detail, ref state, ref detail);
            }
        }

        var actions = AvailableActions(svc, state is "up" or "warn");
        return new ServiceItemStatus(pack.Def.Id, svc.Id, svc.Name, svc.Group, state, detail, actions);
    }

    private static string[] AvailableActions(PackService svc, bool isUp)
    {
        if (svc.Actions.Count == 0) return Array.Empty<string>();
        var list = new List<string>();
        if (isUp)
        {
            if (svc.Actions.ContainsKey("restart") || (svc.Actions.ContainsKey("stop") && svc.Actions.ContainsKey("start")))
                list.Add("restart");
            if (svc.Actions.ContainsKey("stop"))
                list.Add("stop");
        }
        else
        {
            if (svc.Actions.ContainsKey("start"))
                list.Add("start");
        }
        return list.ToArray();
    }

    private static void ApplyJsonDetail(string path, PackDetail spec, ref string state, ref string detail)
    {
        try
        {
            if (!File.Exists(path)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;

            if (!string.IsNullOrWhiteSpace(spec.WarnIfPositivePath) &&
                TryPath(root, spec.WarnIfPositivePath, out var warnVal) &&
                warnVal.ValueKind == JsonValueKind.Number && warnVal.TryGetInt32(out int count) && count > 0)
            {
                state = "warn";
                detail = $"running, but {count} poll failures in a row";
                return;
            }

            if (spec.WarnIfOlderSec is int maxAge && maxAge > 0)
            {
                var age = (DateTime.UtcNow - File.GetLastWriteTimeUtc(path)).TotalSeconds;
                if (age > maxAge)
                {
                    state = "warn";
                    detail = $"stale ({(int)age}s old)";
                    return;
                }
            }

            if (spec.Fields.Count > 0)
            {
                var parts = new List<string>();
                foreach (var f in spec.Fields)
                {
                    if (TryPath(root, f, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
                        parts.Add($"{f}={v}");
                }
                if (parts.Count > 0) detail = string.Join(" · ", parts);
            }
        }
        catch { }
    }

    private static bool TryPath(JsonElement el, string dotted, out JsonElement val)
    {
        val = el;
        foreach (var part in dotted.Split('.'))
        {
            if (val.ValueKind != JsonValueKind.Object || !val.TryGetProperty(part, out val))
                return false;
        }
        return true;
    }

    private async Task<object> ActAsync(string packId, string svcId, string action, bool approved, CancellationToken ct)
    {
        ReloadPacks();
        var pack = string.IsNullOrWhiteSpace(packId)
            ? _active.FirstOrDefault(p => p.Def.Services.Any(s => s.Id == svcId))
            : _active.FirstOrDefault(p => p.Def.Id.Equals(packId, StringComparison.OrdinalIgnoreCase));
        if (pack is null) return new { ok = false, message = "Active pack not found." };

        var svc = pack.Def.Services.FirstOrDefault(s => s.Id == svcId);
        if (svc is null) return new { ok = false, message = "Service not found." };

        List<PackStep>? steps;
        if (!svc.Actions.TryGetValue(action, out steps))
        {
            if (action == "restart" && svc.Actions.TryGetValue("stop", out var stopSteps) && svc.Actions.TryGetValue("start", out var startSteps))
                steps = stopSteps.Concat(startSteps).ToList();
            else
                return new { ok = false, message = "That service has no such control." };
        }

        var actionKey = $"{svc.Id}:{action}";
        pack.Ref.ApprovedActions ??= new List<string>();
        if (!approved && !pack.Ref.ApprovedActions.Contains(actionKey, StringComparer.OrdinalIgnoreCase))
        {
            var preview = steps.Select(st => DescribeStep(st, pack.EffectiveVars)).ToList();
            return new { ok = false, needsConsent = true, packId = pack.Def.Id, id = svc.Id, name = svc.Name, action, steps = preview };
        }

        if (approved && !pack.Ref.ApprovedActions.Contains(actionKey, StringComparer.OrdinalIgnoreCase))
        {
            pack.Ref.ApprovedActions.Add(actionKey);
            _ctx?.Save();
        }

        foreach (var st in steps)
        {
            ct.ThrowIfCancellationRequested();
            await ExecuteStepAsync(st, pack.EffectiveVars, ct);
        }

        await Task.Delay(2500, ct);
        var snap = await CheckAsync(ct);
        return new { ok = true, message = $"{svc.Name}: {action} triggered.", status = snap };
    }

    private static string DescribeStep(PackStep st, IReadOnlyDictionary<string, string> vars)
    {
        if (!string.IsNullOrWhiteSpace(st.Touch)) return $"touch {PackLoader.Expand(st.Touch, vars)}";
        if (!string.IsNullOrWhiteSpace(st.Remove)) return $"remove {PackLoader.Expand(st.Remove, vars)}";
        if (!string.IsNullOrWhiteSpace(st.SchtaskRun)) return $"schtasks /run /tn {st.SchtaskRun}";
        if (st.Run is { Count: > 0 }) return $"run {string.Join(" ", st.Run.Select(x => PackLoader.Expand(x, vars)))}";
        return "step";
    }

    private static async Task ExecuteStepAsync(PackStep st, IReadOnlyDictionary<string, string> vars, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(st.Touch))
        {
            var path = PackLoader.Expand(st.Touch, vars);
            if (!PackLoader.IsInsideVarsRoot(path, vars))
                throw new InvalidOperationException($"Refusing touch outside pack vars root: {path}");
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            await File.WriteAllTextAsync(path, DateTime.Now.ToString("s") + " elauncher", ct);
        }

        if (!string.IsNullOrWhiteSpace(st.Remove))
        {
            var path = PackLoader.Expand(st.Remove, vars);
            if (!PackLoader.IsInsideVarsRoot(path, vars))
                throw new InvalidOperationException($"Refusing remove outside pack vars root: {path}");
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        if (!string.IsNullOrWhiteSpace(st.SchtaskRun))
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            psi.ArgumentList.Add("/run");
            psi.ArgumentList.Add("/tn");
            psi.ArgumentList.Add(st.SchtaskRun);
            Process.Start(psi)?.Dispose();
        }

        if (st.Run is { Count: > 0 })
        {
            var exe = PackLoader.Expand(st.Run[0], vars);
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            if (!string.IsNullOrWhiteSpace(st.Cwd))
                psi.WorkingDirectory = PackLoader.Expand(st.Cwd, vars);
            for (int i = 1; i < st.Run.Count; i++)
                psi.ArgumentList.Add(PackLoader.Expand(st.Run[i], vars));

            if (st.WaitMs is int waitMs && waitMs > 0)
            {
                using var p = Process.Start(psi);
                if (p is not null)
                {
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    cts.CancelAfter(waitMs);
                    try { await p.WaitForExitAsync(cts.Token); }
                    catch (OperationCanceledException) { }
                }
            }
            else
            {
                Process.Start(psi)?.Dispose();
            }
        }
    }

    private static BoardSnapshot? ReadBoard(PackBoard board, IReadOnlyDictionary<string, string> vars)
    {
        try
        {
            var file = PackLoader.Expand(board.File, vars);
            if (!File.Exists(file)) return null;
            var lineRegex = new Regex(string.IsNullOrWhiteSpace(board.Match) ? "^- " : board.Match);
            var sections = board.SectionMatch ?? new List<string>();
            bool inSection = sections.Count == 0;
            var lines = new List<string>();
            int max = board.Max > 0 ? board.Max : 5;

            foreach (var line in File.ReadLines(file))
            {
                if (sections.Count > 0 && line.StartsWith("## "))
                {
                    if (inSection) break;
                    inSection = sections.Any(s => line.Contains(s, StringComparison.OrdinalIgnoreCase));
                    continue;
                }
                if (!inSection || !lineRegex.IsMatch(line)) continue;
                var t = Regex.Replace(line, @"^[-*]\s+", "").Replace("**", "").Replace("`", "");
                t = Regex.Replace(t, @"\[\[([^\]|]+)\|?([^\]]*)\]\]", m => m.Groups[2].Value.Length > 0 ? m.Groups[2].Value : m.Groups[1].Value);
                if (t.Length > 150) t = t[..147].TrimEnd() + "…";
                lines.Add(t);
                if (lines.Count >= max) break;
            }
            return lines.Count > 0 ? new BoardSnapshot(board.Title, Path.GetFileName(file), lines) : null;
        }
        catch { return null; }
    }

    private sealed record TaskInfo(string State, DateTime? LastRun, int LastResult, bool Exists);

    private static TaskInfo QuerySchtask(string name)
    {
        try
        {
            var t = Type.GetTypeFromProgID("Schedule.Service");
            if (t is null) return new TaskInfo("unknown", null, 0, false);
            dynamic svc = Activator.CreateInstance(t)!;
            svc.Connect();
            dynamic task = svc.GetFolder("\\").GetTask(name);
            int st = (int)task.State;
            DateTime? last = null;
            try { var d = (DateTime)task.LastRunTime; if (d.Year > 2000) last = d; } catch { }
            int res = 0; try { res = (int)task.LastTaskResult; } catch { }
            string state = st switch { 1 => "disabled", 4 => "running", 2 => "queued", _ => "ready" };
            return new TaskInfo(state, last, res, true);
        }
        catch { return new TaskInfo("missing", null, 0, false); }
    }

    private static bool PidAlive(string pidFile, string processName)
    {
        try
        {
            if (!File.Exists(pidFile)) return false;
            var txt = File.ReadAllText(pidFile).Trim();
            var digits = new string(txt.TakeWhile(char.IsDigit).ToArray());
            if (!int.TryParse(digits, out var pid)) return false;
            using var p = Process.GetProcessById(pid);
            return !p.HasExited && (string.IsNullOrEmpty(processName) || p.ProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    private static string Ago(DateTime? t)
    {
        if (t is null) return "never";
        var d = DateTime.Now - t.Value;
        if (d.TotalMinutes < 1) return "just now";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes} min ago";
        if (d.TotalDays < 1) return $"{(int)d.TotalHours} h ago";
        return $"{(int)d.TotalDays} d ago";
    }
}
