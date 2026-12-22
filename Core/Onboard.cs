using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Modules.Kinlink;

namespace EmilyLauncher.Core;

public sealed class OnboardException : Exception
{
    public int ExitCode { get; }
    public string Stderr { get; }

    public OnboardException(string message, int exitCode = -1, string stderr = "")
        : base(message)
    {
        ExitCode = exitCode;
        Stderr = stderr;
    }
}

public sealed record OnboardEngineInfo(
    bool Available,
    string Kind,
    string? ExecutablePath,
    bool RequiresOnboardSubcommand,
    string Message);

/// <summary>
/// Client for the external kinlink-onboard (or `kl onboard`) JSON CLI contract.
/// Never uses shell execution; verifies SHA-256 for bundled tools\kinlink-onboard.exe.
/// </summary>
public sealed class OnboardClient
{
    public const int MaxStdinBytes = 1024 * 1024;
    public const int MaxStdoutBytes = 4 * 1024 * 1024;

    private static readonly TimeSpan QuestionsTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MutatingTimeout = TimeSpan.FromSeconds(120);

    private readonly Func<Settings?>? _getSettings;
    private readonly string? _overrideExecutable;
    private readonly string? _toolsDir;

    public OnboardClient(
        Func<Settings?>? getSettings = null,
        string? overrideExecutable = null,
        string? toolsDir = null)
    {
        _getSettings = getSettings;
        _overrideExecutable = overrideExecutable;
        _toolsDir = toolsDir;
    }

    public OnboardEngineInfo Detect()
    {
        if (!string.IsNullOrWhiteSpace(_overrideExecutable))
        {
            if (File.Exists(_overrideExecutable))
            {
                bool isKl = IsKlExecutable(_overrideExecutable);
                return new OnboardEngineInfo(true, "override", Path.GetFullPath(_overrideExecutable), isKl, "Ready");
            }
            return new OnboardEngineInfo(false, "none", null, false, "Configured onboarding binary was not found.");
        }

        string? bundledError = null;
        var toolsDir = _toolsDir ?? Paths.ToolsDir;
        var bundledExe = Path.Combine(toolsDir, "kinlink-onboard.exe");
        var bundledShaPath = Path.Combine(toolsDir, "kinlink-onboard.sha256");

        if (File.Exists(bundledExe))
        {
            if (TryVerifySha256(bundledExe, bundledShaPath, out var reason))
                return new OnboardEngineInfo(true, "bundled", bundledExe, false, "Bundled onboarding engine verified.");
            bundledError = reason;
        }

        var settings = _getSettings?.Invoke();
        var configured = settings?.OnboardCliPath;
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            var full = Path.GetFullPath(configured);
            return new OnboardEngineInfo(true, "configured", full, IsKlExecutable(full), "Configured onboarding CLI ready.");
        }

        if (KinlinkModule.CliPathOverride(settings) is { } chosenKl)
            return new OnboardEngineInfo(true, "kl", chosenKl, true, "Using Kinlink CLI.");

        if (File.Exists(Paths.KinlinkCli))
            return new OnboardEngineInfo(true, "kl", Paths.KinlinkCli, true, "Using Kinlink CLI.");

        var pathKl = Catalog.OnPath("kl");
        if (!string.IsNullOrWhiteSpace(pathKl) && File.Exists(pathKl))
            return new OnboardEngineInfo(true, "kl", pathKl, true, "Using Kinlink CLI from PATH.");

        var msg = bundledError ?? "AI workspace builder opens here once Kinlink's onboarding engine is installed.";
        return new OnboardEngineInfo(false, "none", null, false, msg);
    }

    public Task<JsonDocument> QuestionsAsync(CancellationToken ct = default) =>
        InvokeAsync(["questions"], null, QuestionsTimeout, ct);

    public Task<JsonDocument> ScanAsync(string rootPath, bool pathTools = false, CancellationToken ct = default)
    {
        var args = new List<string> { "scan", "--path", rootPath };
        if (pathTools) args.Add("--path-tools");
        args.Add("--confirm");
        return InvokeAsync(args, null, DefaultTimeout, ct);
    }

    public Task<JsonDocument> PlanAsync(string answersJson, CancellationToken ct = default) =>
        InvokeAsync(["plan", "--answers", "-"], answersJson, DefaultTimeout, ct);

    public Task<JsonDocument> PreviewAsync(string planJson, CancellationToken ct = default) =>
        InvokeAsync(["preview", "--plan", "-"], planJson, DefaultTimeout, ct);

    public Task<JsonDocument> ApplyAsync(string planJson, CancellationToken ct = default) =>
        InvokeAsync(["apply", "--plan", "-", "--confirm"], planJson, MutatingTimeout, ct);

    public Task<JsonDocument> RollbackAsync(string planJson, CancellationToken ct = default) =>
        InvokeAsync(["rollback", "--plan", "-", "--confirm"], planJson, MutatingTimeout, ct);

    public Task<JsonDocument> HealthAsync(string rootPath, bool fix = false, CancellationToken ct = default)
    {
        var args = new List<string> { "health", "--path", rootPath };
        if (fix)
        {
            args.Add("--fix");
            args.Add("--confirm");
        }
        return InvokeAsync(args, null, DefaultTimeout, ct);
    }

    public async Task<JsonDocument> InvokeAsync(
        IReadOnlyList<string> args,
        string? stdinJson,
        TimeSpan timeout,
        CancellationToken ct = default)
    {
        var info = Detect();
        if (!info.Available || string.IsNullOrWhiteSpace(info.ExecutablePath))
            throw new OnboardException(info.Message);

        if (stdinJson is not null && Encoding.UTF8.GetByteCount(stdinJson) > MaxStdinBytes)
            throw new OnboardException("Onboard input exceeds the 1 MiB limit.");

        var psi = new ProcessStartInfo(info.ExecutablePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        if (info.RequiresOnboardSubcommand)
            psi.ArgumentList.Add("onboard");
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi)
            ?? throw new OnboardException("Failed to start onboarding engine.");

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(timeout);

        try
        {
            if (stdinJson is not null)
            {
                await process.StandardInput.WriteAsync(stdinJson.AsMemory(), linked.Token).ConfigureAwait(false);
            }
            process.StandardInput.Close();

            var stdoutTask = ReadBoundedAsync(process.StandardOutput.BaseStream, MaxStdoutBytes, linked.Token);
            var stderrTask = ReadBoundedAsync(process.StandardError.BaseStream, 256 * 1024, linked.Token);

            await Task.WhenAll(stdoutTask, stderrTask, process.WaitForExitAsync(linked.Token)).ConfigureAwait(false);

            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);

            if (process.ExitCode != 0)
                throw new OnboardException(ExtractErrorMessage(stdout, stderr, process.ExitCode), process.ExitCode, stderr);

            try
            {
                return JsonDocument.Parse(stdout.TrimStart('\uFEFF'));
            }
            catch (JsonException ex)
            {
                throw new OnboardException($"Invalid JSON from onboarding engine: {ex.Message}", process.ExitCode, stderr);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            TryKillTree(process);
            throw new OnboardException($"Onboarding command timed out after {(int)timeout.TotalSeconds}s.");
        }
        catch (OnboardException)
        {
            TryKillTree(process);
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            TryKillTree(process);
            throw new OnboardException(ex.Message);
        }
    }

    internal static bool TryVerifySha256(string exePath, string shaFilePath, out string error)
    {
        error = "";
        if (!File.Exists(shaFilePath))
        {
            error = "Bundled kinlink-onboard.exe cannot run without kinlink-onboard.sha256.";
            return false;
        }

        string expected;
        try
        {
            var raw = File.ReadAllText(shaFilePath).Trim();
            expected = raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0].ToLowerInvariant();
        }
        catch (Exception ex)
        {
            error = $"Could not read kinlink-onboard.sha256: {ex.Message}";
            return false;
        }

        if (expected.Length != 64)
        {
            error = "Invalid SHA-256 digest in kinlink-onboard.sha256.";
            return false;
        }

        try
        {
            using var fs = File.OpenRead(exePath);
            var actual = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                error = "Bundled kinlink-onboard.exe failed SHA-256 verification.";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = $"Could not hash kinlink-onboard.exe: {ex.Message}";
            return false;
        }
    }

    private static bool IsKlExecutable(string path) =>
        Path.GetFileNameWithoutExtension(path).Equals("kl", StringComparison.OrdinalIgnoreCase);

    private static async Task<string> ReadBoundedAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        var buffer = new byte[8192];
        using var ms = new MemoryStream();
        int total = 0;
        while (true)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
            if (read == 0) break;
            total += read;
            if (total > maxBytes)
                throw new OnboardException($"Onboarding output exceeded {maxBytes / (1024 * 1024)} MiB limit.");
            ms.Write(buffer, 0, read);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static string ExtractErrorMessage(string stdout, string stderr, int exitCode)
    {
        var trimmed = stdout.Trim();
        if (trimmed.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                if (doc.RootElement.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.String)
                {
                    var msg = err.GetString();
                    if (!string.IsNullOrWhiteSpace(msg)) return msg!;
                }
            }
            catch { }
        }
        if (!string.IsNullOrWhiteSpace(stderr)) return stderr.Trim();
        if (!string.IsNullOrWhiteSpace(trimmed)) return trimmed;
        return $"Onboarding command exited with code {exitCode}.";
    }

    private static void TryKillTree(Process p)
    {
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { }
    }
}
