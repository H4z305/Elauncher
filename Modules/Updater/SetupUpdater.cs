using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Updater.Sources;

namespace EmilyLauncher.Modules.Updater;

internal sealed class SetupUpdater : ILauncherModule
{
    public string Id => "updater";
    public string Name => "Setup Updater";
    public bool Optional => true;
    public bool DefaultEnabled => true;

    private static readonly JsonSerializerOptions NdjsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    private readonly IReadOnlyList<IUpdateSource> _sources;
    private readonly object _applyLock = new();
    private CancellationTokenSource? _applyCts;
    private ModuleContext? _ctx;
    private List<UpdateItem> _lastItems = new();
    private bool _running;

    private static readonly HashSet<string> ProtectedAutoCloseProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "registry", "idle", "dwm", "csrss", "wininit", "winlogon", "services", "lsass",
        "svchost", "conhost", "explorer", "dllhost", "runtimebroker", "taskhostw", "sihost",
        "ctfmon", "smartscreen", "msiexec", "trustedinstaller", "tiworker", "wmiprvse",
        "searchhost", "startmenuexperiencehost", "textinputhost", "shellexperiencehost",
        "applicationframehost", "audiodg", "widgetservice", "widgets", "fontdrvhost",
        "securityhealthservice", "msmpeng", "nissrv", "searchindexer", "searchprotocolhost",
        "searchfilterhost", "gameinputredistservice",
        "pwsh", "powershell", "cmd", "windowsterminal", "wt", "openconsole",
        "elauncher", "orca", "orca-sidecar", "orca-terminal-host",
        "claude", "codex", "gemini", "agy", "opencode",
        "winget", "wingetutil", "choco", "scoop", "pip", "uv", "npm", "pnpm", "node",
        "python", "dotnet", "cargo", "rustup", "git", "msedgewebview2",
        "brave", "chrome", "firefox", "msedge", "discord", "code", "cursor", "windsurf",
    };

    public bool IsRunning => _running;
    public int LastPendingCount => _lastItems.Count(i => i.Wanted);

    public SetupUpdater(IReadOnlyList<IUpdateSource>? customSources = null)
    {
        _sources = customSources ?? new IUpdateSource[]
        {
            new WingetSource(),
            new ChocoSource(),
            new NpmSource(),
            new PnpmSource(),
            new RustupSource(),
            new CargoSource(),
            new UvSource(),
            new PipSource(),
            new ScoopSource(),
            new WindowsUpdateSource(),
        };
    }

    public Task StartAsync(ModuleContext ctx, CancellationToken ct)
    {
        _ctx = ctx;
        return Task.CompletedTask;
    }

    public Task StopAsync() => Task.CompletedTask;

    public IEnumerable<SysAction> Actions()
    {
        yield return new SysAction("updater:open", "Update setup…", "Scan & update apps, runtimes, and tools", "System", false);
    }

    public IEnumerable<StatusChip> Chips()
    {
        int pending = LastPendingCount;
        if (pending <= 0) yield break;
        yield return new StatusChip("updater", $"{pending} updates", "warn", "Pending software updates — click to open Updates");
    }

    public async Task<object?> HandleAsync(string verb, JsonElement args, CancellationToken ct)
    {
        string S(string k) => args.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        bool B(string k) => args.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;

        switch (verb)
        {
            case "scan":
            {
                if (_ctx is null) return new { ok = false, error = "Updater not initialized." };
                var cfg = _ctx.Config();
                var (items, sourcesMeta, errors) = await ListAllAsync(cfg, ct).ConfigureAwait(false);
                _lastItems = items.ToList();
                cfg.Settings.Updater ??= new UpdaterSettings();
                cfg.Settings.Updater.LastCheckUtc = DateTimeOffset.UtcNow.ToString("O");
                _ctx.Save();
                return new
                {
                    @event = "scanDone",
                    ok = true,
                    items,
                    sources = sourcesMeta,
                    errors,
                    topgrade = new
                    {
                        detected = TopgradeRunner.Detected,
                        configPath = TopgradeRunner.FindConfigPath() ?? "",
                    },
                    preventAutoRestart = cfg.Settings.Updater.PreventAutoRestart,
                    preventAutoLaunch = cfg.Settings.Updater.PreventAutoLaunch,
                    blocklist = cfg.Settings.Updater.Blocklist ?? new List<string>(),
                    restartGuard = RestartGuard.Instance.Snapshot(),
                };
            }

            case "apply":
            {
                if (_ctx is null) return new { ok = false, error = "Updater not initialized." };
                if (_running) return new { ok = false, error = "An update run is already in progress." };

                var selectedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (args.TryGetProperty("keys", out var keysEl) && keysEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in keysEl.EnumerateArray())
                        if (el.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(el.GetString()))
                            selectedKeys.Add(el.GetString()!);
                }

                var cfg = _ctx.Config();
                cfg.Settings.Updater ??= new UpdaterSettings();
                bool preventAutoRestart = args.TryGetProperty("preventAutoRestart", out var parEl)
                    ? parEl.ValueKind == JsonValueKind.True
                    : cfg.Settings.Updater.PreventAutoRestart;
                bool preventAutoLaunch = args.TryGetProperty("preventAutoLaunch", out var palEl)
                    ? palEl.ValueKind == JsonValueKind.True
                    : cfg.Settings.Updater.PreventAutoLaunch;
                bool runElevated = B("runElevated");
                bool createRestorePoint = B("createRestorePoint");
                bool interactive = B("interactive");
                return await ApplySelectedAsync(selectedKeys, runElevated, createRestorePoint, preventAutoRestart, preventAutoLaunch, interactive, ct).ConfigureAwait(false);
            }

            case "cancelApply":
            {
                CancellationTokenSource? cts;
                lock (_applyLock) cts = _applyCts;
                if (cts is null)
                    return new { @event = "stopRequested", ok = false, message = "No update batch is currently running." };
                cts.Cancel();
                PostLog("updater", "", "Stop requested — stopping active update...");
                return new { @event = "stopRequested", ok = true };
            }

            case "setPreventAutoLaunch":
            {
                if (_ctx is null) return new { ok = false, error = "Updater not initialized." };
                bool enabled = B("enabled");
                var cfg = _ctx.Config();
                cfg.Settings.Updater ??= new UpdaterSettings();
                cfg.Settings.Updater.PreventAutoLaunch = enabled;
                _ctx.Save();
                return new { @event = "autoLaunchSettingUpdated", ok = true, preventAutoLaunch = enabled };
            }

            case "autoCloseNoticeSeen":
            {
                if (_ctx is null) return new { ok = false, error = "Updater not initialized." };
                (_ctx.Config().Settings.Updater ??= new UpdaterSettings()).AutoCloseNotice = false;
                _ctx.Save();
                return new { @event = "autoCloseNoticeSeen", ok = true };
            }

            case "setPreventAutoRestart":
            {
                if (_ctx is null) return new { ok = false, error = "Updater not initialized." };
                bool enabled = B("enabled");
                var cfg = _ctx.Config();
                cfg.Settings.Updater ??= new UpdaterSettings();
                cfg.Settings.Updater.PreventAutoRestart = enabled;
                _ctx.Save();
                if (!enabled && !_running)
                    RestartGuard.Instance.ReleaseShield();
                return new { @event = "restartSettingUpdated", ok = true, preventAutoRestart = enabled, status = RestartGuard.Instance.Snapshot() };
            }

            case "restartStatus":
                return new
                {
                    @event = "restartStatus",
                    ok = true,
                    status = RestartGuard.Instance.Snapshot(),
                    rebootState = WuShield.WuShieldModule.InspectReboot(),
                };

            case "restartDecision":
            {
                var choice = S("choice").ToLowerInvariant();
                if (choice == "later")
                {
                    RestartGuard.TryAbortPendingShutdownWithFallback();
                    var snap = RestartGuard.Instance.ChooseLater(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(2));
                    PostLog("restart-guard", "", "Update complete — continuing without restarting (2 min background restart shield active).");
                    return new { @event = "restartDecisionDone", ok = true, choice, message = "Staying on Windows — automatic restarts stay blocked for 2 minutes.", status = snap };
                }
                if (choice == "release")
                {
                    var snap = RestartGuard.Instance.ReleaseShield(DateTimeOffset.UtcNow);
                    return new { @event = "restartDecisionDone", ok = true, choice, message = "Restart shield turned off.", status = snap };
                }
                if (choice == "restart-now")
                {
                    var (ok, msg) = RestartGuard.ScheduleUserRestart(10);
                    return new { @event = "restartDecisionDone", ok, choice, message = msg, status = RestartGuard.Instance.Snapshot() };
                }
                if (choice == "cancel-restart")
                {
                    var (ok, aborted, msg) = RestartGuard.CancelUserRestart();
                    return new { @event = "restartDecisionDone", ok, aborted, choice, message = msg, status = RestartGuard.Instance.Snapshot() };
                }
                return new { ok = false, error = $"Unknown restart decision '{choice}'." };
            }

            case "blocklistAdd":
            {
                if (_ctx is null) return new { ok = false, error = "Updater not initialized." };
                var rule = S("rule").Trim();
                if (string.IsNullOrWhiteSpace(rule))
                    return new { ok = false, error = "Enter a package ID or app name to blocklist." };
                var cfg = _ctx.Config();
                cfg.Settings.Updater ??= new UpdaterSettings();
                cfg.Settings.Updater.Blocklist ??= new List<string>();
                if (!cfg.Settings.Updater.Blocklist.Contains(rule, StringComparer.OrdinalIgnoreCase))
                    cfg.Settings.Updater.Blocklist.Add(rule);
                _ctx.Save();
                _lastItems = ApplySettingsFlags(_lastItems, cfg).ToList();
                return new { @event = "blocklistUpdated", ok = true, blocklist = cfg.Settings.Updater.Blocklist, items = _lastItems };
            }

            case "blocklistAddMany":
            {
                if (_ctx is null) return new { ok = false, error = "Updater not initialized." };
                var cfg = _ctx.Config();
                cfg.Settings.Updater ??= new UpdaterSettings();
                cfg.Settings.Updater.Blocklist ??= new List<string>();
                int added = 0;
                if (args.TryGetProperty("rules", out var rulesEl) && rulesEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in rulesEl.EnumerateArray())
                    {
                        var r = el.ValueKind == JsonValueKind.String ? (el.GetString() ?? "").Trim() : "";
                        if (string.IsNullOrWhiteSpace(r)) continue;
                        if (!cfg.Settings.Updater.Blocklist.Contains(r, StringComparer.OrdinalIgnoreCase))
                        {
                            cfg.Settings.Updater.Blocklist.Add(r);
                            added++;
                        }
                    }
                }
                if (added > 0) _ctx.Save();
                _lastItems = ApplySettingsFlags(_lastItems, cfg).ToList();
                return new { @event = "blocklistUpdated", ok = true, added, blocklist = cfg.Settings.Updater.Blocklist, items = _lastItems };
            }

            case "blocklistRemove":
            {
                if (_ctx is null) return new { ok = false, error = "Updater not initialized." };
                var rule = S("rule").Trim();
                var cfg = _ctx.Config();
                cfg.Settings.Updater ??= new UpdaterSettings();
                cfg.Settings.Updater.Blocklist ??= new List<string>();
                cfg.Settings.Updater.Blocklist.RemoveAll(x => x.Equals(rule, StringComparison.OrdinalIgnoreCase));
                _ctx.Save();
                _lastItems = ApplySettingsFlags(_lastItems, cfg).ToList();
                return new { @event = "blocklistUpdated", ok = true, blocklist = cfg.Settings.Updater.Blocklist, items = _lastItems };
            }

            case "exclude":
            {
                if (_ctx is null) return new { ok = false, error = "Updater not initialized." };
                var key = S("key");
                bool exclude = B("exclude");
                var cfg = _ctx.Config();
                cfg.Settings.Updater ??= new UpdaterSettings();
                cfg.Settings.Updater.ExcludedIds ??= new List<string>();
                if (exclude)
                {
                    if (!cfg.Settings.Updater.ExcludedIds.Contains(key, StringComparer.OrdinalIgnoreCase))
                        cfg.Settings.Updater.ExcludedIds.Add(key);
                }
                else
                {
                    cfg.Settings.Updater.ExcludedIds.RemoveAll(x => x.Equals(key, StringComparison.OrdinalIgnoreCase));
                }
                _ctx.Save();
                _lastItems = ApplySettingsFlags(_lastItems, cfg).ToList();
                return new { @event = "settingsUpdated", ok = true, items = _lastItems };
            }

            // Not this version, but the next one again.
            case "skipVersion":
            {
                if (_ctx is null) return new { ok = false, error = "Updater not initialized." };
                var cfg = _ctx.Config();
                var skipped = (cfg.Settings.Updater ??= new UpdaterSettings()).SkippedVersions ??= new Dictionary<string, string>();
                var key = S("key");
                if (B("skip") && _lastItems.FirstOrDefault(i => ItemKey(i).Equals(key, StringComparison.OrdinalIgnoreCase)) is { } item) skipped[ItemKey(item)] = item.Available;
                else skipped.Remove(key);
                _ctx.Save();
                _lastItems = ApplySettingsFlags(_lastItems, cfg).ToList();
                return new { @event = "settingsUpdated", ok = true, items = _lastItems, skippedVersions = skipped };
            }

            case "holdMajor":
            {
                if (_ctx is null) return new { ok = false, error = "Updater not initialized." };
                var key = S("key");
                var major = S("major");
                bool hold = B("hold");
                var cfg = _ctx.Config();
                cfg.Settings.Updater ??= new UpdaterSettings();
                cfg.Settings.Updater.Holds ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (hold && !string.IsNullOrWhiteSpace(major))
                    cfg.Settings.Updater.Holds[key] = major;
                else
                    cfg.Settings.Updater.Holds.Remove(key);
                _ctx.Save();
                _lastItems = ApplySettingsFlags(_lastItems, cfg).ToList();
                return new { @event = "settingsUpdated", ok = true, items = _lastItems };
            }

            case "setSource":
            {
                if (_ctx is null) return new { ok = false, error = "Updater not initialized." };
                var sourceId = S("sourceId");
                bool enabled = B("enabled");
                var cfg = _ctx.Config();
                cfg.Settings.Updater ??= new UpdaterSettings();
                cfg.Settings.Updater.Sources ??= new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                cfg.Settings.Updater.Sources[sourceId] = enabled;
                _ctx.Save();
                return new { @event = "sourceToggled", ok = true, sourceId, enabled };
            }

            case "releaseNotes":
            {
                var source = S("source");
                var id = S("id");
                var url = source.Equals("winget", StringComparison.OrdinalIgnoreCase)
                    ? await WingetSource.LookupReleaseNotesAsync(id, ct).ConfigureAwait(false)
                    : source.Equals("npm", StringComparison.OrdinalIgnoreCase)
                        ? await NpmSource.LookupReleaseNotesAsync(id, ct).ConfigureAwait(false)
                        : _lastItems.FirstOrDefault(i => i.Source == source && i.Id == id)?.NotesUrl ?? "";
                // The page cannot open windows. The address comes from the package, so only a plain web address is opened.
                bool ok = Uri.TryCreate(url, UriKind.Absolute, out var web) && web.Scheme == Uri.UriSchemeHttps;
                if (ok) PcEdge.OpenWeb(web!.AbsoluteUri);
                return new { @event = "releaseNotes", ok, source, id };
            }

            case "topgradeDryRun":
            {
                var (ok, output) = await TopgradeRunner.DryRunAsync(ct).ConfigureAwait(false);
                return new { @event = "topgradeDryRun", ok, output };
            }

            case "topgradeRun":
            {
                var (ok, msg) = TopgradeRunner.LaunchInTerminal();
                return new { @event = "topgradeRun", ok, message = msg };
            }
        }

        return new { error = $"Unknown updater verb '{verb}'." };
    }

    public async Task<(IReadOnlyList<UpdateItem> Items, IReadOnlyList<object> SourcesMeta, IReadOnlyDictionary<string, string> Errors)> ListAllAsync(
        Config cfg,
        CancellationToken ct = default)
    {
        var updCfg = cfg.Settings.Updater ?? new UpdaterSettings();
        var bag = new ConcurrentBag<UpdateItem>();
        var errors = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var meta = new List<object>();

        var tasks = new List<Task>();
        foreach (var src in _sources)
        {
            bool detected = src.Detected;
            bool enabled = updCfg.Sources.TryGetValue(src.Id, out var explicitOn) ? explicitOn : src.DefaultEnabled;
            meta.Add(new { id = src.Id, name = src.DisplayName, detected, enabled });

            if (!detected || !enabled) continue;

            tasks.Add(Task.Run(async () =>
            {
                using var srcCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                srcCts.CancelAfter(TimeSpan.FromSeconds(90));
                try
                {
                    var items = await src.ListAsync(srcCts.Token).ConfigureAwait(false);
                    foreach (var it in items) bag.Add(it);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    errors[src.Id] = "Timed out after 90s.";
                }
                catch (Exception ex)
                {
                    errors[src.Id] = ex.Message;
                }
            }, ct));
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);

        var runningProcs = SnapshotRunningProcessNames();
        var rawList = bag
            .OrderBy(i => SourceOrderIndex(i.Source))
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .Select(i => EnrichRunningFlag(i, cfg, runningProcs))
            .ToList();

        var final = ApplySettingsFlags(rawList, cfg);
        return (final, meta, errors);
    }

    public static bool IsBackgroundCheckDue(UpdaterSettings? upd, DateTimeOffset nowUtc)
    {
        var cadence = (upd?.Cadence ?? "weekly").Trim().ToLowerInvariant();
        TimeSpan interval = cadence switch
        {
            "daily" => TimeSpan.FromHours(24),
            "weekly" => TimeSpan.FromDays(7),
            _ => TimeSpan.Zero,
        };
        if (interval <= TimeSpan.Zero) return false;
        if (!DateTimeOffset.TryParse(upd?.LastCheckUtc, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var last))
            return true;
        return (nowUtc - last) >= interval;
    }

    public async Task<(object? Payload, int PendingCount)> RunBackgroundScanAsync(CancellationToken ct = default)
    {
        if (_ctx is null || _running) return (null, 0);
        var cfg = _ctx.Config();
        var (items, sourcesMeta, errors) = await ListAllAsync(cfg, ct).ConfigureAwait(false);
        _lastItems = items.ToList();
        cfg.Settings.Updater ??= new UpdaterSettings();
        cfg.Settings.Updater.LastCheckUtc = DateTimeOffset.UtcNow.ToString("O");
        _ctx.Save();

        int pending = LastPendingCount;
        var payload = new
        {
            @event = "scanDone",
            ok = true,
            background = true,
            items,
            sources = sourcesMeta,
            errors,
            topgrade = new
            {
                detected = TopgradeRunner.Detected,
                configPath = TopgradeRunner.FindConfigPath() ?? "",
            },
        };
        return (payload, pending);
    }

    private async Task<object> ApplySelectedAsync(
        HashSet<string> selectedKeys,
        bool runElevated,
        bool createRestorePoint,
        bool preventAutoRestart,
        bool preventAutoLaunch,
        bool interactive,
        CancellationToken ct)
    {
        _running = true;
        bool holdAfterUpdate = false;
        using var applyCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (_applyLock) _applyCts = applyCts;
        var token = applyCts.Token;
        RestartGuard.Instance.BeginUpdateBatch(preventAutoRestart);
        try
        {
            var cfg = _ctx!.Config();
            if (_lastItems.Count == 0)
            {
                var (scanned, _, _) = await ListAllAsync(cfg, token).ConfigureAwait(false);
                _lastItems = scanned.ToList();
            }

            _lastItems = ApplySettingsFlags(_lastItems, cfg).ToList();
            var toApply = _lastItems
                .Where(i => i.Wanted && !i.Blocklisted)
                .Where(i => selectedKeys.Count == 0 || selectedKeys.Contains(ItemKey(i)))
                .ToList();

            if (toApply.Count == 0)
                return new { @event = "applyDone", ok = false, message = "No eligible updates selected." };

            var preReboot = WuShield.WuShieldModule.InspectReboot();

            // 1. Desktop snapshot BEFORE updates run (for post-update auto-tidy into Inbox).
            var preDesktop = new HashSet<string>(
                Desktop.Scan(cfg).Select(d => d.File),
                StringComparer.OrdinalIgnoreCase);

            // 2. Optional restore point (off by default).
            if (createRestorePoint)
            {
                PostLog("restore-point", "", "Creating system restore point (UAC)...");
                var rp = await _ctx.Elevation.RunAsync(
                    new[] { "restore-point" },
                    line => PostLog("restore-point", "", line),
                    token).ConfigureAwait(false);
                if (!rp.Ok)
                    PostLog("restore-point", "", $"Restore point warning: {rp.Message}");
            }

            if (preventAutoRestart)
                PostLog("restart-guard", "", "Restart Guard active — holding installer reboot requests until you choose.");

            _ctx.Post("mod:updater", new
            {
                @event = "applyStart",
                total = toApply.Count,
                items = toApply.Select(x => new
                {
                    key = ItemKey(x),
                    source = x.Source,
                    id = x.Id,
                    name = x.Name,
                    current = x.Current,
                    available = x.Available,
                }),
            });

            // 3. Run sources strictly sequentially.
            var results = new List<object>();
            var succeededKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var rebootNotes = new List<string>();
            var autoClosed = new List<string>();
            using var installerApps = preventAutoLaunch ? new InstallerApps() : null;
            UpdaterExec.ToolStarted = installerApps is null ? null : installerApps.AddTool;
            bool installerRebootRequired = false;
            bool rebootLikelyApplied = false;
            bool cancelled = false;
            int okCount = 0, failCount = 0;

            try
            {
                foreach (var src in _sources)
                {
                    token.ThrowIfCancellationRequested();
                    var srcItems = toApply.Where(i => i.Source.Equals(src.Id, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (srcItems.Count == 0) continue;

                    PostLog(src.Id, "", $"=== Updating {srcItems.Count} item(s) via {src.DisplayName}{(interactive ? " [interactive]" : "")} ===");
                    await foreach (var ev in src.ApplyWithOptionsAsync(srcItems, runElevated, _ctx.Elevation, interactive, token).ConfigureAwait(false))
                    {
                        if (ev.Type == "log" || ev.Type == "error")
                        {
                            PostLog(ev.Source, ev.Id, ev.Line);
                        }
                        else if (ev.Type == "itemStart")
                        {
                            _ctx.Post("mod:updater", new
                            {
                                @event = "itemStart",
                                key = $"{ev.Source}:{ev.Id}",
                                source = ev.Source,
                                id = ev.Id,
                                stage = ev.Stage ?? "downloading",
                                percent = ev.Percent ?? 0,
                                line = ev.Line,
                            });
                        }
                        else if (ev.Type == "itemProgress")
                        {
                            _ctx.Post("mod:updater", new
                            {
                                @event = "itemProgress",
                                key = $"{ev.Source}:{ev.Id}",
                                source = ev.Source,
                                id = ev.Id,
                                stage = ev.Stage ?? "downloading",
                                percent = ev.Percent,
                                line = ev.Line,
                            });
                        }
                        else if (ev.Type == "itemDone")
                        {
                            bool ok = ev.Ok == true;
                            var item = srcItems.FirstOrDefault(x => x.Id.Equals(ev.Id, StringComparison.OrdinalIgnoreCase));
                            if (ev.RebootRequired == true)
                            {
                                installerRebootRequired = true;
                                rebootNotes.Add($"{item?.Name ?? ev.Id} requested a restart");
                            }
                            if (ok)
                            {
                                okCount++;
                                succeededKeys.Add($"{ev.Source}:{ev.Id}");
                                if (item is not null && (item.Flags.Contains("reboot-likely") || src.Id == "windows-update"))
                                {
                                    rebootLikelyApplied = true;
                                    if (ev.RebootRequired != true)
                                        rebootNotes.Add($"{item.Name} may require a restart");
                                }
                                if (installerApps is not null)
                                {
                                    await Task.Delay(350, CancellationToken.None).ConfigureAwait(false);
                                    var closedNow = installerApps.AskToClose();
                                    if (closedNow.Count > 0)
                                    {
                                        autoClosed.AddRange(closedNow);
                                        PostLog(ev.Source, ev.Id, $"Closed background app(s) started by the installer: {string.Join(", ", closedNow.Distinct(StringComparer.OrdinalIgnoreCase))}");
                                    }
                                }
                            }
                            else
                            {
                                failCount++;
                            }

                            WriteHistoryLine(new
                            {
                                ts = DateTimeOffset.UtcNow.ToString("O"),
                                source = ev.Source,
                                id = ev.Id,
                                name = item?.Name ?? ev.Id,
                                from = item?.Current ?? "",
                                to = item?.Available ?? "",
                                ok,
                                rebootRequired = ev.RebootRequired == true,
                                message = ev.Line,
                            });

                            var resObj = new { source = ev.Source, id = ev.Id, ok, rebootRequired = ev.RebootRequired == true, message = ev.Line, reason = ok ? "" : UpdaterExec.FailureReason(ev.Line) };
                            results.Add(resObj);
                            _ctx.Post("mod:updater", new { @event = "itemDone", source = ev.Source, id = ev.Id, ok, rebootRequired = ev.RebootRequired == true, line = ev.Line, reason = ok ? "" : UpdaterExec.FailureReason(ev.Line) });
                        }

                        if (preventAutoRestart)
                            RestartGuard.PollAbortPendingShutdown();
                    }
                }
            }
            catch (OperationCanceledException) when (applyCts.IsCancellationRequested)
            {
                cancelled = true;
                PostLog("updater", "", "Update batch stopped by user.");
            }

            if (installerApps is not null && okCount > 0)
            {
                await Task.Delay(500, CancellationToken.None).ConfigureAwait(false);
                var tailClosed = installerApps.AskToClose();
                if (tailClosed.Count > 0)
                {
                    autoClosed.AddRange(tailClosed);
                    PostLog("updater", "", $"Closed background app(s) started by the installer: {string.Join(", ", tailClosed.Distinct(StringComparer.OrdinalIgnoreCase))}");
                }
            }

            if (preventAutoRestart)
                RestartGuard.PollAbortPendingShutdown();

            var postReboot = WuShield.WuShieldModule.InspectReboot();
            var preGuardSnap = RestartGuard.Instance.Snapshot();
            int blockedCount = preGuardSnap.BlockedCount;
            if (blockedCount > 0)
                rebootNotes.Insert(0, $"Blocked {blockedCount} automatic restart attempt(s)");
            if (postReboot.RebootRequired || postReboot.CbsRebootPending)
                rebootNotes.Add("Windows Update / CBS reports reboot pending");
            else if (postReboot.PendingFileRename && !preReboot.PendingFileRename)
                rebootNotes.Add("Installers queued files for replacement on next restart");

            bool recommended = installerRebootRequired || blockedCount > 0 || rebootLikelyApplied ||
                postReboot.RebootRequired || postReboot.CbsRebootPending ||
                (postReboot.PendingFileRename && !preReboot.PendingFileRename);
            bool shouldAsk = preventAutoRestart && (okCount > 0 || recommended);
            holdAfterUpdate = shouldAsk;
            var guardSnap = RestartGuard.Instance.EndUpdateBatch(holdAfterUpdate, DateTimeOffset.UtcNow);

            // 4. Post-update desktop shortcut auto-tidy into Inbox (undoable batch update-<ts>).
            string tidyBatch = "";
            int tidiedCount = 0;
            try
            {
                var postItems = Desktop.Scan(cfg);
                var dropped = postItems.Where(d => !preDesktop.Contains(d.File)).ToList();
                if (dropped.Count > 0)
                {
                    tidyBatch = "update-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    var tidyFolder = string.IsNullOrWhiteSpace(cfg.Settings.TidyFolder)
                        ? Paths.ShortcutsDefault
                        : cfg.Settings.TidyFolder;
                    var moved = Desktop.Tidy(dropped.Select(d => d.File), tidyFolder, tidyBatch);
                    var movedMap = moved.Where(m => string.IsNullOrEmpty(m.Error) && !string.IsNullOrEmpty(m.To))
                        .ToDictionary(m => m.From, m => m.To, StringComparer.OrdinalIgnoreCase);

                    if (movedMap.Count > 0)
                    {
                        var usedIds = new HashSet<string>(cfg.Apps.Select(a => a.Id), StringComparer.OrdinalIgnoreCase);
                        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                        foreach (var d in dropped)
                        {
                            if (!movedMap.TryGetValue(d.File, out var dest)) continue;
                            var id = Store.Slug(d.Name);
                            var baseId = id;
                            for (int n = 2; !usedIds.Add(id); n++) id = baseId + "-" + n;

                            cfg.Apps.Add(new AppEntry
                            {
                                Id = id,
                                Name = d.Name,
                                Cat = "Inbox",
                                Kind = "app",
                                Path = dest,
                                Note = Path.GetFileName(d.Target),
                                GameId = d.GameId,
                                Batch = tidyBatch,
                                Added = now,
                            });
                            tidiedCount++;
                        }
                        cfg.Settings.LastImportBatch = tidyBatch;
                        _ctx.Save();
                        PostLog("desktop", "", $"Auto-tidied {tidiedCount} new desktop shortcut(s) into Inbox (batch {tidyBatch}).");
                    }
                }
            }
            catch (Exception ex)
            {
                _ctx.Log("post-update desktop tidy failed", ex);
            }

            _lastItems.RemoveAll(i => succeededKeys.Contains(ItemKey(i)));

            return new
            {
                @event = "applyDone",
                ok = !cancelled && failCount == 0,
                cancelled,
                okCount,
                failCount,
                autoClosed = autoClosed.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                results,
                remainingItems = _lastItems,
                tidyBatch,
                tidiedCount,
                restartPrompt = new
                {
                    shouldAsk,
                    recommended,
                    blockedCount,
                    reasons = rebootNotes.Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToArray(),
                    rebootState = postReboot,
                    guard = guardSnap,
                },
            };
        }
        finally
        {
            lock (_applyLock) _applyCts = null;
            UpdaterExec.ToolStarted = null;
            if (RestartGuard.Instance.Snapshot().IsUpdating)
                RestartGuard.Instance.EndUpdateBatch(holdAfterUpdate, DateTimeOffset.UtcNow);
            _running = false;
        }
    }

    public static bool ShouldCloseAutoLaunchedProcess(string processName, string exePath, int sessionId)
    {
        if (sessionId <= 0) return false;
        if (string.IsNullOrWhiteSpace(processName)) return false;
        if (ProtectedAutoCloseProcesses.Contains(processName.Trim())) return false;

        if (!string.IsNullOrWhiteSpace(exePath))
        {
            if (exePath.Contains(@"\Windows\System32\", StringComparison.OrdinalIgnoreCase) ||
                exePath.Contains(@"\Windows\SysWOW64\", StringComparison.OrdinalIgnoreCase) ||
                exePath.Contains(@"\Windows\Servicing\", StringComparison.OrdinalIgnoreCase) ||
                exePath.Contains(@"\Windows\SystemApps\", StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    private void PostLog(string source, string id, string line) =>
        _ctx?.Post("mod:updater", new { @event = "log", source, id, line });

    private static void WriteHistoryLine(object entry)
    {
        try
        {
            Directory.CreateDirectory(Paths.LogsDir);
            var path = Path.Combine(Paths.LogsDir, $"updates-{DateTime.Now:yyyyMMdd}.ndjson");
            File.AppendAllText(path, JsonSerializer.Serialize(entry, NdjsonOptions) + Environment.NewLine, new UTF8Encoding(false));
        }
        catch { }
    }

    public static string ItemKey(UpdateItem i) => $"{i.Source}:{i.Id}";

    public static bool IsMicrosoftUpdate(UpdateItem it)
    {
        if (it.Source.Equals("windows-update", StringComparison.OrdinalIgnoreCase))
            return false;
        return EmilyLauncher.Modules.Scanner.Categorizer.IsMicrosoftApp(
            it.Name, "", "", "app", null, it.Id, it.Id);
    }

    public static bool MatchesBlockRule(UpdateItem it, string rawRule)
    {
        var rule = (rawRule ?? "").Trim();
        if (rule.Length == 0) return false;
        if (rule.Equals("microsoft", StringComparison.OrdinalIgnoreCase) ||
            rule.Equals("@microsoft", StringComparison.OrdinalIgnoreCase))
        {
            return IsMicrosoftUpdate(it);
        }
        var key = ItemKey(it);
        if (rule.Contains(':'))
            return key.Equals(rule, StringComparison.OrdinalIgnoreCase);
        if (it.Id.Equals(rule, StringComparison.OrdinalIgnoreCase) ||
            it.Name.Equals(rule, StringComparison.OrdinalIgnoreCase))
            return true;
        if (rule.Length >= 4)
        {
            return it.Id.Contains(rule, StringComparison.OrdinalIgnoreCase)
                || it.Name.Contains(rule, StringComparison.OrdinalIgnoreCase);
        }
        return ContainsToken(it.Id, rule) || ContainsToken(it.Name, rule);
    }

    public static bool MatchesBlocklist(UpdateItem it, IReadOnlyList<string>? blocklist)
    {
        if (blocklist is null || blocklist.Count == 0) return false;
        foreach (var rule in blocklist)
        {
            if (MatchesBlockRule(it, rule))
                return true;
        }
        return false;
    }

    private static bool ContainsToken(string text, string token)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        foreach (var part in text.Split(new[] { '.', '-', '_', ' ', '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Equals(token, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static bool IsPinnedDevRuntime(UpdateItem it)
    {
        var hay = $"{it.Id} {it.Name}".ToLowerInvariant();
        string[] tokens =
        [
            "python", "miniconda", "anaconda", "conda", "nodejs", "node.js",
            "golang", "rustup", "llvm", "dotnet.sdk", ".net sdk", "javaruntime",
            "oracle.jdk", "adoptium", "temurin", "ruby", "cmake", "cuda", "postgresql", "mysql"
        ];
        return tokens.Any(t => hay.Contains(t, StringComparison.Ordinal));
    }

    internal static IReadOnlyList<UpdateItem> ApplySettingsFlags(IReadOnlyList<UpdateItem> items, Config cfg)
    {
        var upd = cfg.Settings.Updater ?? new UpdaterSettings();
        var excluded = new HashSet<string>(upd.ExcludedIds ?? [], StringComparer.OrdinalIgnoreCase);
        var blocklist = upd.Blocklist ?? [];
        var holds = upd.Holds ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        return items.Select(it =>
        {
            var key = ItemKey(it);
            bool isBlocklisted = MatchesBlocklist(it, blocklist);
            bool isExcl = isBlocklisted || excluded.Contains(key) || excluded.Contains(it.Id);
            bool isHeld = false;
            string heldMajor = "";
            if ((holds.TryGetValue(key, out var hm) || holds.TryGetValue(it.Id, out hm)) && !string.IsNullOrWhiteSpace(hm))
            {
                var availMajor = UpdaterExec.ExtractMajor(it.Available);
                if (string.Equals(availMajor, hm, StringComparison.OrdinalIgnoreCase))
                {
                    isHeld = true;
                    heldMajor = hm;
                }
            }
            bool isSkipped = upd.SkippedVersions is { } skipped && skipped.TryGetValue(key, out var version) && version.Equals(it.Available, StringComparison.OrdinalIgnoreCase);
            bool isMs = IsMicrosoftUpdate(it) || it.Name.Contains("Microsoft", StringComparison.OrdinalIgnoreCase);
            var flags = it.Flags ?? Array.Empty<string>();
            if (IsPinnedDevRuntime(it) && !flags.Contains("dev-runtime", StringComparer.OrdinalIgnoreCase))
                flags = flags.Concat(new[] { "dev-runtime" }).ToArray();
            return it with { Excluded = isExcl, Held = isHeld, HeldMajor = heldMajor, Blocklisted = isBlocklisted, Skipped = isSkipped, IsMicrosoft = isMs, Flags = flags };
        }).ToList();
    }

    private static HashSet<string> SnapshotRunningProcessNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                try { names.Add(p.ProcessName); } catch { }
                finally { p.Dispose(); }
            }
        }
        catch { }
        return names;
    }

    private static UpdateItem EnrichRunningFlag(UpdateItem item, Config cfg, HashSet<string> runningProcs)
    {
        bool running = false;
        var cleanName = new string(item.Name.Where(char.IsLetterOrDigit).ToArray());
        var idTail = item.Id.Split('.').LastOrDefault() ?? item.Id;
        var cleanTail = new string(idTail.Where(char.IsLetterOrDigit).ToArray());

        foreach (var proc in runningProcs)
        {
            var cleanProc = new string(proc.Where(char.IsLetterOrDigit).ToArray());
            if (cleanProc.Length >= 3 &&
                (cleanProc.Equals(cleanName, StringComparison.OrdinalIgnoreCase) ||
                 cleanProc.Equals(cleanTail, StringComparison.OrdinalIgnoreCase)))
            {
                running = true;
                break;
            }
        }

        if (!running)
        {
            foreach (var a in cfg.Apps)
            {
                var pn = Catalog.ProcessName(a);
                if (pn is null || !runningProcs.Contains(pn)) continue;
                if (a.Name.Contains(item.Name, StringComparison.OrdinalIgnoreCase) ||
                    item.Name.Contains(a.Name, StringComparison.OrdinalIgnoreCase))
                {
                    running = true;
                    break;
                }
            }
        }

        if (!running || item.Flags.Contains("app-running")) return item;
        return item with { Flags = item.Flags.Concat(new[] { "app-running" }).ToArray() };
    }

    private static int SourceOrderIndex(string source) => source switch
    {
        "winget" => 0,
        "choco" => 1,
        "npm" => 2,
        "pnpm" => 3,
        "rustup" => 4,
        "cargo" => 5,
        "uv" => 6,
        "pip" => 7,
        "scoop" => 8,
        "windows-update" => 9,
        _ => 99,
    };
}
