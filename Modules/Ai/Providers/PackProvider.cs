using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Ai.Providers;

internal sealed class PackProvider : IAskProvider
{
    public string Id => Provider.Id;
    public string Name => Provider.Name;
    public string Kind => "pack";
    public PackAskProvider Provider { get; }
    public IReadOnlyDictionary<string, string> Vars { get; }

    public PackProvider(PackAskProvider provider, IReadOnlyDictionary<string, string> vars)
    {
        Provider = provider;
        Vars = vars;
    }

    public async Task<string> AskAsync(string prompt, Action<string>? chunk, CancellationToken ct)
    {
        var (text, err) = await ExecuteAsync(prompt, ct).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(err) && string.IsNullOrEmpty(text))
            throw new InvalidOperationException(err);
        if (!string.IsNullOrEmpty(text))
            chunk?.Invoke(text);
        return text;
    }

    public async Task<(string Text, string Error)> ExecuteAsync(string question, CancellationToken ct)
    {
        if (Provider.Run.Count == 0)
            return ("", $"Provider '{Provider.Name}' has no run command.");

        var exe = ResolveExecutable(PackLoader.Expand(Provider.Run[0], Vars));
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = string.IsNullOrWhiteSpace(Provider.Cwd)
                ? CliProvider.ResolveWorkingDirectory(null)
                : PackLoader.Expand(Provider.Cwd, Vars),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
        };
        for (int i = 1; i < Provider.Run.Count; i++)
            psi.ArgumentList.Add(PackLoader.Expand(Provider.Run[i], Vars));

        Process? process = null;
        try
        {
            process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start provider process.");
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(TimeSpan.FromSeconds(Provider.TimeoutSec > 0 ? Provider.TimeoutSec : 225));
            var outT = process.StandardOutput.ReadToEndAsync(linked.Token);
            var errT = process.StandardError.ReadToEndAsync(linked.Token);

            var payload = string.Equals(Provider.Stdin, "json-prompt", StringComparison.OrdinalIgnoreCase)
                ? JsonSerializer.Serialize(new { prompt = question, source = "launcher" })
                : question;
            await process.StandardInput.WriteAsync(payload).ConfigureAwait(false);
            process.StandardInput.Close();
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);

            var output = (await outT.ConfigureAwait(false)).Trim();
            var stderr = (await errT.ConfigureAwait(false)).Trim();
            if (Provider.Result.StartsWith("json:", StringComparison.OrdinalIgnoreCase))
            {
                var field = Provider.Result[5..];
                using var doc = JsonDocument.Parse(output);
                var root = doc.RootElement;
                var text = root.TryGetProperty(field, out var f) ? f.GetString() ?? "" : "";
                bool isErr = root.TryGetProperty("is_error", out var ie) && ie.ValueKind == JsonValueKind.True;
                return isErr ? ("", text) : (text, process.ExitCode != 0 && text.Length == 0 ? stderr : "");
            }

            return process.ExitCode == 0 ? (output, "") : ("", stderr.Length > 0 ? stderr : output);
        }
        catch (OperationCanceledException)
        {
            return ("", ct.IsCancellationRequested ? "Cancelled." : $"Timed out waiting for {Provider.Name}.");
        }
        catch (Exception ex)
        {
            return ("", ex.Message);
        }
        finally
        {
            if (process is not null)
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
                process.Dispose();
            }
        }
    }

    public static (bool Ok, string Error) ContinueInTerminal(
        PackAskProvider provider, IReadOnlyDictionary<string, string> vars, string question)
    {
        if (provider.Terminal.Count == 0)
            return (false, $"'{provider.Name}' does not define a terminal handoff.");

        try
        {
            var exe = ResolveExecutable(PackLoader.Expand(provider.Terminal[0], vars));
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                WorkingDirectory = string.IsNullOrWhiteSpace(provider.Cwd)
                    ? CliProvider.ResolveWorkingDirectory(null)
                    : PackLoader.Expand(provider.Cwd, vars),
            };
            for (int i = 1; i < provider.Terminal.Count; i++)
                psi.ArgumentList.Add(PackLoader.Expand(provider.Terminal[i], vars));
            if (!string.IsNullOrWhiteSpace(question))
                psi.ArgumentList.Add(question);
            Process.Start(psi)?.Dispose();
            return (true, "");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static string ResolveExecutable(string name)
    {
        if (Path.IsPathRooted(name) || File.Exists(name)) return name;
        return Catalog.OnPath(name) ?? name;
    }
}
