using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Kinlink;

public sealed record KinlinkStatusSnapshot(
    bool Available,
    bool Active,
    string Availability,
    int Connections,
    int HeldCount,
    int Port,
    bool Relay,
    bool SupportsV2,
    IReadOnlyList<object> FriendsOnline,
    IReadOnlyList<object> PendingApprovals,
    string KlPath,
    string Error);

internal sealed class KinlinkModule : ILauncherModule
{
    public string Id => "kinlink";
    public string Name => "Kinlink";
    public bool Optional => true;
    public bool DefaultEnabled => IsInstalled(null);

    public delegate Task<(int ExitCode, string Stdout, string Stderr)> CommandRunner(
        string exe, string[] args, int timeoutMs, CancellationToken ct);

    private readonly Func<string>? _homeOverride;
    private readonly Func<Config?, string?>? _klOverride;
    private readonly CommandRunner _run;

    private ModuleContext? _ctx;
    private bool? _v2Supported;
    private KinlinkStatusSnapshot? _last;

    public KinlinkModule(
        Func<string>? homeOverride = null,
        Func<Config?, string?>? klOverride = null,
        CommandRunner? commandRunner = null)
    {
        _homeOverride = homeOverride;
        _klOverride = klOverride;
        _run = commandRunner ?? DefaultRunAsync;
    }

    public bool IsInstalled(Config? cfg)
    {
        var home = ResolveHome(cfg);
        var pipePath = Path.Combine(home, "pipe");
        bool hasPipe = File.Exists(pipePath) || Directory.Exists(pipePath);
        if (!hasPipe) return false;
        return ResolveKlExe(cfg) is not null;
    }

    public string ResolveHome(Config? cfg)
    {
        if (_homeOverride is not null) return _homeOverride();
        if (cfg?.Settings.Modules is { } mods &&
            mods.TryGetValue(Id, out var ms) &&
            ms.Values.TryGetValue("home", out var customHome) &&
            !string.IsNullOrWhiteSpace(customHome))
        {
            return Environment.ExpandEnvironmentVariables(customHome.Trim());
        }
        return Paths.KinlinkHome;
    }

    public string? ResolveKlExe(Config? cfg)
    {
        if (_klOverride is not null) return _klOverride(cfg);

        if (cfg?.Settings.Modules is { } mods &&
            mods.TryGetValue(Id, out var ms) &&
            ms.Values.TryGetValue("cliPath", out var overridePath) &&
            !string.IsNullOrWhiteSpace(overridePath))
        {
            var expanded = Environment.ExpandEnvironmentVariables(overridePath.Trim());
            if (File.Exists(expanded)) return expanded;
        }

        var localPrograms = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "Kinlink", "kl.exe");
        if (File.Exists(localPrograms)) return localPrograms;

        return Catalog.OnPath("kl");
    }

    public string? ResolveGuiExe()
    {
        var localPrograms = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "Kinlink", "kinlink.exe");
        if (File.Exists(localPrograms)) return localPrograms;
        return Catalog.OnPath("kinlink");
    }

    public Task StartAsync(ModuleContext ctx, CancellationToken ct)
    {
        _ctx = ctx;
        _v2Supported = null;
        _last = null;
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        _last = null;
        return Task.CompletedTask;
    }

    public async Task<object?> HandleAsync(string verb, JsonElement args, CancellationToken ct)
    {
        string S(string k) => args.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        var cfg = _ctx?.Config();

        switch (verb)
        {
            case "status":
            case "poll":
            {
                var snap = await PollAsync(cfg, ct).ConfigureAwait(false);
                return new { @event = "status", snapshot = snap };
            }

            case "open":
            {
                var screen = S("screen");
                var (ok, err) = OpenKinlink(screen);
                return new { @event = "opened", ok, error = err };
            }

            case "circleSearch":
            {
                var q = S("q").Trim();
                var kl = ResolveKlExe(cfg);
                if (kl is null || !IsInstalled(cfg))
                    return new { @event = "circleSearch", ok = false, items = Array.Empty<object>() };
                if (_v2Supported == false)
                    return new { @event = "circleSearch", ok = false, v2Required = true, items = Array.Empty<object>() };

                var home = ResolveHome(cfg);
                var (code, stdout, stderr) = await _run(kl, ["--home", home, "circle-search", q], 3000, ct).ConfigureAwait(false);
                if (IsInvalidCommand(code, stdout, stderr))
                {
                    _v2Supported = false;
                    return new { @event = "circleSearch", ok = false, v2Required = true, items = Array.Empty<object>() };
                }

                var items = ParseArrayJson(stdout);
                return new { @event = "circleSearch", ok = code == 0, items };
            }
        }

        return new { error = $"Unknown kinlink verb '{verb}'." };
    }

    public async Task<KinlinkStatusSnapshot> PollAsync(Config? cfg, CancellationToken ct = default)
    {
        if (!IsInstalled(cfg))
        {
            _last = new KinlinkStatusSnapshot(
                Available: false,
                Active: false,
                Availability: "off",
                Connections: 0,
                HeldCount: 0,
                Port: 0,
                Relay: false,
                SupportsV2: false,
                FriendsOnline: Array.Empty<object>(),
                PendingApprovals: Array.Empty<object>(),
                KlPath: "",
                Error: "");
            return _last;
        }

        var kl = ResolveKlExe(cfg)!;
        var home = ResolveHome(cfg);

        var statusTask = _run(kl, ["--home", home, "status"], 3000, ct);
        var previewTask = _run(kl, ["--home", home, "preview"], 3000, ct);
        await Task.WhenAll(statusTask, previewTask).ConfigureAwait(false);

        var (stCode, stOut, stErr) = await statusTask.ConfigureAwait(false);
        var (pvCode, pvOut, _) = await previewTask.ConfigureAwait(false);

        string availability = "unknown";
        int connections = 0;
        int port = 0;
        bool relay = false;
        bool active = stCode == 0;
        string error = stCode == 0 ? "" : (string.IsNullOrWhiteSpace(stErr) ? "Kinlink not reachable" : stErr.Trim());

        if (stCode == 0 && !string.IsNullOrWhiteSpace(stOut))
        {
            try
            {
                using var doc = JsonDocument.Parse(stOut);
                var r = doc.RootElement;
                if (r.TryGetProperty("availability", out var av) && av.ValueKind == JsonValueKind.String)
                    availability = av.GetString() ?? "unknown";
                if (r.TryGetProperty("connections", out var cn) && cn.TryGetInt32(out var cnVal))
                    connections = cnVal;
                if (r.TryGetProperty("port", out var pt) && pt.TryGetInt32(out var ptVal))
                    port = ptVal;
                if (r.TryGetProperty("relay", out var rl))
                    relay = rl.ValueKind == JsonValueKind.True ||
                            (rl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(rl.GetString()));
            }
            catch { }
        }

        int heldCount = 0;
        if (pvCode == 0 && !string.IsNullOrWhiteSpace(pvOut))
        {
            try
            {
                using var doc = JsonDocument.Parse(pvOut);
                var r = doc.RootElement;
                if (r.ValueKind == JsonValueKind.Number && r.TryGetInt32(out var num))
                    heldCount = num;
                else if (r.TryGetProperty("count", out var c) && c.TryGetInt32(out var cVal))
                    heldCount = cVal;
                else if (r.TryGetProperty("held", out var h) && h.TryGetInt32(out var hVal))
                    heldCount = hVal;
            }
            catch { }
        }

        var friendsOnline = new List<object>();
        var pendingApprovals = new List<object>();

        // Feature-detect K2 (`kl --home <home> tile`), falling back cleanly to v1 on invalid command.
        if (_v2Supported != false)
        {
            var (tCode, tOut, tErr) = await _run(kl, ["--home", home, "tile"], 3000, ct).ConfigureAwait(false);
            if (IsInvalidCommand(tCode, tOut, tErr))
            {
                _v2Supported = false;
            }
            else if (tCode == 0 && !string.IsNullOrWhiteSpace(tOut))
            {
                _v2Supported = true;
                try
                {
                    using var doc = JsonDocument.Parse(tOut);
                    var r = doc.RootElement;
                    if (r.TryGetProperty("friendsOnline", out var fo) && fo.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in fo.EnumerateArray())
                            friendsOnline.Add(JsonSerializer.Deserialize<object>(item.GetRawText())!);
                    }
                    if (r.TryGetProperty("pending", out var pend) && pend.ValueKind == JsonValueKind.Object)
                    {
                        if (pend.TryGetProperty("count", out var pc) && pc.TryGetInt32(out var pcVal))
                            heldCount = pcVal;
                        if (pend.TryGetProperty("items", out var pi) && pi.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in pi.EnumerateArray())
                                pendingApprovals.Add(JsonSerializer.Deserialize<object>(item.GetRawText())!);
                        }
                    }
                }
                catch { }
            }
        }

        _last = new KinlinkStatusSnapshot(
            Available: true,
            Active: active,
            Availability: availability,
            Connections: connections,
            HeldCount: heldCount,
            Port: port,
            Relay: relay,
            SupportsV2: _v2Supported == true,
            FriendsOnline: friendsOnline,
            PendingApprovals: pendingApprovals,
            KlPath: kl,
            Error: error);
        return _last;
    }

    private (bool Ok, string Error) OpenKinlink(string screen)
    {
        var gui = ResolveGuiExe();
        if (gui is null)
            return (false, "Kinlink app executable was not found.");

        try
        {
            var psi = new ProcessStartInfo(gui) { UseShellExecute = false };
            if (!string.IsNullOrWhiteSpace(screen) && _v2Supported == true)
            {
                psi.ArgumentList.Add("--open");
                psi.ArgumentList.Add(screen);
            }
            Process.Start(psi)?.Dispose();
            return (true, "");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static bool IsInvalidCommand(int exitCode, string stdout, string stderr)
    {
        var combined = (stdout + "\n" + stderr).ToLowerInvariant();
        if (combined.Contains("invalid command", StringComparison.Ordinal) ||
            combined.Contains("unrecognized subcommand", StringComparison.Ordinal) ||
            combined.Contains("unknown command", StringComparison.Ordinal))
            return true;
        return exitCode != 0 && combined.Contains("usage:", StringComparison.Ordinal);
    }

    private static IReadOnlyList<object> ParseArrayJson(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
                return doc.RootElement.EnumerateArray().Select(x => (object)JsonSerializer.Deserialize<object>(x.GetRawText())!).ToList();
        }
        catch { }
        return Array.Empty<object>();
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> DefaultRunAsync(
        string exe, string[] args, int timeoutMs, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var a in args) psi.ArgumentList.Add(a);

            using var proc = Process.Start(psi);
            if (proc is null) return (-1, "", "Failed to start kl.");

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);

            var outTask = proc.StandardOutput.ReadToEndAsync(cts.Token);
            var errTask = proc.StandardError.ReadToEndAsync(cts.Token);
            await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            return (proc.ExitCode, (await outTask.ConfigureAwait(false)).Trim(), (await errTask.ConfigureAwait(false)).Trim());
        }
        catch (OperationCanceledException)
        {
            return (-1, "", "Timed out waiting for Kinlink.");
        }
        catch (Exception ex)
        {
            return (-1, "", ex.Message);
        }
    }
}
