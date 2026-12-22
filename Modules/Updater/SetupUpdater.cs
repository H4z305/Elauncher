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
    private ModuleContext? _ctx;
    private List<UpdateItem> _lastItems = new();
    private bool _running;

    public bool IsRunning => _running;
    public int LastPendingCount => _lastItems.Count(i => !i.Excluded && !i.Held);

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
        int pending = _lastItems.Count(i => !i.Excluded && !i.Held);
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

                bool runElevated = B("runElevated");
                bool createRestorePoint = B("createRestorePoint");
                return await ApplySelectedAsync(selectedKeys, runElevated, createRestorePoint, ct).ConfigureAwait(false);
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
                return new { @event = "releaseNotes", ok = !string.IsNullOrWhiteSpace(url), source, id, url };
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
        CancellationToken ct)
    {
        _running = true;
        try
        {
            var cfg = _ctx!.Config();
            if (_lastItems.Count == 0)
            {
                var (scanned, _, _) = await ListAllAsync(cfg, ct).ConfigureAwait(false);
                _lastItems = scanned.ToList();
            }

            var toApply = _lastItems
                .Where(i => !i.Excluded && !i.Held)
                .Where(i => selectedKeys.Count == 0 || selectedKeys.Contains(ItemKey(i)))
                .ToList();

            if (toApply.Count == 0)
                return new { @event = "applyDone", ok = false, message = "No eligible updates selected." };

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
                    ct).ConfigureAwait(false);
                if (!rp.Ok)
                    PostLog("restore-point", "", $"Restore point warning: {rp.Message}");
            }

            // 3. Run sources strictly sequentially.
            var results = new List<object>();
            var succeededKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int okCount = 0, failCount = 0;

            foreach (var src in _sources)
            {
                var srcItems = toApply.Where(i => i.Source.Equals(src.Id, StringComparison.OrdinalIgnoreCase)).ToList();
                if (srcItems.Count == 0) continue;

                PostLog(src.Id, "", $"=== Updating {srcItems.Count} item(s) via {src.DisplayName} ===");
                await foreach (var ev in src.ApplyAsync(srcItems, runElevated, _ctx.Elevation, ct).ConfigureAwait(false))
                {
                    if (ev.Type == "log" || ev.Type == "error")
                    {
                        PostLog(ev.Source, ev.Id, ev.Line);
                    }
                    else if (ev.Type == "itemDone")
                    {
                        bool ok = ev.Ok == true;
                        if (ok)
                        {
                            okCount++;
                            succeededKeys.Add($"{ev.Source}:{ev.Id}");
                        }
                        else
                        {
                            failCount++;
                        }

                        var item = srcItems.FirstOrDefault(x => x.Id.Equals(ev.Id, StringComparison.OrdinalIgnoreCase));
                        WriteHistoryLine(new
                        {
                            ts = DateTimeOffset.UtcNow.ToString("O"),
                            source = ev.Source,
                            id = ev.Id,
                            name = item?.Name ?? ev.Id,
                            from = item?.Current ?? "",
                            to = item?.Available ?? "",
                            ok,
                            message = ev.Line,
                        });

                        var resObj = new { source = ev.Source, id = ev.Id, ok, message = ev.Line };
                        results.Add(resObj);
                        _ctx.Post("mod:updater", new { @event = "itemDone", source = ev.Source, id = ev.Id, ok, line = ev.Line });
                    }
                }
            }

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
                ok = failCount == 0,
                okCount,
                failCount,
                results,
                remainingItems = _lastItems,
                tidyBatch,
                tidiedCount,
            };
        }
        finally
        {
            _running = false;
        }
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

    private static IReadOnlyList<UpdateItem> ApplySettingsFlags(IReadOnlyList<UpdateItem> items, Config cfg)
    {
        var upd = cfg.Settings.Updater ?? new UpdaterSettings();
        var excluded = new HashSet<string>(upd.ExcludedIds ?? [], StringComparer.OrdinalIgnoreCase);
        var holds = upd.Holds ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        return items.Select(it =>
        {
            var key = ItemKey(it);
            bool isExcl = excluded.Contains(key) || excluded.Contains(it.Id);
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
            return it with { Excluded = isExcl, Held = isHeld, HeldMajor = heldMajor };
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
