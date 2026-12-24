using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Channels;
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
    string HeldMajor = "",
    bool Blocklisted = false,
    bool IsMicrosoft = false,
    bool Skipped = false)
{
    /// <summary>Offered to the user, and part of "update all".</summary>
    public bool Wanted => !Excluded && !Held && !Skipped;
}

public sealed record UpdateEvent(
    string Type,
    string Source,
    string Id,
    string Line,
    bool? Ok = null,
    bool? RebootRequired = null,
    int? Percent = null,
    string? Stage = null);

public sealed record ParsedProgress(int? Percent, string Stage, string Detail, bool IsTransientBar);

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
    IAsyncEnumerable<UpdateEvent> ApplyWithOptionsAsync(
        IReadOnlyList<UpdateItem> items,
        bool runElevated,
        ElevationBroker? broker,
        bool interactive,
        CancellationToken ct) => ApplyAsync(items, runElevated, broker, ct);
}

internal static partial class UpdaterExec
{
    /// <summary>Told about each package manager started for an update, while "close background apps" is on.</summary>
    internal static Action<Process>? ToolStarted;

    private static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(90);

    [GeneratedRegex(@"^\s*v?(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex MajorRegex();

    [GeneratedRegex(@"\x1B\[[0-9;?]*[ -/]*[@-~]", RegexOptions.CultureInvariant)]
    private static partial Regex AnsiRegex();

    [GeneratedRegex(@"(?<cur>\d+(?:\.\d+)?)\s*(?<cu>B|KB|MB|GB)\s*/\s*(?<tot>\d+(?:\.\d+)?)\s*(?<tu>B|KB|MB|GB)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ByteRatioRegex();

    [GeneratedRegex(@"(?<!\d)(?<pct>100|\d{1,2})\s*%", RegexOptions.CultureInvariant)]
    private static partial Regex PercentRegex();

    public static string StripAnsi(string? s) =>
        string.IsNullOrEmpty(s) ? "" : AnsiRegex().Replace(s, "").Trim();

    public static bool IsSpinnerNoise(string cleanLine)
    {
        if (string.IsNullOrWhiteSpace(cleanLine)) return true;
        if (cleanLine.Length == 1 && cleanLine[0] is '-' or '\\' or '|' or '/') return true;
        foreach (char c in cleanLine)
        {
            if (!char.IsWhiteSpace(c) && c != '█' && c != '▒' && c != '░' && c != '▓' && c != '-' && c != '=')
                return false;
        }
        return true;
    }

    private static double ToBytes(double val, string unit) => unit.ToUpperInvariant() switch
    {
        "B" => val,
        "KB" => val * 1024.0,
        "MB" => val * 1024.0 * 1024.0,
        "GB" => val * 1024.0 * 1024.0 * 1024.0,
        _ => val,
    };

    public static ParsedProgress? ParseProgressLine(string? rawLine)
    {
        var clean = StripAnsi(rawLine);
        if (IsSpinnerNoise(clean)) return null;

        var rm = ByteRatioRegex().Match(clean);
        if (rm.Success
            && double.TryParse(rm.Groups["cur"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double curVal)
            && double.TryParse(rm.Groups["tot"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double totVal)
            && totVal > 0)
        {
            double curBytes = ToBytes(curVal, rm.Groups["cu"].Value);
            double totBytes = ToBytes(totVal, rm.Groups["tu"].Value);
            if (totBytes > 0)
            {
                int pct = Math.Clamp((int)Math.Round(curBytes / totBytes * 100.0), 0, 100);
                var detail = $"{rm.Groups["cur"].Value} {rm.Groups["cu"].Value.ToUpperInvariant()} / {rm.Groups["tot"].Value} {rm.Groups["tu"].Value.ToUpperInvariant()}";
                return new ParsedProgress(pct, "downloading", detail, IsTransientBar: true);
            }
        }

        var pm = PercentRegex().Match(clean);
        if (pm.Success && int.TryParse(pm.Groups["pct"].Value, out int pctOnly))
        {
            int pct = Math.Clamp(pctOnly, 0, 100);
            bool looksInstalling = clean.Contains("install", StringComparison.OrdinalIgnoreCase)
                || clean.Contains("extract", StringComparison.OrdinalIgnoreCase);
            return new ParsedProgress(pct, looksInstalling ? "installing" : "downloading", $"{pct}%", IsTransientBar: true);
        }

        if (clean.Contains("Successfully installed", StringComparison.OrdinalIgnoreCase))
            return new ParsedProgress(100, "done", clean, IsTransientBar: false);

        if (clean.Contains("Starting package install", StringComparison.OrdinalIgnoreCase)
            || clean.Contains("Installing ", StringComparison.OrdinalIgnoreCase)
            || clean.Contains("Upgrading ", StringComparison.OrdinalIgnoreCase)
            || clean.Contains("Uninstalling ", StringComparison.OrdinalIgnoreCase))
            return new ParsedProgress(null, "installing", clean, IsTransientBar: false);

        if (clean.Contains("hash", StringComparison.OrdinalIgnoreCase)
            || clean.Contains("Verifying", StringComparison.OrdinalIgnoreCase))
            return new ParsedProgress(null, "verifying", clean, IsTransientBar: false);

        if (clean.Contains("Downloading", StringComparison.OrdinalIgnoreCase)
            || clean.Contains("Fetching", StringComparison.OrdinalIgnoreCase))
            return new ParsedProgress(null, "downloading", clean, IsTransientBar: false);

        return null;
    }

    public static async Task PumpSegmentsAsync(StreamReader reader, ChannelWriter<string> writer, CancellationToken ct)
    {
        var buf = new char[1024];
        var sb = new StringBuilder();
        try
        {
            while (true)
            {
                int n = await reader.ReadAsync(buf.AsMemory(0, buf.Length), ct).ConfigureAwait(false);
                if (n <= 0) break;

                for (int i = 0; i < n; i++)
                {
                    char c = buf[i];
                    if (c == '\r' || c == '\n')
                    {
                        if (sb.Length > 0)
                        {
                            var seg = sb.ToString();
                            sb.Clear();
                            if (!string.IsNullOrWhiteSpace(seg))
                                writer.TryWrite(seg);
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
            }
            if (sb.Length > 0)
            {
                var rem = sb.ToString();
                if (!string.IsNullOrWhiteSpace(rem))
                    writer.TryWrite(rem);
            }
        }
        catch { }
    }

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
            yield return new UpdateEvent("itemDone", source, itemId, startErr ?? $"Failed to start {exe}", Ok: false, Stage: "failed");
            yield break;
        }

        ToolStarted?.Invoke(proc);
        yield return new UpdateEvent("itemStart", source, itemId, $"Starting {itemId}...", Percent: 0, Stage: "downloading");

        using (proc)
        {
            using var cancelReg = ct.Register(() =>
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            });
            var lines = Channel.CreateUnbounded<string>();
            var p1 = PumpSegmentsAsync(proc.StandardOutput, lines.Writer, ct);
            var p2 = PumpSegmentsAsync(proc.StandardError, lines.Writer, ct);
            var wait = proc.WaitForExitAsync(ct);

            _ = Task.WhenAll(p1, p2, wait).ContinueWith(_ => lines.Writer.TryComplete(), TaskScheduler.Default);

            int? lastPct = null;
            string lastStage = "";
            long lastEmitTick = 0;

            await foreach (var raw in lines.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                var clean = StripAnsi(raw);
                if (IsSpinnerNoise(clean)) continue;

                var prog = ParseProgressLine(clean);
                if (prog is not null)
                {
                    long nowTick = Environment.TickCount64;
                    bool stageChanged = !string.Equals(lastStage, prog.Stage, StringComparison.Ordinal);
                    bool pctChanged = prog.Percent != lastPct;
                    if (stageChanged || prog.Percent == 100 || (pctChanged && nowTick - lastEmitTick >= 120))
                    {
                        lastPct = prog.Percent ?? lastPct;
                        lastStage = prog.Stage;
                        lastEmitTick = nowTick;
                        yield return new UpdateEvent("itemProgress", source, itemId, prog.Detail, Percent: prog.Percent, Stage: prog.Stage);
                    }
                    if (!prog.IsTransientBar)
                        yield return new UpdateEvent("log", source, itemId, clean);
                }
                else
                {
                    yield return new UpdateEvent("log", source, itemId, clean);
                }
            }

            await wait.ConfigureAwait(false);
            int code = proc.ExitCode;
            bool rebootReq = code is 3010 or 1641;
            bool ok = code is 0 or 3010 or 1641;
            if (code == 1641)
                RestartGuard.HandleOsShutdownAttempt($"{itemId} exit 1641 (reboot initiated)");

            yield return new UpdateEvent(
                "itemDone",
                source,
                itemId,
                rebootReq
                    ? $"{itemId} updated (reboot required — held for your confirmation)."
                    : ok ? $"{itemId} updated." : FormatFailureHint(source, itemId, code),
                Ok: ok,
                RebootRequired: rebootReq,
                Percent: ok ? 100 : null,
                Stage: ok ? (rebootReq ? "reboot" : "done") : "failed");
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
            || hay.Contains("WindowsUpdate", StringComparison.OrdinalIgnoreCase)
            || hay.Contains("ElectronicArts", StringComparison.OrdinalIgnoreCase)
            || hay.Contains("EADesktop", StringComparison.OrdinalIgnoreCase)
            || hay.Contains("EA app", StringComparison.OrdinalIgnoreCase)
            || hay.Contains("ea-app", StringComparison.OrdinalIgnoreCase)
            || hay.Contains("Nvidia", StringComparison.OrdinalIgnoreCase)
            || hay.Contains("Realtek", StringComparison.OrdinalIgnoreCase)
            || hay.Contains("Chipset", StringComparison.OrdinalIgnoreCase)
            || hay.Contains("Firmware", StringComparison.OrdinalIgnoreCase);
    }

    public static async IAsyncEnumerable<UpdateEvent> ApplyElevatedBrokerAsync(
        string sourceId,
        IReadOnlyList<UpdateItem> items,
        ElevationBroker broker,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var validIds = new List<string>();
        foreach (var item in items)
        {
            if (Elevated.IsValidId(item.Id))
                validIds.Add(item.Id);
            else
                yield return new UpdateEvent("itemDone", sourceId, item.Id, $"Skipped invalid ID '{item.Id}'.", Ok: false, Stage: "failed");
        }
        if (validIds.Count == 0)
        {
            yield return new UpdateEvent("error", sourceId, "", $"No valid {sourceId} package IDs.");
            yield break;
        }

        var ch = Channel.CreateUnbounded<UpdateEvent>();
        var lines = new List<string>();
        var doneIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string activeId = "";

        var runTask = Task.Run(async () =>
        {
            try
            {
                var res = await broker.RunAsync(
                    new[] { "pkg-update", "--source", sourceId, "--ids", string.Join(",", validIds) },
                    rawLine =>
                    {
                        lock (lines) lines.Add(rawLine);

                        if (rawLine.StartsWith("[ITEM_START:", StringComparison.OrdinalIgnoreCase) && rawLine.EndsWith(']'))
                        {
                            activeId = rawLine["[ITEM_START:".Length..^1];
                            ch.Writer.TryWrite(new UpdateEvent("itemStart", sourceId, activeId, $"Starting {activeId}...", Percent: 0, Stage: "downloading"));
                            return;
                        }

                        if (rawLine.StartsWith("[ITEM:", StringComparison.OrdinalIgnoreCase) && rawLine.EndsWith(']'))
                        {
                            var body = rawLine["[ITEM:".Length..^1];
                            int split = body.LastIndexOf(':');
                            if (split > 0 && int.TryParse(body[(split + 1)..], out int code))
                            {
                                var itemId = body[..split];
                                doneIds.Add(itemId);
                                bool rebootReq = code is 3010 or 1641;
                                bool ok = code is 0 or 3010 or 1641;
                                if (code == 1641)
                                    RestartGuard.HandleOsShutdownAttempt($"{itemId} elevated exit 1641");
                                var msg = rebootReq
                                    ? $"{itemId} updated (code {code}: reboot required — held for confirmation)."
                                    : ok ? $"{itemId} updated." : FormatFailureHint(sourceId, itemId, code);
                                ch.Writer.TryWrite(new UpdateEvent("itemDone", sourceId, itemId, msg, Ok: ok, RebootRequired: rebootReq, Percent: ok ? 100 : null, Stage: ok ? (rebootReq ? "reboot" : "done") : "failed"));
                            }
                            return;
                        }

                        var clean = StripAnsi(rawLine);
                        if (IsSpinnerNoise(clean)) return;

                        if (!string.IsNullOrEmpty(activeId))
                        {
                            var prog = ParseProgressLine(clean);
                            if (prog is not null)
                            {
                                ch.Writer.TryWrite(new UpdateEvent("itemProgress", sourceId, activeId, prog.Detail, Percent: prog.Percent, Stage: prog.Stage));
                                if (prog.IsTransientBar) return;
                            }
                        }

                        ch.Writer.TryWrite(new UpdateEvent("log", sourceId, activeId, clean));
                    },
                    ct).ConfigureAwait(false);

                foreach (var itemId in validIds)
                {
                    if (doneIds.Contains(itemId)) continue;
                    var (ok, rebootReq, msg) = ParseElevatedItemOutcome(lines, itemId, res);
                    ch.Writer.TryWrite(new UpdateEvent("itemDone", sourceId, itemId, msg, Ok: ok, RebootRequired: rebootReq, Percent: ok ? 100 : null, Stage: ok ? (rebootReq ? "reboot" : "done") : "failed"));
                }
            }
            catch (Exception ex)
            {
                ch.Writer.TryWrite(new UpdateEvent("error", sourceId, "", ex.Message));
            }
            finally
            {
                ch.Writer.TryComplete();
            }
        }, ct);

        await foreach (var ev in ch.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            yield return ev;

        await runTask.ConfigureAwait(false);
    }

    public static (bool Ok, bool RebootRequired, string Message) ParseElevatedItemOutcome(
        IReadOnlyList<string> lines,
        string id,
        ElevationResult res)
    {
        var tagPrefix = $"[ITEM:{id}:";
        foreach (var line in lines)
        {
            if (!line.StartsWith(tagPrefix, StringComparison.OrdinalIgnoreCase) || !line.EndsWith(']'))
                continue;
            var codeStr = line[tagPrefix.Length..^1];
            if (int.TryParse(codeStr, out int code))
            {
                bool rebootReq = code is 3010 or 1641;
                bool ok = code is 0 or 3010 or 1641;
                if (rebootReq)
                    return (true, true, $"{id} updated (code {code}: reboot required — held for confirmation).");
                return (ok, false, ok ? $"{id} updated." : FormatFailureHint("pkg", id, code));
            }
        }
        bool anyReboot = false;
        foreach (var line in lines)
        {
            if (line.StartsWith($"[REBOOT_REQUIRED:{id}:", StringComparison.OrdinalIgnoreCase))
            {
                anyReboot = true;
                break;
            }
        }
        return (res.Ok, anyReboot, res.Message);
    }

    [GeneratedRegex(@"(?:code |\()(-?\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExitCodeRegex();

    /// <summary>Why an update failed, as one word the page has a sentence for: admin, in-use, busy, network, damaged, no-installer,
    /// not-found, disk, cancelled, restart, policy, timeout or unknown.</summary>
    public static string FailureReason(string message)
    {
        var m = ExitCodeRegex().Match(message);
        var byCode = m.Success && int.TryParse(m.Groups[1].Value, out int code) ? unchecked((uint)code) switch
        {
            5 or 740 or 0x8A150019 => "admin",
            1603 or 0x8A150101 or 0x8A150103 or 0x8A150111 => "in-use",
            1618 or 0x8A150102 => "busy",
            1602 or 1223 or 0x8A15010C or 0x8A150005 => "cancelled",
            112 or 0x8A150105 => "disk",
            0x8A150008 or 0x8A150028 or 0x8A150107 or 0x80072EE7 or 0x80072EFD or 12007 => "network",
            0x8A150011 or 0x8A15002D or 0x8A15002E => "damaged",
            0x8A150010 or 0x8A15002B => "no-installer",
            0x8A150014 or 0x8A150017 => "not-found",
            0x8A150109 or 0x8A15010A or 0x8A15010B => "restart",
            1625 or 0x8A15010F => "policy",
            _ => "",
        } : "";
        if (byCode.Length > 0) return byCode;
        bool Has(params string[] words) => Array.Exists(words, w => message.Contains(w, StringComparison.OrdinalIgnoreCase));
        return Has("UAC", "elevation was cancelled", "cancelled", "canceled") ? "cancelled"
            : Has("timed out", "timeout") ? "timeout"
            : Has("EACCES", "EPERM", "access is denied", "access denied", "administrator") ? "admin"
            : Has("EBUSY", "being used by another process", "in use") ? "in-use"
            : Has("ENOTFOUND", "ETIMEDOUT", "ECONNRESET", "network", "could not resolve", "connection") ? "network"
            : Has("ENOSPC", "not enough space", "disk full") ? "disk"
            : Has("hash", "checksum") ? "damaged"
            : Has("not found") ? "not-found" : "unknown";
    }

    public static string FormatFailureHint(string source, string itemId, int code)
    {
        return code switch
        {
            -1978335189 => $"{itemId} failed ({code}: no matching silent upgrade installer — try Interactive or Blocklist).",
            -1978335212 or 5 or 1603 => $"{itemId} failed (code {code}: try Retry Admin or Interactive, or close the running app).",
            1618 => $"{itemId} failed (code 1618: another installer is still busy — try Retry in a few seconds).",
            -1978335192 => $"{itemId} failed ({code}: download failed or blocked — check connection and Retry).",
            _ => $"{itemId} exited with code {code} — try Retry Admin or Interactive.",
        };
    }
}
