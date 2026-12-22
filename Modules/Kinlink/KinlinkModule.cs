using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Kinlink;

/// <summary>
/// What Home shows. State: "absent" (not installed), "closed" (installed, not running), "basic" (status and
/// count), "full" (the owner shares names with Elauncher) or "error" ("timeout" or "failed" in Error).
/// SupportsV2 means `tile` v1 has answered: Kinlink can then navigate with --open and sharing can be turned on.
/// </summary>
public sealed record KinlinkStatusSnapshot(
    string State,
    string Availability = "unknown",
    string Back = "",
    int Connections = 0,
    int HeldCount = 0,
    bool SupportsV2 = false,
    IReadOnlyList<KinlinkPendingItem>? PendingItems = null,
    IReadOnlyList<string>? FriendsOnline = null,
    int FriendsTotal = 0,
    int ProjectsActive = 0,
    int BatonMine = 0,
    string Update = "",
    string Error = "")
{
    public bool Available => State != "absent";
    public bool Active => State is "basic" or "full";
}

internal sealed class KinlinkModule : ILauncherModule
{
    public string Id => "kinlink";
    public string Name => "Kinlink";
    public bool Optional => true;

    /// <summary>On by default: the tile stays hidden until Kinlink is installed, so a later install just shows up.</summary>
    public bool DefaultEnabled => true;

    public delegate Task<(int ExitCode, string Stdout, string Stderr)> CommandRunner(
        string exe, string[] args, int timeoutMs, CancellationToken ct);

    private const int CommandTimeoutMs = 3000;

    /// <summary>A restart between two polls leaves no trace, so an old answer is also re-checked after this long.</summary>
    internal static readonly TimeSpan RedetectAfter = TimeSpan.FromMinutes(5);

    private readonly Func<string>? _homeOverride;
    private readonly Func<Config?, string?>? _klOverride;
    private readonly CommandRunner _run;
    private readonly Action<ProcessStartInfo> _launch;
    private readonly TimeProvider _clock;

    private readonly object _gate = new();
    private Task<KinlinkStatusSnapshot>? _inFlight;
    private ModuleContext? _ctx;

    // What `tile` last proved about one exact kl.exe. Cleared when that file changes or Kinlink is seen closed.
    private string _tileStamp = "";
    private bool? _tileSupported;
    private DateTimeOffset _tileCheckedAt;

    public KinlinkModule(
        Func<string>? homeOverride = null,
        Func<Config?, string?>? klOverride = null,
        CommandRunner? commandRunner = null,
        Action<ProcessStartInfo>? launch = null,
        TimeProvider? clock = null)
    {
        _homeOverride = homeOverride;
        _klOverride = klOverride;
        _run = commandRunner ?? DefaultRunAsync;
        _launch = launch ?? (psi => Process.Start(psi)?.Dispose());
        _clock = clock ?? TimeProvider.System;
    }

    public bool IsInstalled(Config? cfg) => ResolveKlExe(cfg) is not null;

    public string ResolveHome(Config? cfg)
    {
        if (_homeOverride is not null) return _homeOverride();
        var custom = Setting(cfg?.Settings, "home");
        return custom.Length > 0 ? custom : Paths.KinlinkHome;
    }

    public string? ResolveKlExe(Config? cfg)
    {
        if (_klOverride is not null) return _klOverride(cfg);

        var custom = CliPathOverride(cfg?.Settings);
        if (custom is not null) return custom;
        if (File.Exists(Paths.KinlinkCli)) return Paths.KinlinkCli;

        // "kl" is a short name other tools use too: from PATH it counts only next to Kinlink's own window.
        var onPath = Catalog.OnPath("kl");
        return onPath is not null && GuiBeside(onPath) is not null ? onPath : null;
    }

    public string? ResolveGuiExe(Config? cfg)
    {
        var kl = ResolveKlExe(cfg);
        if (kl is not null && GuiBeside(kl) is { } beside) return beside;
        return GuiBeside(Paths.KinlinkCli);
    }

    /// <summary>The `cliPath` module setting, when it points at a real file.</summary>
    internal static string? CliPathOverride(Settings? settings)
    {
        var path = Setting(settings, "cliPath");
        return path.Length > 0 && File.Exists(path) ? path : null;
    }

    private static string? GuiBeside(string kl)
    {
        var gui = Path.Combine(Path.GetDirectoryName(kl) ?? "", "kinlink.exe");
        return File.Exists(gui) ? gui : null;
    }

    private static string Setting(Settings? settings, string key) =>
        settings?.Modules is { } mods && mods.TryGetValue("kinlink", out var ms) &&
        ms.Values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? Environment.ExpandEnvironmentVariables(value.Trim())
            : "";

    public Task StartAsync(ModuleContext ctx, CancellationToken ct)
    {
        _ctx = ctx;
        Forget();
        return Task.CompletedTask;
    }

    public Task StopAsync() => Task.CompletedTask;

    public async Task<object?> HandleAsync(string verb, JsonElement args, CancellationToken ct)
    {
        var cfg = _ctx?.Config();
        switch (verb)
        {
            case "status":
                return new { @event = "status", snapshot = await PollAsync(cfg, ct) };

            // A file check for Settings: starts no process.
            case "installed":
                return new { @event = "installed", installed = await Task.Run(() => IsInstalled(cfg), ct) };

            case "open":
            {
                var screen = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("screen", out var s) &&
                             s.ValueKind == JsonValueKind.String ? s.GetString() ?? "" : "";
                return new { @event = "opened", ok = Open(cfg, screen) };
            }
        }
        return new { error = $"Unknown kinlink verb '{verb}'." };
    }

    /// <summary>Callers that arrive during a poll share it, so two polls never overlap.</summary>
    public Task<KinlinkStatusSnapshot> PollAsync(Config? cfg, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_inFlight is { IsCompleted: false }) return _inFlight;
            return _inFlight = Task.Run(() => PollCoreAsync(cfg, ct), ct);
        }
    }

    private async Task<KinlinkStatusSnapshot> PollCoreAsync(Config? cfg, CancellationToken ct)
    {
        if (ResolveKlExe(cfg) is not { } kl) return new KinlinkStatusSnapshot("absent");

        var home = ResolveHome(cfg);
        if (!File.Exists(Path.Combine(home, "pipe"))) return Closed();

        if (ShouldAskForTile(kl))
        {
            var (code, stdout, stderr) = await _run(kl, ["--home", home, "tile"], CommandTimeoutMs, ct).ConfigureAwait(false);
            if (code != 0 && !IsUnknownCommand(stdout, stderr)) return Unreachable(stderr);

            var tile = code == 0 ? KinlinkTile.Parse(stdout) : null;
            _tileSupported = tile is not null;
            _tileCheckedAt = _clock.GetUtcNow();
            if (tile is not null)
            {
                return new KinlinkStatusSnapshot(
                    tile.Sharing ? "full" : "basic", tile.Availability, tile.Back,
                    HeldCount: tile.PendingCount,
                    SupportsV2: true,
                    PendingItems: tile.PendingItems,
                    FriendsOnline: tile.FriendsOnline,
                    FriendsTotal: tile.FriendsTotal,
                    ProjectsActive: tile.ProjectsActive,
                    BatonMine: tile.BatonMine,
                    Update: tile.Update);
            }
        }

        var status = await _run(kl, ["--home", home, "status"], CommandTimeoutMs, ct).ConfigureAwait(false);
        if (status.ExitCode != 0) return Unreachable(status.Stderr);
        var preview = await _run(kl, ["--home", home, "preview"], CommandTimeoutMs, ct).ConfigureAwait(false);

        // `status` also carries this device's id and port; only these three values leave this method.
        return ReadObject(status.Stdout, r => new KinlinkStatusSnapshot(
                   "basic", KinlinkTile.ReadAvailability(r), KinlinkTile.ReadBack(r),
                   Connections: KinlinkTile.Number(r, "connections"),
                   HeldCount: preview.ExitCode == 0 ? ReadObject(preview.Stdout, p => (int?)KinlinkTile.Number(p, "count")) ?? 0 : 0))
               ?? new KinlinkStatusSnapshot("error", Error: "failed");
    }

    private bool ShouldAskForTile(string kl)
    {
        var file = new FileInfo(kl);
        var stamp = file.Exists ? $"{kl}|{file.LastWriteTimeUtc.Ticks}|{file.Length}" : kl;
        if (stamp != _tileStamp)
        {
            Forget();
            _tileStamp = stamp;
        }
        return _tileSupported != false || _clock.GetUtcNow() - _tileCheckedAt >= RedetectAfter;
    }

    private void Forget()
    {
        _tileStamp = "";
        _tileSupported = null;
    }

    private KinlinkStatusSnapshot Closed()
    {
        Forget();
        return new KinlinkStatusSnapshot("closed", "off");
    }

    /// <summary>kl reports a pipe nobody serves as Windows error 2; its number survives translated messages.</summary>
    private KinlinkStatusSnapshot Unreachable(string stderr) =>
        stderr.Contains("(os error 2)", StringComparison.Ordinal)
            ? Closed()
            : new KinlinkStatusSnapshot("error", Error: stderr == TimedOut ? "timeout" : "failed");

    private bool Open(Config? cfg, string screen)
    {
        if (ResolveGuiExe(cfg) is not { } gui) return false;
        var psi = new ProcessStartInfo(gui) { UseShellExecute = false };

        // Kinlink before 0.7 exits silently on --open, so it is passed only once `tile` has answered.
        // Always name a screen then: a plain start opens a second window that cannot load the profile in use.
        if (_tileSupported == true)
        {
            psi.ArgumentList.Add("--open");
            psi.ArgumentList.Add(KinlinkTile.Screens.Contains(screen) ? screen : "home");
        }
        try
        {
            _launch(psi);
            return true;
        }
        catch (Exception ex)
        {
            _ctx?.Log("kinlink open failed", ex);
            return false;
        }
    }

    /// <summary>The daemon's public pipe answers "window only" to every command it does not offer.</summary>
    private static bool IsUnknownCommand(string stdout, string stderr)
    {
        var text = stdout + "\n" + stderr;
        foreach (var marker in (string[])["window only", "invalid command", "unrecognized subcommand", "unknown command", "usage:"])
            if (text.Contains(marker, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static T? ReadObject<T>(string raw, Func<JsonElement, T> read)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? read(doc.RootElement) : default;
        }
        catch (JsonException) { return default; }
    }

    private const string TimedOut = "Timed out waiting for Kinlink.";

    private static async Task<(int ExitCode, string Stdout, string Stderr)> DefaultRunAsync(
        string exe, string[] args, int timeoutMs, CancellationToken ct)
    {
        Process? proc = null;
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

            proc = Process.Start(psi);
            if (proc is null) return (-1, "", "Failed to start kl.");

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);

            var outTask = ReadBoundedAsync(proc.StandardOutput, cts.Token);
            var errTask = ReadBoundedAsync(proc.StandardError, cts.Token);
            await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            return (proc.ExitCode, (await outTask.ConfigureAwait(false)).Trim(), (await errTask.ConfigureAwait(false)).Trim());
        }
        catch (OperationCanceledException) { return (-1, "", TimedOut); }
        catch (Exception ex) { return (-1, "", ex.Message); }
        finally
        {
            try { if (proc is { HasExited: false }) proc.Kill(entireProcessTree: true); } catch { }
            proc?.Dispose();
        }
    }

    /// <summary>Drains the stream but keeps at most one character more than the parser accepts.</summary>
    private static async Task<string> ReadBoundedAsync(StreamReader reader, CancellationToken ct)
    {
        var kept = new StringBuilder();
        var buffer = new char[4096];
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false)) > 0)
            kept.Append(buffer, 0, Math.Min(read, KinlinkTile.MaxChars + 1 - kept.Length));
        return kept.ToString();
    }
}
