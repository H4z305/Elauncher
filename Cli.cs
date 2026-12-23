using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Ai;
using EmilyLauncher.Modules.Scanner;
using EmilyLauncher.Modules.Services;
using EmilyLauncher.Modules.Updater;
using EmilyLauncher.Modules.WuShield;

namespace EmilyLauncher;

/// <summary>
/// Command line + user-only local named pipe.
/// </summary>
internal static class Cli
{
    public static string PipeName
    {
        get
        {
            var baseName = "Elauncher.cli." + Environment.UserName;
            var custom = Environment.GetEnvironmentVariable("ELAUNCHER_DATA")
                ?? Environment.GetEnvironmentVariable("EMILY_LAUNCHER_DATA");
            if (string.IsNullOrWhiteSpace(custom)) return baseName;
            var h = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(custom).ToLowerInvariant())), 0, 4);
            return $"{baseName}.{h}";
        }
    }

    [DllImport("kernel32.dll")] private static extern bool AttachConsole(int pid);
    [DllImport("kernel32.dll")] private static extern IntPtr GetStdHandle(int which);
    [DllImport("kernel32.dll")] private static extern uint GetFileType(IntPtr h);

    public static bool IsCli(string[] a) =>
        a.Any(x => x is "--list" or "--find" or "--launch" or "--stop" or "--status" or "--pin" or "--unpin" or "--modules" or "--services" or "--scan" or "--updates" or "--wu-status" or "--ai" or "--help" or "-h");

    private static readonly JsonSerializerOptions J = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    public static async Task<int> RunAsync(string[] args)
    {
        var hOut = GetStdHandle(-11);
        uint ftype = (hOut == IntPtr.Zero || hOut == new IntPtr(-1)) ? 0u : GetFileType(hOut);
        if (ftype != 1 && ftype != 3) AttachConsole(-1);
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }
        var json = args.Contains("--json");
        string Opt(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : ""; }

        if (args.Contains("--scan"))
            return await RunScanAsync(args, json).ConfigureAwait(false);

        if (args.Contains("--updates"))
            return await RunUpdatesAsync(json).ConfigureAwait(false);

        if (args.Contains("--wu-status"))
            return await RunWuStatusAsync(json).ConfigureAwait(false);

        if (args.Contains("--ai"))
            return await RunAiAsync(json).ConfigureAwait(false);

        object req;
        if (args.Contains("--list")) req = new { cmd = "list" };
        else if (args.Contains("--find")) req = new { cmd = "list", q = Opt("--find") };
        else if (args.Contains("--launch")) req = new { cmd = "launch", q = Opt("--launch"), admin = args.Contains("--admin"), force = args.Contains("--force") };
        else if (args.Contains("--stop")) req = new { cmd = "stop", q = Opt("--stop") };
        else if (args.Contains("--status")) req = new { cmd = "status" };
        else if (args.Contains("--pin")) req = new { cmd = "pin", id = Opt("--pin"), pinned = true };
        else if (args.Contains("--unpin")) req = new { cmd = "pin", id = Opt("--unpin"), pinned = false };
        else if (args.Contains("--modules")) req = new { cmd = "modules" };
        else if (args.Contains("--services")) req = new { cmd = "services", pack = Opt("--pack") };
        else
        {
            Console.WriteLine("elauncher --list | --find <text> | --launch <name> [--admin] [--force] | --stop <name> | --status | --scan [--no-winget] [--json] | --updates [--json] | --wu-status [--json] | --ai [--json] | --modules | --services [--pack <file>] | --import-pack <file> [--json] | --activate-key <key>");
            return 0;
        }

        var reply = Ask(JsonSerializer.Serialize(req, J));
        if (reply is null)
        {
            if (args.Contains("--require-owner"))
            {
                Console.WriteLine(json ? "{\"ok\":false,\"message\":\"Open Elauncher and retry.\"}" : "Open Elauncher and retry.");
                return 1;
            }
            reply = Standalone(JsonSerializer.Serialize(req, J));
        }

        using var doc = JsonDocument.Parse(reply);
        var root = doc.RootElement;
        bool ok = root.TryGetProperty("ok", out var okEl) && okEl.GetBoolean();
        if (json) { Console.WriteLine(reply); return ok ? 0 : 1; }

        if (root.TryGetProperty("message", out var m)) Console.WriteLine(m.GetString());
        if (root.TryGetProperty("items", out var items))
            foreach (var it in items.EnumerateArray())
                Console.WriteLine($"{(it.GetProperty("running").GetBoolean() ? "●" : " ")} {it.GetProperty("name").GetString(),-28} [{it.GetProperty("cat").GetString()}] {it.GetProperty("note").GetString()}");
        if (root.TryGetProperty("modules", out var mods))
            foreach (var mod in mods.EnumerateArray())
                Console.WriteLine($"{(mod.GetProperty("enabled").GetBoolean() ? "●" : "○")} {mod.GetProperty("id").GetString(),-14} {mod.GetProperty("state").GetString(),-10} {mod.GetProperty("name").GetString()}");
        return ok ? 0 : 1;
    }

    private static async Task<int> RunScanAsync(string[] args, bool json)
    {
        bool includeWinget = !args.Contains("--no-winget");
        var cfg = Store.Load();
        var (activePacks, _) = PackLoader.LoadAll(cfg.Settings.Packs);
        var packRules = activePacks
            .SelectMany(p => (p.Def.Catalog?.CategoryRules ?? []).Select(r => (r, p.EffectiveVars)))
            .ToList();

        var scanner = new ProgramScanner(getPackRules: () => packRules);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var result = await scanner.ScanAsync(new ProgramScanOptions(IncludeWinget: includeWinget), cfg, cts.Token)
            .ConfigureAwait(false);

        if (json)
        {
            var payload = new
            {
                ok = true,
                total = result.Items.Count,
                includeWinget,
                totalMs = result.TotalMs,
                timingsMs = result.TimingsMs,
                items = result.Items,
            };
            Console.WriteLine(JsonSerializer.Serialize(payload, J));
            return 0;
        }

        Console.WriteLine($"Scanned {result.Items.Count} programs in {result.TotalMs} ms (winget: {includeWinget}).");
        foreach (var item in result.Items)
        {
            var mark = item.InCatalog ? "●" : " ";
            var src = string.Join(",", item.Sources);
            var wg = string.IsNullOrEmpty(item.WingetId) ? "" : $" [{item.WingetId}]";
            Console.WriteLine($"{mark} {item.Name,-34} [{item.SuggestedCat,-12}] ({src}){wg}");
        }
        return 0;
    }

    private static async Task<int> RunUpdatesAsync(bool json)
    {
        var cfg = Store.Load();
        var updater = new SetupUpdater();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(95));
        var (items, sourcesMeta, errors) = await Task.Run(() => updater.ListAllAsync(cfg, cts.Token), cts.Token)
            .ConfigureAwait(false);

        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                ok = true,
                total = items.Count,
                items,
                sources = sourcesMeta,
                errors,
            }, J));
            return 0;
        }

        Console.WriteLine($"Found {items.Count} pending update(s).");
        foreach (var it in items)
        {
            var excl = it.Excluded ? " [excluded]" : it.Held ? $" [held {it.HeldMajor}]" : "";
            Console.WriteLine($"  [{it.Source}] {it.Name} ({it.Id})  {it.Current} -> {it.Available}{excl}");
        }
        return 0;
    }

    private static async Task<int> RunWuStatusAsync(bool json)
    {
        var status = await Task.Run(WuShieldModule.Inspect).ConfigureAwait(false);
        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                ok = true,
                status,
            }, J));
            return 0;
        }

        Console.WriteLine($"Edition: {status.EditionId} ({status.ProductName} {status.DisplayVersion})");
        Console.WriteLine($"Classification: {status.Classification}");
        if (!string.IsNullOrWhiteSpace(status.EditionNote))
            Console.WriteLine($"Note: {status.EditionNote}");
        Console.WriteLine($"Reboot pending: {status.Reboot.AnyPending} (WU={status.Reboot.RebootRequired}, CBS={status.Reboot.CbsRebootPending}, FileRename={status.Reboot.PendingFileRename})");
        Console.WriteLine($"Evidence: {status.EvidenceLine}");
        return 0;
    }

    private static async Task<int> RunAiAsync(bool json)
    {
        var cfg = Store.Load();
        var (activePacks, _) = PackLoader.LoadAll(cfg.Settings.Packs);
        var packAsk = activePacks.SelectMany(p => p.Def.Ask.Select(a => (p, a))).ToList();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var snap = await Task.Run(() => AiHub.DetectAsync(cfg, packAsk, cts.Token), cts.Token).ConfigureAwait(false);

        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                ok = true,
                providers = snap.Providers,
                ollama = new { available = snap.OllamaAvailable, models = snap.OllamaModels },
                lmStudio = new { available = snap.LmStudioAvailable, models = snap.LmStudioModels },
                customEndpoints = snap.CustomEndpoints,
                mcpServers = snap.McpServers,
                skills = snap.Skills,
            }, J));
            return 0;
        }

        Console.WriteLine("AI providers:");
        foreach (var p in snap.Providers)
            Console.WriteLine($"  {(p.Status == "ok" ? "●" : "○")} {p.Id,-14} {p.Kind,-7} {p.Status,-12} {p.Target}");
        Console.WriteLine($"MCP servers: {snap.McpServers.Count} · Skills: {snap.Skills.Count}");
        return 0;
    }

    public static bool TrySendImportPack(string packPath, out string? error)
    {
        error = null;
        try
        {
            PackLoader.Inspect(packPath);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }

        var reply = Ask(JsonSerializer.Serialize(new { cmd = "importPack", path = Path.GetFullPath(packPath) }, J));
        if (reply is null) return false;
        using var doc = JsonDocument.Parse(reply);
        if (doc.RootElement.TryGetProperty("ok", out var okEl) && okEl.GetBoolean()) return true;
        error = doc.RootElement.TryGetProperty("message", out var msg) ? msg.GetString() : "Import request failed.";
        return false;
    }

    private static string? Ask(string request)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.None);
            c.Connect(600);
            var w = new StreamWriter(c, new UTF8Encoding(false)) { AutoFlush = true };
            w.WriteLine(request);
            using var r = new StreamReader(c, Encoding.UTF8);
            return r.ReadLine();
        }
        catch { return null; }
    }

    // ---------------------------------------------------------------- shared request handler

    public static string Handle(
        Config cfg,
        string request,
        Func<AppEntry, bool, bool, (bool Ok, string Message)>? launch,
        Func<int, (bool, string)>? stopPort,
        System.Collections.Generic.ISet<string>? running = null,
        Action? saveOwner = null,
        ModuleHost? modules = null,
        Action<string>? onImportPack = null)
    {
        try
        {
            using var doc = JsonDocument.Parse(request);
            var r = doc.RootElement;
            string S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            bool B(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
            switch (S("cmd"))
            {
                case "pin":
                {
                    if (saveOwner is null) return JsonSerializer.Serialize(new { ok = false, message = "Pin changes require the running catalog owner." }, J);
                    var entry = cfg.Apps.FirstOrDefault(a => a.Id == S("id") && !a.Archived);
                    if (entry is null) return JsonSerializer.Serialize(new { ok = false, message = "Add this app in the launcher first." }, J);
                    entry.Pinned = B("pinned");
                    saveOwner();
                    return JsonSerializer.Serialize(new { ok = true, id = entry.Id, pinned = entry.Pinned }, J);
                }
                case "list":
                {
                    var q = S("q");
                    var rows = cfg.Apps.Where(a => !a.Archived && (q.Length == 0 ||
                            a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || a.Cat.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                            a.Note.Contains(q, StringComparison.OrdinalIgnoreCase)))
                        .Select(a => new { id = a.Id, name = a.Name, cat = a.Cat, note = a.Note, kind = a.Kind, port = a.Port, running = running != null && running.Contains(a.Id) });
                    return JsonSerializer.Serialize(new { ok = true, items = rows }, J);
                }
                case "launch":
                {
                    var e = Launcher.FindByQuery(cfg, S("q"));
                    if (e is null) return JsonSerializer.Serialize(new { ok = false, message = $"No entry matches “{S("q")}”." }, J);
                    var (ok, msg) = launch is null
                        ? Standalone_Launch(cfg, e, B("admin"))
                        : launch(e, B("admin"), B("force"));
                    return JsonSerializer.Serialize(new { ok, message = msg, id = e.Id, name = e.Name }, J);
                }
                case "stop":
                {
                    var e = Launcher.FindByQuery(cfg, S("q"));
                    if (e is null) return JsonSerializer.Serialize(new { ok = false, message = $"No entry matches “{S("q")}”." }, J);
                    if (e.Port <= 0) return JsonSerializer.Serialize(new { ok = false, message = $"{e.Name} has no service port, so I can't tell what to stop." }, J);
                    var (ok, msg) = stopPort is null ? Catalog.StopPort(e.Port) : stopPort(e.Port);
                    return JsonSerializer.Serialize(new { ok, message = msg }, J);
                }
                case "status":
                {
                    var gpu = Gpu.Read();
                    return JsonSerializer.Serialize(new
                    {
                        ok = true,
                        message = gpu.Available
                            ? $"GPU {gpu.Name}: {gpu.Util}% · {gpu.MemUsedMb}/{gpu.MemTotalMb} MB" + (gpu.Hogs.Count > 0 ? " · busy: " + string.Join(", ", gpu.Hogs) : "")
                            : "No NVIDIA GPU found.",
                        gpu,
                    }, J);
                }
                case "modules":
                {
                    var host = modules;
                    if (host is null)
                    {
                        host = new ModuleHost();
                        host.StartAllAsync(new ModuleContext(() => cfg, () => { }, (_, _) => { }, (_, _) => { })).GetAwaiter().GetResult();
                    }
                    var svc = host.Get<ServicesModule>("services");
                    return JsonSerializer.Serialize(new
                    {
                        ok = true,
                        brandName = svc?.EffectiveBrandName ?? Paths.DefaultBrandName,
                        packs = svc?.PackStatuses ?? (object)Array.Empty<object>(),
                        modules = host.ToWire(),
                    }, J);
                }
                case "services":
                {
                    var host = modules;
                    var packPath = S("pack");
                    if (host is null || !string.IsNullOrWhiteSpace(packPath))
                    {
                        var probeCfg = string.IsNullOrWhiteSpace(packPath) ? cfg : new Config();
                        host = new ModuleHost();
                        host.StartAllAsync(new ModuleContext(() => probeCfg, () => { }, (_, _) => { }, (_, _) => { })).GetAwaiter().GetResult();
                    }
                    var svc = host.Get<ServicesModule>("services")!;
                    if (!string.IsNullOrWhiteSpace(packPath))
                        svc.ApprovePack(packPath, PackLoader.ComputeSha256(packPath), null, mergeSeed: false);
                    using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(15));
                    var status = svc.CheckAsync(cts.Token).GetAwaiter().GetResult();
                    return JsonSerializer.Serialize(new { ok = true, status }, J);
                }
                case "importPack":
                {
                    var path = S("path");
                    if (onImportPack is null)
                        return JsonSerializer.Serialize(new { ok = false, message = "Pack import requires the running UI." }, J);
                    PackLoader.Inspect(path);
                    onImportPack(path);
                    return JsonSerializer.Serialize(new { ok = true, message = "Opened pack consent dialog." }, J);
                }
            }
            return JsonSerializer.Serialize(new { ok = false, message = "Unknown command." }, J);
        }
        catch (Exception ex) { return JsonSerializer.Serialize(new { ok = false, message = ex.Message }, J); }
    }

    private static (bool, string) Standalone_Launch(Config cfg, AppEntry e, bool admin)
    {
        try
        {
            if (e.Kind == "group") Launcher.RunGroup(cfg, e, admin); else Launcher.Start(e, admin);
            return (true, $"Started {e.Name}.");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private static string Standalone(string request) => Handle(Store.Load(), request, null, null);

    // ---------------------------------------------------------------- server

    public static void Serve(Func<string, Task<string>> handler)
    {
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    var sec = new PipeSecurity();
                    sec.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
                    using var server = NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous, 4096, 4096, sec);
                    await server.WaitForConnectionAsync();
                    using var sr = new StreamReader(server, Encoding.UTF8, false, 4096, true);
                    var line = await sr.ReadLineAsync();
                    var reply = line is null ? "{\"ok\":false}" : await handler(line);
                    var w = new StreamWriter(server, new UTF8Encoding(false)) { AutoFlush = true };
                    await w.WriteLineAsync(reply);
                    try { server.WaitForPipeDrain(); } catch { }
                }
                catch (Exception ex) { Log.Error("cli pipe", ex); await Task.Delay(500); }
            }
        });
    }
}
