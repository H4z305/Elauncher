using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace EmilyLauncher.Modules.Scanner.Sources;

internal sealed partial class RegistryUninstallSource : IProgramSource
{
    public string Id => "registry";

    private static readonly string[] UninstallRoots =
    {
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
    };

    private static readonly string[] SkipExePrefixes =
    {
        "unins", "uninstall", "setup", "install", "update", "updater", "crashpad", "vcredist",
    };

    [GeneratedRegex(@"^(KB\d+|Update for |Security Update |Hotfix for )", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UpdateNameRegex();

    public Task<IReadOnlyList<ProgramRecord>> ScanAsync(CancellationToken ct)
    {
        return Task.Run<IReadOnlyList<ProgramRecord>>(() =>
        {
            var list = new List<ProgramRecord>();
            ScanHive(Registry.LocalMachine, UninstallRoots[0], list, ct);
            ScanHive(Registry.LocalMachine, UninstallRoots[1], list, ct);
            ScanHive(Registry.CurrentUser, UninstallRoots[0], list, ct);
            return list;
        }, ct);
    }

    private static void ScanHive(RegistryKey hive, string subKeyPath, List<ProgramRecord> list, CancellationToken ct)
    {
        try
        {
            using var root = hive.OpenSubKey(subKeyPath, writable: false);
            if (root is null) return;

            foreach (var name in root.GetSubKeyNames())
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var sub = root.OpenSubKey(name, writable: false);
                    if (sub is null) continue;

                    if (sub.GetValue("SystemComponent") is int sysComp && sysComp == 1) continue;
                    if (!string.IsNullOrWhiteSpace(sub.GetValue("ParentKeyName") as string)) continue;

                    var releaseType = sub.GetValue("ReleaseType") as string ?? "";
                    if (releaseType.Contains("Update", StringComparison.OrdinalIgnoreCase) ||
                        releaseType.Contains("Hotfix", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var displayName = (sub.GetValue("DisplayName") as string ?? "").Trim();
                    if (string.IsNullOrWhiteSpace(displayName)) continue;
                    if (UpdateNameRegex().IsMatch(displayName)) continue;

                    var publisher = (sub.GetValue("Publisher") as string ?? "").Trim();
                    var displayIcon = sub.GetValue("DisplayIcon") as string ?? "";
                    var installLocation = sub.GetValue("InstallLocation") as string ?? "";

                    var exe = ResolveExe(displayName, displayIcon, installLocation);
                    if (string.IsNullOrWhiteSpace(exe)) continue;

                    list.Add(new ProgramRecord(
                        Key: "",
                        Name: displayName,
                        Publisher: publisher,
                        Exe: exe,
                        Args: "",
                        Kind: "app",
                        Sources: ["registry"],
                        WingetId: null,
                        Aumid: null,
                        SuggestedCat: "Apps",
                        Tags: []));
                }
                catch { }
            }
        }
        catch { }
    }

    internal static string ResolveExe(string displayName, string displayIcon, string installLocation)
    {
        var iconExe = CleanExePath(displayIcon);
        if (!string.IsNullOrEmpty(iconExe) && File.Exists(iconExe) && !IsUninstallerOrNoise(iconExe))
            return iconExe;

        var dir = CleanDirPath(installLocation);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return "";

        try
        {
            var exes = Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly)
                .Where(f => !IsUninstallerOrNoise(f))
                .ToList();
            if (exes.Count == 0) return "";
            if (exes.Count == 1) return exes[0];

            var normName = ProgramScanner.NormalizeName(displayName);
            var exact = exes.FirstOrDefault(f =>
                ProgramScanner.NormalizeName(Path.GetFileNameWithoutExtension(f)) == normName);
            if (exact is not null) return exact;

            var prefix = exes.FirstOrDefault(f =>
            {
                var stem = ProgramScanner.NormalizeName(Path.GetFileNameWithoutExtension(f));
                return stem.Length >= 3 && (normName.Contains(stem, StringComparison.Ordinal) || stem.Contains(normName, StringComparison.Ordinal));
            });
            return prefix ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static string CleanExePath(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var s = raw.Trim();
        if (s.StartsWith('"'))
        {
            int end = s.IndexOf('"', 1);
            if (end > 1) s = s[1..end];
        }
        else
        {
            int comma = s.LastIndexOf(',');
            if (comma > 0 && int.TryParse(s[(comma + 1)..].Trim(), out _))
                s = s[..comma];
        }
        s = Catalog.Expand(s).Trim().Trim('"');
        return s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s : "";
    }

    private static string CleanDirPath(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        return Catalog.Expand(raw).Trim().Trim('"');
    }

    private static bool IsUninstallerOrNoise(string exePath)
    {
        var stem = Path.GetFileNameWithoutExtension(exePath).ToLowerInvariant();
        return SkipExePrefixes.Any(p => stem.StartsWith(p, StringComparison.Ordinal));
    }
}
