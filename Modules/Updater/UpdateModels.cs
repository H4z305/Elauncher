using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Updater;

public sealed record UpdateItem(
    string Source,
    string Id,
    string Name,
    string Current,
    string Available,
    string Scope,
    bool NeedsAdmin,
    string[] Flags,
    string NotesUrl,
    bool Excluded = false,
    bool Held = false,
    string HeldMajor = "");

public sealed record UpdateEvent(
    string Type,
    string Source,
    string Id,
    string Line,
    bool? Ok = null);

internal interface IUpdateSource
{
    string Id { get; }
    string DisplayName { get; }
    bool DefaultEnabled { get; }
    bool Detected { get; }
    Task<IReadOnlyList<UpdateItem>> ListAsync(CancellationToken ct);
    IAsyncEnumerable<UpdateEvent> ApplyAsync(
        IReadOnlyList<UpdateItem> items,
        bool runElevated,
        ElevationBroker? broker,
        CancellationToken ct);
}

internal static partial class UpdaterExec
{
    private static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(90);

    [GeneratedRegex(@"(\d+)\.(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPairRegex();

    [GeneratedRegex(@"^\s*v?(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex MajorRegex();

    public static async Task<(int ExitCode, string Stdout, string Stderr)> RunCaptureAsync(
        string exe,
        IEnumerable<string> args,
        CancellationToken ct,
        TimeSpan? timeout = null)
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
        if (proc is null) return (-1, "", $"Failed to start {exe}");

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(timeout ?? ListTimeout);

        try
        {
            var outTask = proc.StandardOutput.ReadToEndAsync(linked.Token);
            var errTask = proc.StandardError.ReadToEndAsync(linked.Token);
            await Task.WhenAll(outTask, errTask, proc.WaitForExitAsync(linked.Token)).ConfigureAwait(false);
            return (proc.ExitCode, await outTask.ConfigureAwait(false), await errTask.ConfigureAwait(false));
        }
        catch
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            throw;
        }
    }

    public static async IAsyncEnumerable<UpdateEvent> RunStreamingAsync(
        string source,
        string itemId,
        string exe,
        IEnumerable<string> args,
        [EnumeratorCancellation] CancellationToken ct)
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

        Process? proc = null;
        string? startErr = null;
        try { proc = Process.Start(psi); }
        catch (Exception ex) { startErr = ex.Message; }

        if (proc is null)
        {
            yield return new UpdateEvent("itemDone", source, itemId, startErr ?? $"Failed to start {exe}", Ok: false);
            yield break;
        }

        using (proc)
        {
            var lines = System.Threading.Channels.Channel.CreateUnbounded<string>();

            async Task Pump(StreamReader reader)
            {
                try
                {
                    while (true)
                    {
                        var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                        if (line is null) break;
                        if (!string.IsNullOrWhiteSpace(line))
                            lines.Writer.TryWrite(line);
                    }
                }
                catch { }
            }

            var p1 = Pump(proc.StandardOutput);
            var p2 = Pump(proc.StandardError);
            var wait = proc.WaitForExitAsync(ct);

            _ = Task.WhenAll(p1, p2, wait).ContinueWith(_ => lines.Writer.TryComplete(), TaskScheduler.Default);

            await foreach (var line in lines.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                yield return new UpdateEvent("log", source, itemId, line);
            }

            await wait.ConfigureAwait(false);
            bool ok = proc.ExitCode == 0;
            yield return new UpdateEvent(
                "itemDone",
                source,
                itemId,
                ok ? $"{itemId} updated." : $"{itemId} exited with code {proc.ExitCode}.",
                Ok: ok);
        }
    }

    public static string? ExtractMajor(string version)
    {
        if (string.IsNullOrWhiteSpace(version)) return null;
        var clean = version.Trim().TrimStart('<', '>', '=', '~', '^', ' ');
        var m = MajorRegex().Match(clean);
        return m.Success ? m.Groups[1].Value : null;
    }

    public static bool IsMajorJump(string current, string available)
    {
        var c = ExtractMajor(current);
        var a = ExtractMajor(available);
        if (c is null || a is null) return false;
        return int.TryParse(c, out var ci) && int.TryParse(a, out var ai) && ai > ci;
    }

    public static bool IsLikelyReboot(string id, string name)
    {
        var hay = $"{id} {name}";
        return hay.Contains("VCRedist", StringComparison.OrdinalIgnoreCase)
            || hay.Contains("Visual C++", StringComparison.OrdinalIgnoreCase)
            || hay.Contains("Microsoft.WSL", StringComparison.OrdinalIgnoreCase)
            || hay.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase)
            || hay.Contains("Driver", StringComparison.OrdinalIgnoreCase)
            || hay.Contains("ViGEmBus", StringComparison.OrdinalIgnoreCase)
            || hay.Contains("WindowsUpdate", StringComparison.OrdinalIgnoreCase);
    }
}
