using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Services;

namespace EmilyLauncher;

public partial class App : Application
{
    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _wait;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        foreach (var k in new[]
        {
            "CLAUDECODE", "CLAUDE_CODE_CHILD_SESSION", "CLAUDE_CODE_SESSION_ID", "CLAUDE_CODE_SESSION_ATTENDED",
            "CLAUDE_CODE_ENTRYPOINT", "CLAUDE_CODE_EXECPATH", "CLAUDE_CODE_AGENT", "CLAUDE_CODE_MESSAGING_SOCKET",
            "CLAUDE_CODE_MESSAGING_TOKEN", "CLAUDE_CODE_ALT_SCREEN_FULL_REPAINT", "CLAUDE_JOB_DIR", "CLAUDE_PID",
            "CLAUDE_EFFORT", "AI_AGENT",
        })
            Environment.SetEnvironmentVariable(k, null);

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("unhandled", args.Exception);
            args.Handled = true;
        };

        if (e.Args.Contains("--elevated", StringComparer.OrdinalIgnoreCase))
        {
            int elevCode = Elevated.Run(e.Args);
            Environment.Exit(elevCode);
            return;
        }

        if (Cli.IsCli(e.Args))
        {
            int code = Task.Run(() => Cli.RunAsync(e.Args)).GetAwaiter().GetResult();
            Environment.Exit(code);
            return;
        }

        if (e.Args.Contains("--selftest", StringComparer.OrdinalIgnoreCase))
        {
            Task.Run(SelfTest.Run).GetAwaiter().GetResult();
            Shutdown();
            return;
        }

        int actIdx = Array.FindIndex(e.Args, a => string.Equals(a, "--activate-key", StringComparison.OrdinalIgnoreCase));
        if (actIdx >= 0)
        {
            var rawKey = actIdx + 1 < e.Args.Length ? e.Args[actIdx + 1] : "";
            if (EditionKey.TryActivate(rawKey, out var branding) && branding is not null)
            {
                Console.WriteLine($"Activated: {branding.BrandName}");
                Environment.Exit(0);
            }
            else
            {
                Console.Error.WriteLine("Invalid edition key.");
                Environment.Exit(1);
            }
            return;
        }

        if (e.Args.Contains("--deactivate-key", StringComparer.OrdinalIgnoreCase))
        {
            EditionKey.Deactivate();
            Console.WriteLine("Edition key deactivated.");
            Environment.Exit(0);
            return;
        }

        string? pendingImportPack = null;
        int ipIdx = Array.FindIndex(e.Args, a => string.Equals(a, "--import-pack", StringComparison.OrdinalIgnoreCase));
        if (ipIdx >= 0)
        {
            if (ipIdx + 1 >= e.Args.Length)
            {
                Console.Error.WriteLine("--import-pack requires a file path.");
                Environment.Exit(1);
                return;
            }
            pendingImportPack = Path.GetFullPath(e.Args[ipIdx + 1]);
            if (Cli.TrySendImportPack(pendingImportPack, out var pipeErr))
            {
                Environment.Exit(0);
                return;
            }
            if (!string.IsNullOrEmpty(pipeErr))
            {
                Console.Error.WriteLine(pipeErr);
                Environment.Exit(1);
                return;
            }
        }

        var scopeSuffix = "";
        var customData = Environment.GetEnvironmentVariable("ELAUNCHER_DATA")
            ?? Environment.GetEnvironmentVariable("EMILY_LAUNCHER_DATA");
        if (!string.IsNullOrWhiteSpace(customData))
            scopeSuffix = "." + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(customData).ToLowerInvariant())), 0, 4);

        _mutex = new Mutex(true, "Local\\Elauncher.single" + scopeSuffix, out bool first);
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\Elauncher.show" + scopeSuffix);
        if (!first)
        {
            Native.AllowSetForegroundWindow(-1);
            _showEvent.Set();
            Shutdown();
            return;
        }

        // WPF only draws the empty window behind the page, so a graphics device of its own is wasted memory.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        bool tray = e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase);
        bool dev = e.Args.Contains("--devtools", StringComparer.OrdinalIgnoreCase);

        var win = new MainWindow(dev, pendingImportPack);
        MainWindow = win;
        win.Prepare();

        SessionEnding += (_, args) =>
        {
            if (args.ReasonSessionEnding == ReasonSessionEnding.Shutdown &&
                RestartGuard.Instance.ShouldBlockOsShutdown(DateTimeOffset.UtcNow))
            {
                args.Cancel = true;
                RestartGuard.HandleOsShutdownAttempt("SessionEnding");
                return;
            }
            win.PrepareForExit();
        };

        _wait = ThreadPool.RegisterWaitForSingleObject(_showEvent,
            (_, _) => Dispatcher.BeginInvoke(new Action(win.Summon)), null, Timeout.Infinite, false);

        if (!tray) win.Summon();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _wait?.Unregister(null);
        _mutex?.Dispose();
        base.OnExit(e);
    }
}

internal static class Log
{
    private static readonly object Gate = new();
    private static string File_ => Path.Combine(Store.Dir, "launcher.log");

    public static void Info(string msg) => Write("INFO ", msg);
    public static void Error(string msg, Exception? ex = null) => Write("ERROR", ex is null ? msg : $"{msg}: {ex}");

    private static void Write(string level, string msg)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Store.Dir);
                var f = new FileInfo(File_);
                if (f.Exists && f.Length > 256 * 1024) f.Delete();
                System.IO.File.AppendAllText(File_, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level} {msg}{Environment.NewLine}");
            }
        }
        catch { }
    }
}

internal static class SelfTest
{
    private static void T(System.Collections.Generic.Dictionary<string, object?> report, string key, Func<object?> f)
    {
        try { report[key] = f(); }
        catch (Exception ex) { report[key] = "ERROR: " + ex.GetType().Name + ": " + ex.Message; }
    }

    public static void Run()
    {
        var report = new System.Collections.Generic.Dictionary<string, object?>();
        try
        {
            var cfg = Store.Load();
            report["setupDone"] = cfg.Settings.SetupDone;
            var scan = Desktop.Scan(cfg);
            report["desktop.total"] = scan.Count;
            report["desktop.byClass"] = scan.GroupBy(i => i.Class).ToDictionary(g => g.Key, g => g.Count());
            report["desktop.covered"] = scan.Count(i => i.Covered.Length > 0);
            report["desktop.public"] = scan.Count(i => i.Public);
            report["desktop.adminFlagged"] = scan.Where(i => i.Admin).Select(i => i.Name).ToList();
            report["desktop.steamGameIds"] = scan.Where(i => i.GameId.Length > 0).Select(i => i.Name + "=" + i.GameId).ToList();
            report["desktop.sample"] = scan.Take(6).Select(i => new { i.Name, i.Class, i.Cat, i.Kind, i.Target, i.Args }).ToList();
            report["tidyFolder"] = Desktop.FindTidyFolder();
            report["iconsVisible"] = Desktop.IconsVisible();

            var games = Games.Installed();
            report["games.total"] = games.Count;
            report["games.steam"] = games.Count(g => g.Source == "steam");
            report["games.epic"] = games.Count(g => g.Source == "epic");
            report["games.withCover"] = games.Count(g => g.Cover.Length > 0);

            {
                var root = Path.Combine(Path.GetTempPath(), "el-tidy-test-" + Guid.NewGuid().ToString("N")[..6]);
                var fakeDesk = Path.Combine(root, "desk");
                var tidy = Path.Combine(root, "tidy");
                Directory.CreateDirectory(fakeDesk);
                var a = Path.Combine(fakeDesk, "Test One.url");
                var b = Path.Combine(fakeDesk, "Test Two.lnk");
                File.WriteAllText(a, "[InternetShortcut]\nURL=steam://rungameid/1\n");
                File.WriteAllText(b, "x");
                var batch = "selftest-" + Guid.NewGuid().ToString("N")[..6];
                var moved = Desktop.Tidy(new[] { a, b, Path.Combine(fakeDesk, "ghost.lnk") }, tidy, batch);
                var afterMove = new { movedOk = moved.Count(m => m.Error.Length == 0), inTidy = Directory.GetFiles(tidy).Length, leftOnDesk = Directory.GetFiles(fakeDesk).Length };
                var undone = Desktop.Undo(batch);
                var afterUndo = new { restored = undone.Count(u => u.Error.Length == 0), onDesk = Directory.GetFiles(fakeDesk).Length, inTidy = Directory.GetFiles(tidy).Length };
                report["tidy.move"] = afterMove;
                report["tidy.undo"] = afterUndo;
                try { Directory.Delete(root, true); } catch { }
            }

            report["stopPort.nothing"] = Catalog.StopPort(1).Message;
            T(report, "gpu", () =>
            {
                var g = Gpu.Read();
                return new { g.Available, g.Name, g.Util, g.MemUsedMb, g.MemTotalMb, g.TempC, g.Hogs, g.Busy };
            });
            T(report, "sysActions", () =>
            {
                var all = SysActions.All();
                return new { count = all.Count, hasRestoreTaskbar = all.Any(a => a.Id == "restore-taskbar"), groups = all.GroupBy(a => a.Group).ToDictionary(g => g.Key, g => g.Count()) };
            });
            T(report, "modules", () =>
            {
                var host = new ModuleHost();
                host.StartAllAsync(new ModuleContext(() => cfg, () => { }, (_, _) => { }, (_, _) => { })).GetAwaiter().GetResult();
                var svc = host.Get<ServicesModule>("services")!;
                return new { brandName = svc.EffectiveBrandName, activePacks = svc.ActivePacks.Count, modules = host.ToWire() };
            });
            T(report, "migration.v1to2", () =>
            {
                var prevData = Environment.GetEnvironmentVariable("EMILY_LAUNCHER_DATA");
                var migDir = Path.Combine(Path.GetTempPath(), "el-selftest-mig-" + Guid.NewGuid().ToString("N")[..6]);
                Directory.CreateDirectory(migDir);
                try
                {
                    var v1Json = """
                    {
                      "version": 1,
                      "settings": { "askBackend": "local", "tidyFolder": "C:\\Temp\\Shortcuts", "backdrop": "acrylic" },
                      "apps": [
                        { "id": "alpha", "name": "Alpha", "cat": "Dev", "kind": "app", "path": "notepad.exe" },
                        { "id": "beta", "name": "Beta", "cat": "Apps", "kind": "app", "path": "calc.exe" }
                      ]
                    }
                    """;
                    File.WriteAllText(Path.Combine(migDir, "config.json"), v1Json);
                    Environment.SetEnvironmentVariable("EMILY_LAUNCHER_DATA", migDir);
                    var migrated = Store.Load();
                    return new
                    {
                        version = migrated.Version,
                        setupDone = migrated.Settings.SetupDone,
                        askDefault = migrated.Settings.Ai.DefaultAsk,
                        appCount = migrated.Apps.Count,
                        v1BackupCreated = File.Exists(Path.Combine(migDir, "config.v1-backup.json")),
                    };
                }
                finally
                {
                    Environment.SetEnvironmentVariable("EMILY_LAUNCHER_DATA", prevData);
                    try { Directory.Delete(migDir, true); } catch { }
                }
            });
            T(report, "pack.loadAndVerify", () =>
            {
                var root = Path.Combine(Path.GetTempPath(), "el-selftest-pack-" + Guid.NewGuid().ToString("N")[..6]);
                Directory.CreateDirectory(root);
                try
                {
                    var marker = Path.Combine(root, "alive.txt");
                    File.WriteAllText(marker, "ok");
                    var packPath = Path.Combine(root, "sample.pack.json");
                    var packJson = JsonSerializer.Serialize(new
                    {
                        schema = PackLoader.SupportedSchema,
                        id = "sample",
                        name = "Sample Services",
                        brandName = "Sample VIP",
                        version = "1.0.0",
                        vars = new { root },
                        services = new[]
                        {
                            new { id = "svc1", name = "Sample Worker", group = "Sample", probe = new { fileExists = "${root}\\alive.txt" } }
                        }
                    });
                    File.WriteAllText(packPath, packJson);
                    var testCfg = new Config();
                    var host = new ModuleHost();
                    host.StartAllAsync(new ModuleContext(() => testCfg, () => { }, (_, _) => { }, (_, _) => { })).GetAwaiter().GetResult();
                    var svc = host.Get<ServicesModule>("services")!;
                    var (ok, _, _) = svc.ApprovePack(packPath, PackLoader.ComputeSha256(packPath), null, mergeSeed: false);
                    svc.CheckAsync().GetAwaiter().GetResult();
                    var brandAfterApprove = svc.EffectiveBrandName;
                    var countAfterApprove = svc.ActivePacks.Count;

                    File.WriteAllText(packPath, packJson + " ");
                    svc.ReloadPacks();
                    var mismatchCount = svc.ActivePacks.Count;
                    var statusState = svc.PackStatuses.FirstOrDefault()?.State;
                    return new { ok, brandAfterApprove, countAfterApprove, mismatchCount, statusState };
                }
                finally
                {
                    try { Directory.Delete(root, true); } catch { }
                }
            });
            T(report, "capture", () =>
            {
                var dir = Path.Combine(Path.GetTempPath(), "el-capture-test-" + Guid.NewGuid().ToString("N")[..6]);
                var f = Capture.Save(dir, "", "Draft release notes for Elauncher v2\nsecond line", "selftest", new[] { "capture" });
                var text = File.ReadAllText(f);
                try { Directory.Delete(dir, true); } catch { }
                return new { file = Path.GetFileName(f), frontmatter = text.StartsWith("---\ntype: note"), hasBody = text.Contains("Draft release notes") };
            });
            T(report, "cli.standalone", () => Cli.Handle(cfg, "{\"cmd\":\"modules\"}", null, null));

            {
                var feed = Updater.ResolveFeed(cfg.Settings.UpdateFeed);
                var (info, err) = Updater.Fetch(feed).GetAwaiter().GetResult();
                report["update.feed"] = feed;
                report["update.current"] = Updater.Current.ToString(3);
                report["update.latest"] = info?.Version;
                report["update.error"] = err;
                report["update.cmp"] = new[] { "2.0.0-s1", "1.2.0", "v1.10.0", "garbage" }
                    .Select(v => v + " => " + (Updater.TryParseVersion(v, out var pv) ? pv.ToString() : "invalid")).ToList();
            }
        }
        catch (Exception ex) { report["error"] = ex.ToString(); }

        var path = Path.Combine(Path.GetTempPath(), "elauncher-selftest.json");
        File.WriteAllText(path, JsonSerializer.Serialize(report, Store.Json));
    }
}
