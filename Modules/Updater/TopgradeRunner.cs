using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace EmilyLauncher.Modules.Updater;

internal static class TopgradeRunner
{
    public static bool Detected => Catalog.OnPath("topgrade") is not null;

    public static string? FindConfigPath()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "topgrade.toml"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "topgrade.toml"),
        };
        foreach (var c in candidates)
            if (File.Exists(c)) return c;
        return null;
    }

    public static async Task<(bool Ok, string Output)> DryRunAsync(CancellationToken ct)
    {
        var exe = Catalog.OnPath("topgrade");
        if (string.IsNullOrWhiteSpace(exe))
            return (false, "topgrade is not installed on PATH.");

        try
        {
            var (code, stdout, stderr) = await UpdaterExec.RunCaptureAsync(
                exe,
                new[] { "--dry-run", "--no-self-update" },
                ct,
                TimeSpan.FromSeconds(90)).ConfigureAwait(false);

            var combined = string.IsNullOrWhiteSpace(stderr) ? stdout : $"{stdout}\n{stderr}";
            return (code == 0, combined.Trim());
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public static (bool Ok, string Message) LaunchInTerminal()
    {
        var exe = Catalog.OnPath("topgrade");
        if (string.IsNullOrWhiteSpace(exe))
            return (false, "topgrade is not installed on PATH.");

        try
        {
            var wt = Catalog.OnPath("wt");
            if (!string.IsNullOrWhiteSpace(wt))
            {
                var psi = new ProcessStartInfo(wt) { UseShellExecute = true };
                psi.ArgumentList.Add(exe);
                Process.Start(psi)?.Dispose();
                return (true, "Launched topgrade in Windows Terminal.");
            }

            var ps = Catalog.OnPath("pwsh") ?? Catalog.OnPath("powershell") ?? "powershell.exe";
            var p2 = new ProcessStartInfo(ps) { UseShellExecute = true };
            p2.ArgumentList.Add("-NoExit");
            p2.ArgumentList.Add("-Command");
            p2.ArgumentList.Add($"& '{exe.Replace("'", "''")}'");
            Process.Start(p2)?.Dispose();
            return (true, "Launched topgrade in PowerShell.");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}
