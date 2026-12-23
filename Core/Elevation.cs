using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace EmilyLauncher.Core;

public sealed record ElevationResult(bool Ok, bool Cancelled, int ExitCode, string Message, string JobId);

public sealed class ElevationBroker
{
    public async Task<ElevationResult> RunAsync(
        IReadOnlyList<string> verbAndArgs,
        Action<string>? onLine = null,
        CancellationToken ct = default)
    {
        var jobId = Guid.NewGuid().ToString("N");
        var fullArgs = new List<string> { "--elevated" };
        fullArgs.AddRange(verbAndArgs);
        fullArgs.Add("--job");
        fullArgs.Add(jobId);

        if (!Elevated.TryParseArgs(fullArgs.ToArray(), out _, out var err))
            return new ElevationResult(false, false, 2, err, jobId);

        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            return new ElevationResult(false, false, 1, "Cannot resolve launcher executable path for elevation.", jobId);

        Directory.CreateDirectory(Paths.JobsDir);
        var jobPath = Elevated.GetJobPath(jobId);

        var psi = new ProcessStartInfo(exePath)
        {
            Verb = "runas",
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        foreach (var arg in fullArgs)
            psi.ArgumentList.Add(arg);

        Process? proc;
        try
        {
            proc = PcEdge.StartElevated(psi);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new ElevationResult(false, true, 1223, "UAC elevation was cancelled.", jobId);
        }
        catch (Exception ex)
        {
            return new ElevationResult(false, false, 1, ex.Message, jobId);
        }

        if (proc is null)
            return new ElevationResult(false, false, 1, "Failed to start elevated helper.", jobId);

        using (proc)
        {
            long offset = 0;
            var lastMessage = "";
            while (!proc.HasExited)
            {
                ct.ThrowIfCancellationRequested();
                offset = TailNewLines(jobPath, offset, onLine, ref lastMessage);
                await Task.Delay(150, ct).ConfigureAwait(false);
            }

            // Drain any remaining lines written right before exit.
            await Task.Delay(80, CancellationToken.None).ConfigureAwait(false);
            offset = TailNewLines(jobPath, offset, onLine, ref lastMessage);

            int code = proc.ExitCode;
            bool ok = code == 0;
            if (string.IsNullOrWhiteSpace(lastMessage))
                lastMessage = ok ? "Completed." : $"Elevated helper exited with code {code}.";
            return new ElevationResult(ok, false, code, lastMessage, jobId);
        }
    }

    private static long TailNewLines(string path, long offset, Action<string>? onLine, ref string lastMessage)
    {
        try
        {
            if (!File.Exists(path)) return offset;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length <= offset) return offset;
            fs.Seek(offset, SeekOrigin.Begin);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            string? line;
            while ((line = sr.ReadLine()) is not null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    if (doc.RootElement.TryGetProperty("message", out var msgEl) && msgEl.ValueKind == JsonValueKind.String)
                    {
                        var msg = msgEl.GetString() ?? "";
                        if (!string.IsNullOrWhiteSpace(msg))
                        {
                            lastMessage = msg;
                            onLine?.Invoke(msg);
                        }
                    }
                }
                catch
                {
                    lastMessage = line;
                    onLine?.Invoke(line);
                }
            }
            return fs.Position;
        }
        catch
        {
            return offset;
        }
    }
}
