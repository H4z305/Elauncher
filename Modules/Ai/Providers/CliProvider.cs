using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Ai.Providers;

internal sealed record CliAdapterSpec(
    string Id,
    string DisplayName,
    string[] HelpArgs,
    string[] RequiredHelpTokens,
    string[] ReadOnlyArgs,
    bool SupportsReadOnly);

internal sealed class CliProvider : IAskProvider
{
    public static readonly IReadOnlyDictionary<string, CliAdapterSpec> Specs =
        new Dictionary<string, CliAdapterSpec>(StringComparer.OrdinalIgnoreCase)
        {
            ["claude"] = new("claude", "Claude Code", ["--help"], ["--print", "--permission-mode", "--tools"], ["--print", "--permission-mode", "plan", "--tools", ""], true),
            ["codex"] = new("codex", "Codex CLI", ["exec", "--help"], ["--sandbox", "read-only", "--ephemeral"], ["exec", "--sandbox", "read-only", "--ephemeral", "-"], true),
            ["gemini"] = new("gemini", "Gemini CLI", ["--help"], ["--approval-mode", "plan", "--prompt"], ["--approval-mode", "plan", "-p", ""], true),
            ["agy"] = new("agy", "Antigravity CLI", ["--help"], ["--print", "--mode", "plan"], ["--print", "--mode", "plan"], true),
            ["orca"] = new("orca", "Orca CLI", ["--help"], Array.Empty<string>(), Array.Empty<string>(), false),
            ["copilot"] = new("copilot", "GitHub Copilot CLI", ["--help"], Array.Empty<string>(), Array.Empty<string>(), false),
            ["opencode"] = new("opencode", "OpenCode", ["--help"], Array.Empty<string>(), Array.Empty<string>(), false),
            ["aider"] = new("aider", "Aider", ["--help"], Array.Empty<string>(), Array.Empty<string>(), false),
            ["ollama"] = new("ollama", "Ollama CLI", ["--help"], Array.Empty<string>(), Array.Empty<string>(), false),
        };

    private readonly string _executablePath;
    private readonly Func<string?> _workspaceRoot;
    private readonly Func<string, string[], CancellationToken, Task<string>> _helpProbe;
    private readonly Func<string, string[], string, string, CancellationToken, Task<string>> _execRunner;

    public string Id { get; }
    public string Name { get; }
    public string Kind => "cli";
    public CliAdapterSpec? Spec { get; }

    public CliProvider(
        string id,
        string executablePath,
        Func<string?> workspaceRoot,
        CliAdapterSpec? specOverride = null,
        Func<string, string[], CancellationToken, Task<string>>? helpProbe = null,
        Func<string, string[], string, string, CancellationToken, Task<string>>? execRunner = null)
    {
        Id = id;
        Spec = specOverride ?? (Specs.TryGetValue(id, out var s) ? s : null);
        Name = Spec?.DisplayName ?? id;
        _executablePath = executablePath;
        _workspaceRoot = workspaceRoot;
        _helpProbe = helpProbe ?? DefaultRunHelpAsync;
        _execRunner = execRunner ?? DefaultRunAskAsync;
    }

    public async Task<(bool Ok, string Reason)> VerifyReadOnlyAsync(CancellationToken ct = default)
    {
        if (Spec is null || !Spec.SupportsReadOnly || Spec.RequiredHelpTokens.Length == 0 || Spec.ReadOnlyArgs.Length == 0)
            return (false, $"'{Id}' has no verified read-only mode.");

        if (string.IsNullOrWhiteSpace(_executablePath))
            return (false, $"'{Id}' executable was not resolved.");

        string helpText;
        try
        {
            helpText = await _helpProbe(_executablePath, Spec.HelpArgs, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return (false, $"Couldn't verify read-only flags for '{Id}': {ex.Message}");
        }

        if (string.IsNullOrWhiteSpace(helpText))
            return (false, $"'{Id} {string.Join(" ", Spec.HelpArgs)}' returned empty help output; refusing to run.");

        var missing = Spec.RequiredHelpTokens
            .Where(tok => !helpText.Contains(tok, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (missing.Count > 0)
            return (false, $"Refused to run '{Id}': required read-only flag(s) missing from --help ({string.Join(", ", missing)}).");

        return (true, "");
    }

    public async Task<string> AskAsync(string prompt, Action<string>? chunk, CancellationToken ct)
    {
        var (ok, reason) = await VerifyReadOnlyAsync(ct).ConfigureAwait(false);
        if (!ok)
            throw new InvalidOperationException(reason);

        var cwd = ResolveWorkingDirectory(_workspaceRoot());
        var output = await _execRunner(_executablePath, Spec!.ReadOnlyArgs, cwd, prompt, ct).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(output))
            chunk?.Invoke(output);
        return output;
    }

    public static string ResolveWorkingDirectory(string? configuredRoot)
    {
        if (!string.IsNullOrWhiteSpace(configuredRoot))
        {
            try
            {
                var full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(configuredRoot.Trim()));
                if (Directory.Exists(full)) return full;
            }
            catch { }
        }

        var dataDir = Paths.DataDir;
        try
        {
            Directory.CreateDirectory(dataDir);
            return dataDir;
        }
        catch
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }
    }

    public static async Task<string> CheckVersionAsync(string executablePath, CancellationToken ct = default)
    {
        var text = await DefaultRunHelpAsync(executablePath, ["--version"], ct).ConfigureAwait(false);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length > 0) return line.Length > 80 ? line[..80] : line;
        }
        return "";
    }

    private static async Task<string> DefaultRunHelpAsync(string exe, string[] args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = ResolveWorkingDirectory(null),
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start CLI process.");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(5));
        var outTask = proc.StandardOutput.ReadToEndAsync(cts.Token);
        var errTask = proc.StandardError.ReadToEndAsync(cts.Token);
        try
        {
            await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        var stdout = (await outTask.ConfigureAwait(false)).Trim();
        var stderr = (await errTask.ConfigureAwait(false)).Trim();
        return string.IsNullOrEmpty(stdout) ? stderr : stdout + (stderr.Length > 0 ? "\n" + stderr : "");
    }

    private static async Task<string> DefaultRunAskAsync(string exe, string[] args, string cwd, string prompt, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = cwd,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start CLI process.");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(2));
        var outTask = proc.StandardOutput.ReadToEndAsync(cts.Token);
        var errTask = proc.StandardError.ReadToEndAsync(cts.Token);

        await proc.StandardInput.WriteAsync(prompt.AsMemory(), cts.Token).ConfigureAwait(false);
        proc.StandardInput.Close();

        try
        {
            await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        var stdout = (await outTask.ConfigureAwait(false)).Trim();
        var stderr = (await errTask.ConfigureAwait(false)).Trim();
        if (proc.ExitCode != 0 && stdout.Length == 0)
            throw new InvalidOperationException(stderr.Length > 0 ? stderr : $"CLI exited with code {proc.ExitCode}.");

        return stdout;
    }
}
