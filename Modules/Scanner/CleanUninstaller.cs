using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using EmilyLauncher.Core;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace EmilyLauncher.Modules.Scanner;

public sealed record StartupEntryInfo(
    string Id,
    string Name,
    string Command,
    string Location,
    string Hive,
    string ValueNameOrFile);

public sealed record UninstallTargetInfo(
    string DisplayName,
    string Publisher,
    string Version,
    string InstallLocation,
    string ExePath,
    string UninstallCommand,
    string QuietUninstallCommand,
    string RegistryHive,
    string RegistryKeyPath,
    bool NeedsAdmin,
    bool FoundInRegistry,
    string WingetId = "",
    string PackageFullName = "",
    string AppKind = "win32")
{
    public bool HasUninstallCommand =>
        !string.IsNullOrWhiteSpace(UninstallCommand) ||
        !string.IsNullOrWhiteSpace(QuietUninstallCommand) ||
        (AppKind == "appx" && !string.IsNullOrWhiteSpace(PackageFullName)) ||
        (AppKind == "winget" && Elevated.IsValidId(WingetId));
}

public sealed record ResidueItem(
    string Id,
    string Kind,
    string Label,
    string Path,
    long SizeBytes,
    bool CheckedByDefault,
    bool RequiresAdmin = false);

public sealed record CleanOutcomeItem(
    string Id,
    string Kind,
    string Path,
    bool Ok,
    string Message);

internal sealed record CleanManifestItem(
    string Id,
    string Kind,
    string Label,
    string Path);

internal sealed record CleanManifest(
    string AppName,
    IReadOnlyList<CleanManifestItem> Items);

internal static partial class CleanUninstaller
{
    private static readonly JsonSerializerOptions CleanJsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    [GeneratedRegex(@"^[A-Za-z0-9.\-_]{3,160}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafePackageFullNameRegex();

    [GeneratedRegex(@"(?<=\s|^)/I(?=\s*\{)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MsiInstallFlagRegex();

    [GeneratedRegex(@"(?:^|\s)/q[nrbpf+-]*(?:\s|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MsiQuietFlagRegex();

    private static readonly string[] UninstallSubKeys =
    {
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
    };

    private static readonly string[] RunSubKeys =
    {
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run",
    };

    private static readonly HashSet<string> AllowedRunSubKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce",
    };

    private static readonly HashSet<string> ReservedRegistryRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Classes", "Policies", "Clients", "RegisteredApplications",
        "Wow6432Node", "Windows", "CurrentVersion", "ODBC",
    };

    private static readonly HashSet<string> GenericHostExes = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "conhost.exe",
        "msiexec.exe", "rundll32.exe", "wscript.exe", "cscript.exe", "javaw.exe", "java.exe",
    };

    private static readonly HashSet<string> GenericTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "app", "apps", "client", "desktop", "launcher", "setup", "installer", "uninstaller",
        "update", "updater", "helper", "service", "tool", "tools", "utility", "utilities",
        "microsoft", "windows", "google", "adobe", "intel", "nvidia", "program", "files",
        "software", "system", "bin", "core", "common", "x64", "x86", "64bit", "32bit",
    };

    public static bool IsValidPackageFullName(string? fullName) =>
        !string.IsNullOrWhiteSpace(fullName) && SafePackageFullNameRegex().IsMatch(fullName);

    public static string? DetectRevoPath()
    {
        foreach (var cand in new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"VS Revo Group\Revo Uninstaller\RevoUnin.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"VS Revo Group\Revo Uninstaller\RevoUnin.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"VS Revo Group\Revo Uninstaller Pro\RevoUninPro.exe"),
        })
        {
            if (File.Exists(cand)) return cand;
        }
        return null;
    }

    public static UninstallTargetInfo InspectTarget(
        string name,
        string exePath,
        string publisherHint = "",
        string wingetId = "",
        string aumid = "",
        string appKindHint = "")
    {
        var expandedExe = ExpandClean(exePath);
        var exeDir = (!string.IsNullOrWhiteSpace(expandedExe) && File.Exists(expandedExe))
            ? (Path.GetDirectoryName(expandedExe) ?? "")
            : "";
        var validWingetId = Elevated.IsValidId(wingetId.Trim()) ? wingetId.Trim() : "";

        var resolvedAumid = aumid.Trim();
        if (string.IsNullOrWhiteSpace(resolvedAumid) &&
            expandedExe.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase))
        {
            resolvedAumid = expandedExe[@"shell:AppsFolder\".Length..].Trim();
        }

        bool explicitAppx = !string.IsNullOrWhiteSpace(resolvedAumid) ||
            expandedExe.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase) ||
            expandedExe.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) ||
            appKindHint.Equals("store", StringComparison.OrdinalIgnoreCase) ||
            appKindHint.Equals("appx", StringComparison.OrdinalIgnoreCase);

        if (explicitAppx)
        {
            var appx = TryInspectAppx(name, expandedExe, publisherHint, resolvedAumid, validWingetId, allowNameMatch: true);
            if (appx is not null) return appx;

            if (!string.IsNullOrWhiteSpace(resolvedAumid) ||
                expandedExe.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase))
            {
                return new UninstallTargetInfo(
                    DisplayName: name,
                    Publisher: publisherHint,
                    Version: "",
                    InstallLocation: "",
                    ExePath: expandedExe,
                    UninstallCommand: "",
                    QuietUninstallCommand: "",
                    RegistryHive: "",
                    RegistryKeyPath: "",
                    NeedsAdmin: false,
                    FoundInRegistry: false,
                    WingetId: validWingetId,
                    PackageFullName: "",
                    AppKind: "appx");
            }
        }

        UninstallTargetInfo? best = null;
        int bestScore = 0;

        foreach (var (hive, hiveName) in new[] { (Registry.CurrentUser, "HKCU"), (Registry.LocalMachine, "HKLM") })
        {
            foreach (var subPath in UninstallSubKeys)
            {
                try
                {
                    using var root = hive.OpenSubKey(subPath, writable: false);
                    if (root is null) continue;
                    foreach (var keyName in root.GetSubKeyNames())
                    {
                        try
                        {
                            using var sub = root.OpenSubKey(keyName, writable: false);
                            if (sub is null) continue;
                            var dn = (sub.GetValue("DisplayName") as string ?? "").Trim();
                            if (string.IsNullOrWhiteSpace(dn)) continue;

                            var loc = ExpandClean(sub.GetValue("InstallLocation") as string ?? "");
                            var icon = CleanExeFromIcon(sub.GetValue("DisplayIcon") as string ?? "");
                            var uninst = (sub.GetValue("UninstallString") as string ?? "").Trim();
                            var quiet = (sub.GetValue("QuietUninstallString") as string ?? "").Trim();
                            var pub = (sub.GetValue("Publisher") as string ?? "").Trim();
                            var ver = (sub.GetValue("DisplayVersion") as string ?? "").Trim();

                            int score = ScoreMatch(name, expandedExe, exeDir, publisherHint, dn, loc, icon, uninst, pub);
                            if (score > bestScore)
                            {
                                bestScore = score;
                                best = new UninstallTargetInfo(
                                    DisplayName: dn,
                                    Publisher: pub,
                                    Version: ver,
                                    InstallLocation: !string.IsNullOrWhiteSpace(loc) ? loc : (!string.IsNullOrWhiteSpace(icon) ? (Path.GetDirectoryName(icon) ?? "") : exeDir),
                                    ExePath: !string.IsNullOrWhiteSpace(expandedExe) ? expandedExe : icon,
                                    UninstallCommand: uninst,
                                    QuietUninstallCommand: quiet,
                                    RegistryHive: hiveName,
                                    RegistryKeyPath: $@"{subPath}\{keyName}",
                                    NeedsAdmin: hiveName == "HKLM",
                                    FoundInRegistry: true,
                                    WingetId: validWingetId,
                                    PackageFullName: "",
                                    AppKind: "win32");
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }

        if (best is not null && bestScore >= 40)
        {
            if (string.IsNullOrWhiteSpace(best.UninstallCommand) && string.IsNullOrWhiteSpace(best.QuietUninstallCommand))
            {
                var local = FindLocalUninstallerExe(best.InstallLocation);
                if (!string.IsNullOrWhiteSpace(local))
                    return best with { UninstallCommand = $"\"{local}\"" };
                if (!string.IsNullOrWhiteSpace(validWingetId))
                {
                    return best with
                    {
                        UninstallCommand = $"winget uninstall --id {validWingetId} -e",
                        AppKind = "winget",
                    };
                }
            }
            return best;
        }

        var fallbackLoc = InferAppFolder(name, exeDir);
        var localUnins = FindLocalUninstallerExe(fallbackLoc);
        bool needsAdminFolder = RequiresAdminToDelete(fallbackLoc);

        if (!string.IsNullOrWhiteSpace(localUnins))
        {
            return new UninstallTargetInfo(
                DisplayName: name,
                Publisher: publisherHint,
                Version: "",
                InstallLocation: fallbackLoc,
                ExePath: expandedExe,
                UninstallCommand: $"\"{localUnins}\"",
                QuietUninstallCommand: "",
                RegistryHive: "",
                RegistryKeyPath: "",
                NeedsAdmin: needsAdminFolder,
                FoundInRegistry: false,
                WingetId: validWingetId,
                PackageFullName: "",
                AppKind: "win32");
        }

        if (!explicitAppx && string.IsNullOrWhiteSpace(expandedExe) &&
            (string.IsNullOrWhiteSpace(validWingetId) || validWingetId.StartsWith("MSIX\\", StringComparison.OrdinalIgnoreCase)))
        {
            var appxByName = TryInspectAppx(name, expandedExe, publisherHint, "", validWingetId, allowNameMatch: true);
            if (appxByName is not null) return appxByName;
        }

        if (!string.IsNullOrWhiteSpace(validWingetId))
        {
            return new UninstallTargetInfo(
                DisplayName: name,
                Publisher: publisherHint,
                Version: "",
                InstallLocation: fallbackLoc,
                ExePath: expandedExe,
                UninstallCommand: $"winget uninstall --id {validWingetId} -e",
                QuietUninstallCommand: "",
                RegistryHive: "",
                RegistryKeyPath: "",
                NeedsAdmin: needsAdminFolder,
                FoundInRegistry: false,
                WingetId: validWingetId,
                PackageFullName: "",
                AppKind: "winget");
        }

        return new UninstallTargetInfo(
            DisplayName: name,
            Publisher: publisherHint,
            Version: "",
            InstallLocation: fallbackLoc,
            ExePath: expandedExe,
            UninstallCommand: "",
            QuietUninstallCommand: "",
            RegistryHive: "",
            RegistryKeyPath: "",
            NeedsAdmin: needsAdminFolder,
            FoundInRegistry: false,
            WingetId: "",
            PackageFullName: "",
            AppKind: "portable");
    }

    private static UninstallTargetInfo? TryInspectAppx(
        string name,
        string expandedExe,
        string publisherHint,
        string aumid,
        string validWingetId,
        bool allowNameMatch)
    {
        try
        {
            var familyFromAumid = !string.IsNullOrWhiteSpace(aumid) ? aumid.Split('!', 2)[0].Trim() : "";
            var fullFromWindowsApps = ExtractPackageFullNameFromPath(expandedExe);
            var normTarget = ProgramScanner.NormalizeName(ProgramScanner.StripVersionSuffix(name));

            var pm = new PackageManager();
            foreach (var pkg in pm.FindPackagesForUser(""))
            {
                try
                {
                    if (pkg.IsFramework || pkg.IsResourcePackage || pkg.IsStub) continue;
                    var id = pkg.Id;
                    if (id is null) continue;

                    var fullName = id.FullName ?? "";
                    var familyName = id.FamilyName ?? "";
                    var pkgName = id.Name ?? "";

                    bool matched = false;
                    if (!string.IsNullOrWhiteSpace(familyFromAumid) &&
                        familyName.Equals(familyFromAumid, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = true;
                    }
                    else if (!string.IsNullOrWhiteSpace(fullFromWindowsApps) &&
                             fullName.Equals(fullFromWindowsApps, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = true;
                    }
                    else if (allowNameMatch && normTarget.Length >= 4 && !GenericTokens.Contains(normTarget))
                    {
                        var pkgDisplay = "";
                        try { pkgDisplay = pkg.DisplayName ?? ""; } catch { }
                        var normDisplay = ProgramScanner.NormalizeName(ProgramScanner.StripVersionSuffix(pkgDisplay));
                        var normPkgName = ProgramScanner.NormalizeName(pkgName);
                        if ((!string.IsNullOrEmpty(normDisplay) && normDisplay == normTarget) ||
                            (!string.IsNullOrEmpty(normPkgName) && normPkgName == normTarget))
                        {
                            matched = true;
                        }
                    }

                    if (!matched) continue;

                    var display = "";
                    try { display = pkg.DisplayName ?? ""; } catch { }
                    var publisher = "";
                    try { publisher = pkg.PublisherDisplayName ?? ""; } catch { }
                    var installLoc = "";
                    try { installLoc = pkg.InstalledPath ?? ""; } catch { }

                    var v = id.Version;
                    var ver = $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}";
                    var exe = !string.IsNullOrWhiteSpace(expandedExe)
                        ? expandedExe
                        : (!string.IsNullOrWhiteSpace(aumid) ? $@"shell:AppsFolder\{aumid}" : "");

                    var uninstCmd = IsValidPackageFullName(fullName)
                        ? $"powershell.exe -NoProfile -NonInteractive -Command \"Remove-AppxPackage -Package '{fullName}'\""
                        : "";

                    return new UninstallTargetInfo(
                        DisplayName: !string.IsNullOrWhiteSpace(name) ? name : (!string.IsNullOrWhiteSpace(display) ? display : pkgName),
                        Publisher: !string.IsNullOrWhiteSpace(publisher) ? publisher : publisherHint,
                        Version: ver,
                        InstallLocation: installLoc,
                        ExePath: exe,
                        UninstallCommand: uninstCmd,
                        QuietUninstallCommand: "",
                        RegistryHive: "",
                        RegistryKeyPath: "",
                        NeedsAdmin: false,
                        FoundInRegistry: false,
                        WingetId: validWingetId,
                        PackageFullName: fullName,
                        AppKind: "appx");
                }
                catch { }
            }
        }
        catch { }

        return null;
    }

    private static string ExtractPackageFullNameFromPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        const string marker = @"\WindowsApps\";
        int idx = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return "";
        var rest = path[(idx + marker.Length)..];
        int slash = rest.IndexOf('\\');
        return (slash > 0 ? rest[..slash] : rest).Trim();
    }

    public static IReadOnlyList<StartupEntryInfo> FindStartupEntries(UninstallTargetInfo target) =>
        ScanAllStartupEntries()
            .Where(s => MatchesStartup(s, target))
            .ToList();

    public static IReadOnlyList<StartupEntryInfo> ScanAllStartupEntries()
    {
        var list = new List<StartupEntryInfo>();

        foreach (var (hive, hiveName) in new[] { (Registry.CurrentUser, "HKCU"), (Registry.LocalMachine, "HKLM") })
        {
            foreach (var subPath in RunSubKeys)
            {
                try
                {
                    using var key = hive.OpenSubKey(subPath, writable: false);
                    if (key is null) continue;
                    foreach (var valName in key.GetValueNames())
                    {
                        var cmd = key.GetValue(valName)?.ToString() ?? "";
                        if (string.IsNullOrWhiteSpace(cmd)) continue;
                        list.Add(new StartupEntryInfo(
                            Id: $"reg:{hiveName}:{subPath}:{valName}",
                            Name: valName,
                            Command: cmd,
                            Location: $@"{hiveName}\{subPath}",
                            Hive: hiveName,
                            ValueNameOrFile: valName));
                    }
                }
                catch { }
            }
        }

        foreach (var dir in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
        })
        {
            try
            {
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
                foreach (var file in Directory.EnumerateFiles(dir, "*.*"))
                {
                    var ext = Path.GetExtension(file);
                    if (ext.Equals(".ini", StringComparison.OrdinalIgnoreCase)) continue;
                    string cmd = file;
                    if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                    {
                        var resolved = Catalog.ResolveShortcut(file);
                        if (!string.IsNullOrWhiteSpace(resolved.Target))
                            cmd = string.IsNullOrWhiteSpace(resolved.Args) ? resolved.Target : $"{resolved.Target} {resolved.Args}";
                    }
                    list.Add(new StartupEntryInfo(
                        Id: $"file:{file}",
                        Name: Path.GetFileNameWithoutExtension(file),
                        Command: cmd,
                        Location: dir,
                        Hive: dir.Contains("ProgramData", StringComparison.OrdinalIgnoreCase) ? "HKLM" : "HKCU",
                        ValueNameOrFile: file));
                }
            }
            catch { }
        }

        return list;
    }

    public static async Task<(bool Ok, int ExitCode, bool HasUninstallCommand, string Message)> RunOfficialUninstallerAsync(
        UninstallTargetInfo target,
        bool preferQuiet,
        CancellationToken ct)
    {
        if (target.AppKind.Equals("appx", StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrWhiteSpace(target.PackageFullName))
        {
            if (!IsValidPackageFullName(target.PackageFullName))
                return (false, -1, false, "Invalid AppX package full name.");

            var ps = Catalog.OnPath("powershell.exe") ?? Catalog.OnPath("powershell") ?? "powershell.exe";
            var psiAppx = new ProcessStartInfo(ps)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psiAppx.ArgumentList.Add("-NoProfile");
            psiAppx.ArgumentList.Add("-NonInteractive");
            psiAppx.ArgumentList.Add("-Command");
            psiAppx.ArgumentList.Add($"try {{ Remove-AppxPackage -Package '{target.PackageFullName}' -ErrorAction Stop }} catch {{ Write-Error $_; exit 1 }}");

            return await RunCapturedUninstallerAsync(psiAppx, "AppX package removed. Scanning for leftovers...", "AppX removal", ct)
                .ConfigureAwait(false);
        }

        if (target.AppKind.Equals("winget", StringComparison.OrdinalIgnoreCase) &&
            Elevated.IsValidId(target.WingetId))
        {
            var winget = Catalog.OnPath("winget");
            if (string.IsNullOrWhiteSpace(winget))
                return (false, -1, true, "WinGet (winget.exe) was not found on PATH.");

            var psiWg = new ProcessStartInfo(winget)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psiWg.ArgumentList.Add("uninstall");
            psiWg.ArgumentList.Add("--id");
            psiWg.ArgumentList.Add(target.WingetId);
            psiWg.ArgumentList.Add("-e");
            if (preferQuiet)
            {
                psiWg.ArgumentList.Add("--silent");
                psiWg.ArgumentList.Add("--accept-source-agreements");
                psiWg.ArgumentList.Add("--disable-interactivity");
            }

            return await RunCapturedUninstallerAsync(psiWg, "WinGet uninstaller finished. Scanning for leftovers...", "WinGet uninstaller", ct)
                .ConfigureAwait(false);
        }

        var raw = preferQuiet && !string.IsNullOrWhiteSpace(target.QuietUninstallCommand)
            ? target.QuietUninstallCommand
            : target.UninstallCommand;

        if (string.IsNullOrWhiteSpace(raw))
            return (false, -1, false, "No built-in uninstaller command registered for this app — use Scan residues.");

        var (exe, args) = ParseCommandLine(raw);
        if (string.IsNullOrWhiteSpace(exe))
            return (false, -1, false, "Could not parse uninstaller command.");

        var exeName = Path.GetFileName(exe);
        if (exeName.Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("msiexec", StringComparison.OrdinalIgnoreCase))
        {
            args = NormalizeMsiUninstallArgs(args, preferQuiet);
        }
        else if (IsInnoUninstallerExe(exe))
        {
            args = NormalizeInnoUninstallArgs(args, preferQuiet);
        }

        bool needAdmin = target.NeedsAdmin ||
            exe.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase) ||
            exe.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), StringComparison.OrdinalIgnoreCase);

        var psi = new ProcessStartInfo(exe)
        {
            Arguments = args,
            UseShellExecute = true,
            Verb = needAdmin ? "runas" : "",
        };

        try
        {
            using var proc = Process.Start(psi);
            if (proc is null)
                return (false, -1, true, "Failed to start uninstaller.");

            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            RestartGuard.TryAbortPendingShutdownWithFallback();
            bool ok = proc.ExitCode is 0 or 3010 or 1641;
            return (ok, proc.ExitCode, true, ok
                ? "Uninstaller finished. Scanning for leftovers..."
                : $"Uninstaller exited with code {proc.ExitCode}. You can still scan & clean residues.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return (false, 1223, true, "UAC elevation was cancelled.");
        }
        catch (Exception ex)
        {
            return (false, -1, true, ex.Message);
        }
    }

    private static async Task<(bool Ok, int ExitCode, bool HasUninstallCommand, string Message)> RunCapturedUninstallerAsync(
        ProcessStartInfo psi,
        string successMessage,
        string toolLabel,
        CancellationToken ct)
    {
        try
        {
            using var proc = Process.Start(psi);
            if (proc is null)
                return (false, -1, true, $"Failed to start {toolLabel}.");

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
            var stderrTask = proc.StandardError.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);

            RestartGuard.TryAbortPendingShutdownWithFallback();
            bool ok = proc.ExitCode is 0 or 3010 or 1641;
            if (ok)
                return (true, proc.ExitCode, true, successMessage);

            var detail = !string.IsNullOrWhiteSpace(stderr) ? stderr.Trim() : stdout.Trim();
            if (detail.Length > 260) detail = detail[..260] + "...";
            var msg = string.IsNullOrWhiteSpace(detail)
                ? $"{toolLabel} exited with code {proc.ExitCode}. You can still scan & clean residues."
                : $"{toolLabel} failed ({proc.ExitCode}): {detail}";
            return (false, proc.ExitCode, true, msg);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return (false, 1223, true, "UAC elevation was cancelled.");
        }
        catch (Exception ex)
        {
            return (false, -1, true, ex.Message);
        }
    }

    public static IReadOnlyList<ResidueItem> ScanResidues(UninstallTargetInfo target)
    {
        var results = new List<ResidueItem>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddPathItem(string kind, string label, string path, bool checkedDefault, bool? forceAdmin = null)
        {
            var clean = NormalizeFullPath(path);
            if (string.IsNullOrEmpty(clean) || IsProtectedPath(clean)) return;
            if (!seenPaths.Add(clean)) return;

            bool isDir = Directory.Exists(clean);
            bool isFile = !isDir && File.Exists(clean);
            if (!isDir && !isFile) return;

            long size = isDir ? SafeDirSize(clean) : new FileInfo(clean).Length;
            bool needAdmin = forceAdmin ?? RequiresAdminToDelete(clean);
            var id = $"{kind}:{clean}";
            if (!seenIds.Add(id)) return;
            results.Add(new ResidueItem(
                Id: id,
                Kind: kind,
                Label: label,
                Path: clean,
                SizeBytes: size,
                CheckedByDefault: checkedDefault,
                RequiresAdmin: needAdmin));
        }

        // 1. Install directory (strictly guarded; skip TrustedInstaller-managed WindowsApps for Store packages)
        if (!string.IsNullOrWhiteSpace(target.InstallLocation) && Directory.Exists(target.InstallLocation))
        {
            var winAppsRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
            bool inWindowsApps = !string.IsNullOrWhiteSpace(winAppsRoot) &&
                target.InstallLocation.StartsWith(winAppsRoot, StringComparison.OrdinalIgnoreCase);
            if (!(target.AppKind.Equals("appx", StringComparison.OrdinalIgnoreCase) && inWindowsApps))
                AddPathItem("folder", "Install folder", target.InstallLocation, checkedDefault: true);
        }

        // 2. AppData / LocalAppData / ProgramData / LocalAppData\Programs matching app name
        var appTokens = ExtractSignificantTokens(target.DisplayName, target.InstallLocation);
        var rootCandidates = new[]
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AppData (Roaming)"),
            (Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppData (Local)"),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ProgramData"),
            (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"), "Local Programs"),
        };

        foreach (var (root, label) in rootCandidates)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            ScanMatchingAppFolders(root, label, target.DisplayName, target.Publisher, appTokens, (lbl, dir) =>
                AddPathItem("appdata", lbl, dir, checkedDefault: true));
        }

        // 3. Startup entries
        foreach (var st in FindStartupEntries(target))
        {
            if (st.Id.StartsWith("file:", StringComparison.Ordinal))
            {
                AddPathItem("startup", $"Startup shortcut ({st.Name})", st.ValueNameOrFile, checkedDefault: true);
            }
            else if (seenIds.Add(st.Id))
            {
                results.Add(new ResidueItem(
                    Id: st.Id,
                    Kind: "startup",
                    Label: $"Startup registry ({st.Name})",
                    Path: $@"{st.Location} :: {st.Name} = {st.Command}",
                    SizeBytes: 0,
                    CheckedByDefault: true,
                    RequiresAdmin: st.Hive == "HKLM"));
            }
        }

        // 4. Desktop & Start Menu shortcuts pointing into removed exe / install folder
        var scDirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
        };
        foreach (var dir in scDirs)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
            try
            {
                foreach (var lnk in Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories))
                {
                    if (ShortcutPointsToTarget(lnk, target))
                        AddPathItem("shortcut", $"Shortcut ({Path.GetFileNameWithoutExtension(lnk)})", lnk, checkedDefault: true);
                }
            }
            catch { }
        }

        // 5. Uninstall key (if exe/install folder is already missing) & HKCU/HKLM Software\<App|Publisher\App>
        bool appGone = (string.IsNullOrWhiteSpace(target.ExePath) || !File.Exists(target.ExePath)) &&
                       (string.IsNullOrWhiteSpace(target.InstallLocation) || !Directory.Exists(target.InstallLocation));
        if (target.FoundInRegistry && !string.IsNullOrWhiteSpace(target.RegistryKeyPath))
        {
            var uninstId = $"regkey:{target.RegistryHive}:{target.RegistryKeyPath}";
            if (seenIds.Add(uninstId))
            {
                results.Add(new ResidueItem(
                    Id: uninstId,
                    Kind: "registry",
                    Label: appGone ? "Orphaned Uninstall registry key" : "Uninstall registry key",
                    Path: $@"{target.RegistryHive}\{target.RegistryKeyPath}",
                    SizeBytes: 0,
                    CheckedByDefault: appGone,
                    RequiresAdmin: target.RegistryHive == "HKLM"));
            }
        }

        ScanSoftwareRegistryKeys(target.DisplayName, target.Publisher, appTokens, (id, label, path, requiresAdmin) =>
        {
            if (seenIds.Add(id))
                results.Add(new ResidueItem(id, "registry", label, path, 0, CheckedByDefault: true, RequiresAdmin: requiresAdmin));
        });

        // 6. Windows Scheduled Tasks referencing ExePath or InstallLocation
        ScanScheduledTasks(target, appGone, appTokens, (file, relName, fileSize, checkedDefault) =>
        {
            var clean = NormalizeFullPath(file);
            if (!seenPaths.Add(clean)) return;
            var id = $"task:{clean}";
            if (!seenIds.Add(id)) return;
            results.Add(new ResidueItem(
                Id: id,
                Kind: "task",
                Label: $"Scheduled Task ({relName})",
                Path: clean,
                SizeBytes: fileSize,
                CheckedByDefault: checkedDefault,
                RequiresAdmin: true));
        });

        return results;
    }

    public static IReadOnlyList<CleanOutcomeItem> CleanResidues(
        IReadOnlyList<ResidueItem> selected,
        string appName) =>
        CleanResiduesCoreAsync(selected, appName, synchronous: true, CancellationToken.None).GetAwaiter().GetResult();

    public static Task<IReadOnlyList<CleanOutcomeItem>> CleanResiduesAsync(
        IReadOnlyList<ResidueItem> selected,
        string appName,
        CancellationToken ct = default) =>
        CleanResiduesCoreAsync(selected, appName, synchronous: false, ct);

    private static async Task<IReadOnlyList<CleanOutcomeItem>> CleanResiduesCoreAsync(
        IReadOnlyList<ResidueItem> selected,
        string appName,
        bool synchronous,
        CancellationToken ct)
    {
        if (selected.Count == 0)
            return Array.Empty<CleanOutcomeItem>();

        BackupRegistryTargets(selected, appName);

        var orderedOutcomes = new CleanOutcomeItem?[selected.Count];
        var elevatedBatch = new List<(int Index, CleanManifestItem ManifestItem)>();

        for (int i = 0; i < selected.Count; i++)
        {
            var item = selected[i];
            bool needsAdmin = item.RequiresAdmin || RequiresAdminForItem(item.Id, item.Kind, item.Path);
            if (needsAdmin && !Elevated.IsAdministrator())
            {
                elevatedBatch.Add((i, new CleanManifestItem(item.Id, item.Kind, item.Label, item.Path)));
                continue;
            }

            var outcome = ExecuteCleanItemDirect(item, elevatedContext: Elevated.IsAdministrator());
            if (!outcome.Ok && !Elevated.IsAdministrator() && IsPermissionDeniedOutcome(outcome))
            {
                elevatedBatch.Add((i, new CleanManifestItem(item.Id, item.Kind, item.Label, item.Path)));
                continue;
            }

            orderedOutcomes[i] = outcome;
        }

        if (elevatedBatch.Count > 0)
        {
            var elevatedResults = await RunElevatedCleanBatchAsync(
                appName,
                elevatedBatch.Select(x => x.ManifestItem).ToList(),
                synchronous,
                ct).ConfigureAwait(false);

            for (int j = 0; j < elevatedBatch.Count; j++)
            {
                int origIndex = elevatedBatch[j].Index;
                var mItem = elevatedBatch[j].ManifestItem;
                orderedOutcomes[origIndex] = j < elevatedResults.Count
                    ? elevatedResults[j]
                    : new CleanOutcomeItem(mItem.Id, mItem.Kind, mItem.Path, false, "Elevated cleanup did not return an outcome.");
            }
        }

        return orderedOutcomes.Where(o => o is not null).Select(o => o!).ToList();
    }

    public static (bool Ok, string Message) DisableStartupEntry(StartupEntryInfo entry) =>
        DisableStartupEntryCoreAsync(entry, synchronous: true, CancellationToken.None).GetAwaiter().GetResult();

    public static Task<(bool Ok, string Message)> DisableStartupEntryAsync(
        StartupEntryInfo entry,
        CancellationToken ct = default) =>
        DisableStartupEntryCoreAsync(entry, synchronous: false, ct);

    private static async Task<(bool Ok, string Message)> DisableStartupEntryCoreAsync(
        StartupEntryInfo entry,
        bool synchronous,
        CancellationToken ct)
    {
        var item = new ResidueItem(
            Id: entry.Id,
            Kind: "startup",
            Label: entry.Name,
            Path: entry.Id.StartsWith("file:", StringComparison.Ordinal) ? entry.ValueNameOrFile : $@"{entry.Location} :: {entry.Name}",
            SizeBytes: 0,
            CheckedByDefault: true,
            RequiresAdmin: entry.Hive.Equals("HKLM", StringComparison.OrdinalIgnoreCase) ||
                           RequiresAdminToDelete(entry.ValueNameOrFile));

        if (!item.Id.StartsWith("file:", StringComparison.Ordinal) && !item.Id.StartsWith("reg:", StringComparison.Ordinal))
            return (false, "Unsupported startup entry.");

        var outcomes = await CleanResiduesCoreAsync(new[] { item }, entry.Name, synchronous, ct).ConfigureAwait(false);
        return outcomes.Count > 0 ? (outcomes[0].Ok, outcomes[0].Message) : (false, "Startup entry was not processed.");
    }

    internal static CleanOutcomeItem ExecuteCleanItemElevated(CleanManifestItem item) =>
        ExecuteCleanItemDirect(
            new ResidueItem(item.Id, item.Kind, item.Label, item.Path, 0, true, RequiresAdmin: true),
            elevatedContext: true);

    private static CleanOutcomeItem ExecuteCleanItemDirect(ResidueItem item, bool elevatedContext)
    {
        if (item.Kind is "task" || item.Id.StartsWith("task:", StringComparison.Ordinal))
        {
            var taskPath = item.Id.StartsWith("task:", StringComparison.Ordinal)
                ? item.Id["task:".Length..]
                : item.Path;
            if (!IsAllowedTaskFilePath(taskPath))
                return new CleanOutcomeItem(item.Id, item.Kind, taskPath, false, "Refused disallowed scheduled task path.");

            var (ok, err) = Native.MoveToRecycleBin(taskPath);
            return ok
                ? new CleanOutcomeItem(item.Id, item.Kind, taskPath, true, "Moved to Recycle Bin.")
                : new CleanOutcomeItem(item.Id, item.Kind, taskPath, false,
                    !elevatedContext ? $"Needs administrator permission ({err})." : err);
        }

        if (item.Kind is "folder" or "appdata" or "shortcut" || item.Id.StartsWith("file:", StringComparison.Ordinal))
        {
            var targetPath = item.Id.StartsWith("file:", StringComparison.Ordinal)
                ? item.Id["file:".Length..]
                : item.Path;
            if (IsProtectedPath(targetPath))
                return new CleanOutcomeItem(item.Id, item.Kind, targetPath, false, "Refused protected system path.");

            var (ok, err) = Native.MoveToRecycleBin(targetPath);
            return ok
                ? new CleanOutcomeItem(item.Id, item.Kind, targetPath, true, "Moved to Recycle Bin.")
                : new CleanOutcomeItem(item.Id, item.Kind, targetPath, false,
                    item.RequiresAdmin && !elevatedContext ? $"Needs administrator permission ({err})." : err);
        }

        if (item.Id.StartsWith("reg:", StringComparison.Ordinal))
        {
            if (elevatedContext && !IsAllowedRegistryValueId(item.Id))
                return new CleanOutcomeItem(item.Id, item.Kind, item.Path, false, "Refused disallowed registry value path.");

            var (ok, msg) = DeleteRegistryValueById(item.Id);
            return new CleanOutcomeItem(item.Id, item.Kind, item.Path, ok, msg);
        }

        if (item.Id.StartsWith("regkey:", StringComparison.Ordinal))
        {
            if (elevatedContext && !IsAllowedRegistryKeyId(item.Id))
                return new CleanOutcomeItem(item.Id, item.Kind, item.Path, false, "Refused disallowed registry key path.");

            var (ok, msg) = DeleteRegistryKeyById(item.Id);
            return new CleanOutcomeItem(item.Id, item.Kind, item.Path, ok, msg);
        }

        return new CleanOutcomeItem(item.Id, item.Kind, item.Path, false, "Unsupported residue item.");
    }

    private static bool IsPermissionDeniedOutcome(CleanOutcomeItem outcome)
    {
        if (outcome.Message.Contains("Requires administrator permission", StringComparison.OrdinalIgnoreCase) ||
            outcome.Message.Contains("Needs administrator permission", StringComparison.OrdinalIgnoreCase))
            return true;

        if (outcome.Kind is "folder" or "appdata" or "shortcut" or "startup" or "task" &&
            !string.IsNullOrWhiteSpace(outcome.Path) &&
            (File.Exists(outcome.Path) || Directory.Exists(outcome.Path)))
        {
            return true;
        }
        return false;
    }

    private static async Task<IReadOnlyList<CleanOutcomeItem>> RunElevatedCleanBatchAsync(
        string appName,
        IReadOnlyList<CleanManifestItem> batch,
        bool synchronous,
        CancellationToken ct)
    {
        var jobId = Guid.NewGuid().ToString("N");
        var manifestName = $"clean-{jobId[..24]}.json";
        var manifestPath = Path.Combine(Paths.JobsDir, manifestName);

        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath) ||
            !exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return batch.Select(b => new CleanOutcomeItem(b.Id, b.Kind, b.Path, false, "Administrator elevation is unavailable in this host process.")).ToList();
        }

        try
        {
            Directory.CreateDirectory(Paths.JobsDir);
            var payload = JsonSerializer.Serialize(new CleanManifest(appName, batch), CleanJsonOptions);
            File.WriteAllText(manifestPath, payload, new UTF8Encoding(false));

            var psi = new ProcessStartInfo(exePath)
            {
                Verb = "runas",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            psi.ArgumentList.Add("--elevated");
            psi.ArgumentList.Add("clean-uninstall");
            psi.ArgumentList.Add("--job");
            psi.ArgumentList.Add(jobId);
            psi.ArgumentList.Add("--manifest");
            psi.ArgumentList.Add(manifestPath);

            using var proc = Process.Start(psi);
            if (proc is null)
                return batch.Select(b => new CleanOutcomeItem(b.Id, b.Kind, b.Path, false, "Failed to start elevated helper.")).ToList();

            if (synchronous)
                proc.WaitForExit();
            else
                await proc.WaitForExitAsync(ct).ConfigureAwait(false);

            var jobPath = Elevated.GetJobPath(jobId);
            var byId = new Dictionary<string, CleanOutcomeItem>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(jobPath))
            {
                foreach (var line in File.ReadLines(jobPath, Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    try
                    {
                        using var doc = JsonDocument.Parse(line);
                        var root = doc.RootElement;
                        if (!root.TryGetProperty("type", out var tEl) || tEl.GetString() != "outcome")
                            continue;
                        if (root.TryGetProperty("extra", out var exEl) && exEl.ValueKind == JsonValueKind.Object)
                        {
                            var outcome = exEl.Deserialize<CleanOutcomeItem>(CleanJsonOptions);
                            if (outcome is not null && !string.IsNullOrWhiteSpace(outcome.Id))
                                byId[outcome.Id] = outcome;
                        }
                    }
                    catch { }
                }
            }

            var merged = new List<CleanOutcomeItem>(batch.Count);
            foreach (var item in batch)
            {
                if (byId.TryGetValue(item.Id, out var outcome))
                    merged.Add(outcome);
                else
                    merged.Add(new CleanOutcomeItem(item.Id, item.Kind, item.Path, false,
                        proc.ExitCode == 0 ? "Item was not reported by elevated helper." : $"Elevated helper exited with code {proc.ExitCode}."));
            }
            return merged;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return batch.Select(b => new CleanOutcomeItem(b.Id, b.Kind, b.Path, false, "UAC elevation was cancelled.")).ToList();
        }
        catch (Exception ex)
        {
            return batch.Select(b => new CleanOutcomeItem(b.Id, b.Kind, b.Path, false, ex.Message)).ToList();
        }
        finally
        {
            try { if (File.Exists(manifestPath)) File.Delete(manifestPath); } catch { }
        }
    }

    public static (string Exe, string Args) ParseCommandLine(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return ("", "");
        var s = Catalog.Expand(raw.Trim());
        if (s.StartsWith('"'))
        {
            int close = s.IndexOf('"', 1);
            if (close > 1)
                return (s[1..close].Trim(), s[(close + 1)..].Trim());
        }

        int searchFrom = 0;
        while (searchFrom < s.Length)
        {
            int exeIdx = s.IndexOf(".exe", searchFrom, StringComparison.OrdinalIgnoreCase);
            if (exeIdx <= 0) break;
            int end = exeIdx + 4;
            if (end == s.Length || char.IsWhiteSpace(s[end]))
                return (s[..end].Trim(), s[end..].Trim());
            searchFrom = end;
        }

        int space = s.IndexOf(' ');
        if (space > 0)
            return (s[..space].Trim(), s[(space + 1)..].Trim());
        return (s, "");
    }

    internal static string NormalizeMsiUninstallArgs(string args, bool quiet)
    {
        var updated = MsiInstallFlagRegex().Replace(args ?? "", "/X").Trim();
        if (quiet &&
            !updated.Contains("/quiet", StringComparison.OrdinalIgnoreCase) &&
            !updated.Contains("/passive", StringComparison.OrdinalIgnoreCase) &&
            !MsiQuietFlagRegex().IsMatch(updated))
        {
            updated = (updated + " /passive").Trim();
        }
        if (!updated.Contains("/norestart", StringComparison.OrdinalIgnoreCase))
            updated = (updated + " /norestart").Trim();
        return updated;
    }

    internal static bool IsInnoUninstallerExe(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return false;
        var file = Path.GetFileName(exePath.Trim().Trim('"'));
        return file.Contains("unins", StringComparison.OrdinalIgnoreCase) &&
               file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
    }

    internal static string NormalizeInnoUninstallArgs(string args, bool preferQuiet)
    {
        var updated = (args ?? "").Trim();
        if (preferQuiet &&
            !updated.Contains("/SILENT", StringComparison.OrdinalIgnoreCase) &&
            !updated.Contains("/VERYSILENT", StringComparison.OrdinalIgnoreCase))
        {
            updated = (updated + " /VERYSILENT /SUPPRESSMSGBOXES /NORESTART").Trim();
        }
        return updated;
    }

    internal static bool IsProtectedPath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return true;
        string full;
        try { full = Path.GetFullPath(rawPath).TrimEnd('\\'); }
        catch { return true; }

        if (full.Length <= 3) return true; // drive root like C:\

        var usersRoot = "";
        try
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(profile))
                usersRoot = Path.GetDirectoryName(profile.TrimEnd('\\')) ?? "";
        }
        catch { }

        var protectedSet = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages"),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            usersRoot,
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "Tasks"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "Tasks", "Microsoft"),
        };

        foreach (var p in protectedSet)
        {
            if (!string.IsNullOrWhiteSpace(p) &&
                full.Equals(Path.GetFullPath(p).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    internal static bool IsAllowedTaskFilePath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath) || IsProtectedPath(rawPath)) return false;
        try
        {
            var tasksRoot = Path.GetFullPath(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "Tasks"))
                .TrimEnd('\\') + "\\";
            var msTasksRoot = Path.GetFullPath(Path.Combine(tasksRoot, "Microsoft")).TrimEnd('\\') + "\\";
            var candidate = Path.GetFullPath(rawPath);
            if (!candidate.StartsWith(tasksRoot, StringComparison.OrdinalIgnoreCase))
                return false;
            if (candidate.StartsWith(msTasksRoot, StringComparison.OrdinalIgnoreCase))
                return false;
            return !Directory.Exists(candidate);
        }
        catch
        {
            return false;
        }
    }

    internal static bool IsAllowedRegistryValueId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || !id.StartsWith("reg:", StringComparison.OrdinalIgnoreCase))
            return false;
        var rest = id["reg:".Length..];
        int c1 = rest.IndexOf(':');
        int c2 = rest.LastIndexOf(':');
        if (c1 <= 0 || c2 <= c1) return false;

        var hiveName = rest[..c1].Trim();
        if (!hiveName.Equals("HKCU", StringComparison.OrdinalIgnoreCase) &&
            !hiveName.Equals("HKLM", StringComparison.OrdinalIgnoreCase))
            return false;

        var subPath = rest[(c1 + 1)..c2].Trim().Trim('\\');
        var valName = rest[(c2 + 1)..];
        if (string.IsNullOrWhiteSpace(valName)) return false;

        return AllowedRunSubKeys.Contains(subPath);
    }

    internal static bool IsAllowedRegistryKeyId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || !id.StartsWith("regkey:", StringComparison.OrdinalIgnoreCase))
            return false;
        var rest = id["regkey:".Length..];
        int c1 = rest.IndexOf(':');
        if (c1 <= 0) return false;

        var hiveName = rest[..c1].Trim();
        if (!hiveName.Equals("HKCU", StringComparison.OrdinalIgnoreCase) &&
            !hiveName.Equals("HKLM", StringComparison.OrdinalIgnoreCase))
            return false;

        var subPath = rest[(c1 + 1)..].Trim().Trim('\\');
        if (string.IsNullOrWhiteSpace(subPath) || subPath.Contains("..", StringComparison.Ordinal))
            return false;

        var segments = subPath.Split('\\');
        if (segments.Any(string.IsNullOrWhiteSpace)) return false;

        // Allow Uninstall\<AppKey> under standard or WOW6432Node Uninstall roots
        if (segments.Length == 6 &&
            segments[0].Equals("SOFTWARE", StringComparison.OrdinalIgnoreCase) &&
            segments[1].Equals("Microsoft", StringComparison.OrdinalIgnoreCase) &&
            segments[2].Equals("Windows", StringComparison.OrdinalIgnoreCase) &&
            segments[3].Equals("CurrentVersion", StringComparison.OrdinalIgnoreCase) &&
            segments[4].Equals("Uninstall", StringComparison.OrdinalIgnoreCase) &&
            segments[5] is not ("." or ".."))
        {
            return true;
        }

        if (segments.Length == 7 &&
            segments[0].Equals("SOFTWARE", StringComparison.OrdinalIgnoreCase) &&
            segments[1].Equals("WOW6432Node", StringComparison.OrdinalIgnoreCase) &&
            segments[2].Equals("Microsoft", StringComparison.OrdinalIgnoreCase) &&
            segments[3].Equals("Windows", StringComparison.OrdinalIgnoreCase) &&
            segments[4].Equals("CurrentVersion", StringComparison.OrdinalIgnoreCase) &&
            segments[5].Equals("Uninstall", StringComparison.OrdinalIgnoreCase) &&
            segments[6] is not ("." or ".."))
        {
            return true;
        }

        // Allow single-app or Publisher\App keys under SOFTWARE\ or SOFTWARE\WOW6432Node\
        if (!segments[0].Equals("SOFTWARE", StringComparison.OrdinalIgnoreCase))
            return false;

        int offset = (segments.Length >= 2 && segments[1].Equals("WOW6432Node", StringComparison.OrdinalIgnoreCase)) ? 2 : 1;
        int depth = segments.Length - offset;
        if (depth is not (1 or 2)) return false;

        for (int i = offset; i < segments.Length; i++)
        {
            if (ReservedRegistryRoots.Contains(segments[i]) || segments[i] is "." or "..")
                return false;
        }

        var leaf = segments[^1];
        if (GenericTokens.Contains(leaf))
            return false;

        return true;
    }

    internal static bool RequiresAdminForItem(string id, string kind, string path)
    {
        if (id.StartsWith("reg:HKLM:", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith("regkey:HKLM:", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith("task:", StringComparison.OrdinalIgnoreCase) ||
            kind.Equals("task", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var checkPath = id.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? id["file:".Length..] : path;
        return RequiresAdminToDelete(checkPath);
    }

    private static bool RequiresAdminToDelete(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        foreach (var root in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "Tasks"),
        })
        {
            if (!string.IsNullOrWhiteSpace(root))
            {
                var normRoot = Path.GetFullPath(root).TrimEnd('\\') + "\\";
                if (path.Equals(normRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
                    path.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        return false;
    }

    private static int ScoreMatch(
        string name, string exePath, string exeDir, string publisherHint,
        string dn, string loc, string icon, string uninst, string pub)
    {
        int score = 0;
        var normTargetName = ProgramScanner.NormalizeName(ProgramScanner.StripVersionSuffix(name));
        var normDn = ProgramScanner.NormalizeName(ProgramScanner.StripVersionSuffix(dn));
        if (!string.IsNullOrEmpty(normTargetName) && normTargetName == normDn) score += 80;
        else if (normTargetName.Length >= 4 && normDn.Length >= 4 && (normDn.Contains(normTargetName) || normTargetName.Contains(normDn))) score += 45;

        if (!string.IsNullOrWhiteSpace(exePath))
        {
            if (!string.IsNullOrWhiteSpace(icon) && exePath.Equals(icon, StringComparison.OrdinalIgnoreCase)) score += 90;
            if (!string.IsNullOrWhiteSpace(loc) && exePath.StartsWith(loc.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) score += 70;
            if (!string.IsNullOrWhiteSpace(exeDir) && !string.IsNullOrWhiteSpace(loc) && exeDir.Equals(loc.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) score += 70;
        }
        if (!string.IsNullOrWhiteSpace(publisherHint) && pub.Contains(publisherHint, StringComparison.OrdinalIgnoreCase)) score += 10;
        if (string.IsNullOrWhiteSpace(uninst)) score -= 5;
        return score;
    }

    private static bool MatchesStartup(StartupEntryInfo s, UninstallTargetInfo t)
    {
        var cmd = Catalog.Expand(s.Command);
        if (!string.IsNullOrWhiteSpace(t.ExePath) && cmd.Contains(t.ExePath, StringComparison.OrdinalIgnoreCase))
            return true;
        if (!string.IsNullOrWhiteSpace(t.InstallLocation) && !IsProtectedPath(t.InstallLocation) &&
            cmd.Contains(t.InstallLocation.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            return true;

        var normS = ProgramScanner.NormalizeName(s.Name);
        var normApp = ProgramScanner.NormalizeName(ProgramScanner.StripVersionSuffix(t.DisplayName));
        return normS.Length >= 4 && normApp.Length >= 4 && normS == normApp;
    }

    private static bool ShortcutPointsToTarget(string lnkPath, UninstallTargetInfo t)
    {
        try
        {
            var resolved = Catalog.ResolveShortcut(lnkPath);
            if (string.IsNullOrWhiteSpace(resolved.Target)) return false;
            var tgt = Catalog.Expand(resolved.Target);
            if (!string.IsNullOrWhiteSpace(t.ExePath) && tgt.Equals(t.ExePath, StringComparison.OrdinalIgnoreCase))
                return true;
            if (!string.IsNullOrWhiteSpace(t.InstallLocation) && !IsProtectedPath(t.InstallLocation) &&
                tgt.StartsWith(t.InstallLocation.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        catch { }
        return false;
    }

    private static List<string> ExtractSignificantTokens(string displayName, string installLocation)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cleanName = ProgramScanner.StripVersionSuffix(displayName);
        var normFull = ProgramScanner.NormalizeName(cleanName);
        if (normFull.Length >= 4 && !GenericTokens.Contains(normFull)) set.Add(normFull);
        if (cleanName.Trim().Length >= 4 && !GenericTokens.Contains(cleanName.Trim())) set.Add(cleanName.Trim());

        if (!string.IsNullOrWhiteSpace(installLocation) && !IsProtectedPath(installLocation))
        {
            var dirName = Path.GetFileName(installLocation.TrimEnd('\\'));
            if (!string.IsNullOrWhiteSpace(dirName) && dirName.Length >= 4 && !GenericTokens.Contains(dirName))
                set.Add(dirName);
        }
        return set.ToList();
    }

    private static void ScanMatchingAppFolders(
        string rootDir, string label, string displayName, string publisher,
        IReadOnlyList<string> tokens, Action<string, string> onHit)
    {
        try
        {
            var normApp = ProgramScanner.NormalizeName(ProgramScanner.StripVersionSuffix(displayName));
            if (normApp.Length < 4 || GenericTokens.Contains(normApp)) return;

            foreach (var dir in Directory.EnumerateDirectories(rootDir))
            {
                var leaf = Path.GetFileName(dir);
                var normLeaf = ProgramScanner.NormalizeName(leaf);
                if (normLeaf.Length < 4 || GenericTokens.Contains(normLeaf)) continue;

                if (normLeaf == normApp || tokens.Any(t => ProgramScanner.NormalizeName(t) == normLeaf))
                {
                    onHit($"{label}: {leaf}", dir);
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(publisher) &&
                    ProgramScanner.NormalizeName(publisher) == normLeaf)
                {
                    foreach (var sub in Directory.EnumerateDirectories(dir))
                    {
                        var subLeaf = Path.GetFileName(sub);
                        var normSub = ProgramScanner.NormalizeName(subLeaf);
                        if (normSub == normApp || tokens.Any(t => ProgramScanner.NormalizeName(t) == normSub))
                            onHit($"{label}: {leaf}\\{subLeaf}", sub);
                    }
                }
            }
        }
        catch { }
    }

    private static void ScanSoftwareRegistryKeys(
        string displayName, string publisher, IReadOnlyList<string> tokens,
        Action<string, string, string, bool> onHit)
    {
        var normApp = ProgramScanner.NormalizeName(ProgramScanner.StripVersionSuffix(displayName));
        if (normApp.Length < 4 || GenericTokens.Contains(normApp)) return;

        var scopes = new[]
        {
            (Registry.CurrentUser, "HKCU", "Software", false),
            (Registry.LocalMachine, "HKLM", "SOFTWARE", true),
            (Registry.LocalMachine, "HKLM", @"SOFTWARE\WOW6432Node", true),
        };

        foreach (var (hive, hiveName, rootPath, requiresAdmin) in scopes)
        {
            try
            {
                using var sw = hive.OpenSubKey(rootPath, writable: false);
                if (sw is null) continue;
                foreach (var subName in sw.GetSubKeyNames())
                {
                    if (ReservedRegistryRoots.Contains(subName)) continue;
                    var normSub = ProgramScanner.NormalizeName(subName);
                    if (normSub.Length < 4) continue;

                    if (!GenericTokens.Contains(normSub) &&
                        (normSub == normApp || tokens.Any(t => ProgramScanner.NormalizeName(t) == normSub)))
                    {
                        var regPath = $@"{rootPath}\{subName}";
                        onHit($@"regkey:{hiveName}:{regPath}", $@"{hiveName}\{regPath}", $@"{hiveName}\{regPath}", requiresAdmin);
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(publisher) && ProgramScanner.NormalizeName(publisher) == normSub)
                    {
                        try
                        {
                            using var pubKey = sw.OpenSubKey(subName, writable: false);
                            if (pubKey is null) continue;
                            foreach (var child in pubKey.GetSubKeyNames())
                            {
                                var normChild = ProgramScanner.NormalizeName(child);
                                if (ReservedRegistryRoots.Contains(child) || GenericTokens.Contains(normChild)) continue;
                                if (normChild == normApp)
                                {
                                    var regPath = $@"{rootPath}\{subName}\{child}";
                                    onHit($@"regkey:{hiveName}:{regPath}", $@"{hiveName}\{regPath}", $@"{hiveName}\{regPath}", requiresAdmin);
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }
    }

    private static void ScanScheduledTasks(
        UninstallTargetInfo target,
        bool appGone,
        IReadOnlyList<string> appTokens,
        Action<string, string, long, bool> onHit)
    {
        var tasksRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "Tasks");
        if (string.IsNullOrWhiteSpace(tasksRoot) || !Directory.Exists(tasksRoot)) return;

        var normApp = ProgramScanner.NormalizeName(ProgramScanner.StripVersionSuffix(target.DisplayName));
        bool hasNonGenericApp = (normApp.Length >= 4 && !GenericTokens.Contains(normApp)) || appTokens.Count > 0;
        var installLoc = !string.IsNullOrWhiteSpace(target.InstallLocation) && !IsProtectedPath(target.InstallLocation)
            ? NormalizeFullPath(target.InstallLocation)
            : "";
        var exePath = !string.IsNullOrWhiteSpace(target.ExePath) && !IsProtectedPath(target.ExePath)
            ? NormalizeFullPath(target.ExePath)
            : "";
        bool exeIsGenericHost = !string.IsNullOrWhiteSpace(exePath) &&
            GenericHostExes.Contains(Path.GetFileName(exePath));

        if (!hasNonGenericApp && string.IsNullOrWhiteSpace(installLoc)) return;
        if (string.IsNullOrWhiteSpace(installLoc) && (string.IsNullOrWhiteSpace(exePath) || exeIsGenericHost)) return;

        var msWinTasks = Path.Combine(tasksRoot, "Microsoft", "Windows");
        var pendingDirs = new Stack<string>();
        pendingDirs.Push(tasksRoot);

        while (pendingDirs.Count > 0)
        {
            var dir = pendingDirs.Pop();
            if (dir.Equals(msWinTasks, StringComparison.OrdinalIgnoreCase)) continue;

            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    if (!sub.Equals(msWinTasks, StringComparison.OrdinalIgnoreCase))
                        pendingDirs.Push(sub);
                }
            }
            catch { }

            try
            {
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    try
                    {
                        var fi = new FileInfo(file);
                        if (fi.Length is <= 0 or > 512 * 1024) continue;
                        if (!TaskXmlReferencesTarget(file, exePath, exeIsGenericHost, installLoc)) continue;

                        var relName = file.StartsWith(tasksRoot.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)
                            ? file[(tasksRoot.TrimEnd('\\').Length + 1)..]
                            : Path.GetFileName(file);
                        onHit(file, relName, fi.Length, appGone && (hasNonGenericApp || !string.IsNullOrWhiteSpace(installLoc)));
                    }
                    catch { }
                }
            }
            catch { }
        }
    }

    private static bool TaskXmlReferencesTarget(string xmlFile, string exePath, bool exeIsGenericHost, string installLoc)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        };
        using var fs = new FileStream(xmlFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = XmlReader.Create(fs, settings);
        var doc = XDocument.Load(reader);

        foreach (var cmdEl in doc.Descendants().Where(e => e.Name.LocalName == "Command"))
        {
            var raw = (cmdEl.Value ?? "").Trim();
            if (string.IsNullOrWhiteSpace(raw)) continue;

            var expanded = Catalog.Expand(raw).Trim().Trim('"');
            if (!exeIsGenericHost && !string.IsNullOrWhiteSpace(exePath) &&
                expanded.Equals(exePath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(installLoc))
            {
                var prefix = installLoc.TrimEnd('\\') + "\\";
                if (expanded.Equals(installLoc, StringComparison.OrdinalIgnoreCase) ||
                    expanded.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        return false;
    }

    internal static void BackupRegistryTargets(IReadOnlyList<ResidueItem> items, string appName)
    {
        var regItems = items
            .Where(i => i.Kind is "registry" || i.Id.StartsWith("reg:", StringComparison.OrdinalIgnoreCase) || i.Id.StartsWith("regkey:", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (regItems.Count == 0) return;

        try
        {
            var dir = Path.Combine(Paths.LogsDir, "uninstall-backups");
            Directory.CreateDirectory(dir);
            var safe = Store.Slug(string.IsNullOrWhiteSpace(appName) ? "app" : appName);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var file = Path.Combine(dir, $"{stamp}-{safe}.txt");
            var sb = new StringBuilder();
            sb.AppendLine($"# Backup log before Clean Uninstall of {appName} at {DateTime.Now:O}");
            foreach (var r in regItems)
                sb.AppendLine($"{r.Kind}\t{r.Path}");

            var regExe = Catalog.OnPath("reg.exe") ?? Catalog.OnPath("reg") ?? "reg.exe";
            var exportedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int regIndex = 0;

            foreach (var item in regItems)
            {
                if (!TryExtractHiveAndSubKey(item.Id, out var hiveName, out var subKey)) continue;
                var fullRegKey = $@"{hiveName}\{subKey}";
                if (!exportedKeys.Add(fullRegKey)) continue;

                try
                {
                    var rootHive = hiveName.Equals("HKLM", StringComparison.OrdinalIgnoreCase)
                        ? Registry.LocalMachine
                        : Registry.CurrentUser;
                    using var probe = rootHive.OpenSubKey(subKey, writable: false);
                    if (probe is null) continue;

                    regIndex++;
                    var regFile = Path.Combine(dir, $"{stamp}-{safe}-{regIndex:D2}.reg");
                    var psi = new ProcessStartInfo(regExe)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                    };
                    psi.ArgumentList.Add("export");
                    psi.ArgumentList.Add(fullRegKey);
                    psi.ArgumentList.Add(regFile);
                    psi.ArgumentList.Add("/y");

                    using var proc = Process.Start(psi);
                    if (proc is not null)
                    {
                        proc.WaitForExit(10000);
                        sb.AppendLine($"export\t{fullRegKey}\t->\t{Path.GetFileName(regFile)}\t(exit={proc.ExitCode})");
                    }
                }
                catch { }
            }

            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
        }
        catch { }
    }

    private static bool TryExtractHiveAndSubKey(string id, out string hiveName, out string subKey)
    {
        hiveName = "";
        subKey = "";
        if (id.StartsWith("reg:", StringComparison.OrdinalIgnoreCase))
        {
            var rest = id["reg:".Length..];
            int c1 = rest.IndexOf(':');
            int c2 = rest.LastIndexOf(':');
            if (c1 <= 0 || c2 <= c1) return false;
            hiveName = rest[..c1].ToUpperInvariant();
            subKey = rest[(c1 + 1)..c2];
            return hiveName is "HKCU" or "HKLM" && !string.IsNullOrWhiteSpace(subKey);
        }
        if (id.StartsWith("regkey:", StringComparison.OrdinalIgnoreCase))
        {
            var rest = id["regkey:".Length..];
            int c1 = rest.IndexOf(':');
            if (c1 <= 0) return false;
            hiveName = rest[..c1].ToUpperInvariant();
            subKey = rest[(c1 + 1)..];
            return hiveName is "HKCU" or "HKLM" && !string.IsNullOrWhiteSpace(subKey);
        }
        return false;
    }

    private static (bool Ok, string Message) DeleteRegistryValueById(string id)
    {
        try
        {
            // format: reg:<HIVE>:<SUBKEY>:<VALNAME>
            var rest = id["reg:".Length..];
            int c1 = rest.IndexOf(':');
            int c2 = rest.LastIndexOf(':');
            if (c1 <= 0 || c2 <= c1) return (false, "Invalid registry value id.");
            var hiveName = rest[..c1];
            var subPath = rest[(c1 + 1)..c2];
            var valName = rest[(c2 + 1)..];
            var hive = hiveName.Equals("HKLM", StringComparison.OrdinalIgnoreCase) ? Registry.LocalMachine : Registry.CurrentUser;
            using var key = hive.OpenSubKey(subPath, writable: true);
            if (key is null) return (true, "Registry key already absent.");
            key.DeleteValue(valName, throwOnMissingValue: false);
            return (true, "Startup registry entry removed.");
        }
        catch (UnauthorizedAccessException)
        {
            return (false, "Requires administrator permissions (HKLM).");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static (bool Ok, string Message) DeleteRegistryKeyById(string id)
    {
        try
        {
            // format: regkey:<HIVE>:<SUBKEY>
            var rest = id["regkey:".Length..];
            int c1 = rest.IndexOf(':');
            if (c1 <= 0) return (false, "Invalid registry key id.");
            var hiveName = rest[..c1];
            var subPath = rest[(c1 + 1)..];
            var hive = hiveName.Equals("HKLM", StringComparison.OrdinalIgnoreCase) ? Registry.LocalMachine : Registry.CurrentUser;
            hive.DeleteSubKeyTree(subPath, throwOnMissingSubKey: false);
            return (true, "Registry key deleted.");
        }
        catch (UnauthorizedAccessException)
        {
            return (false, "Requires administrator permissions (HKLM).");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static long SafeDirSize(string dir)
    {
        long total = 0;
        int files = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { total += new FileInfo(f).Length; } catch { }
                if (++files > 4000) break;
            }
        }
        catch { }
        return total;
    }

    private static string ExpandClean(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        return Catalog.Expand(raw).Trim().Trim('"');
    }

    private static string CleanExeFromIcon(string raw)
    {
        var s = ExpandClean(raw);
        if (string.IsNullOrEmpty(s)) return "";
        int comma = s.LastIndexOf(',');
        if (comma > 0 && int.TryParse(s[(comma + 1)..].Trim(), out _)) s = s[..comma].Trim().Trim('"');
        return s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s : "";
    }

    private static string InferAppFolder(string name, string exeDir)
    {
        if (string.IsNullOrWhiteSpace(exeDir) || IsProtectedPath(exeDir)) return "";
        var leaf = Path.GetFileName(exeDir);
        if (leaf is "bin" or "win64" or "x64" or "app")
        {
            var parent = Path.GetDirectoryName(exeDir) ?? "";
            if (!string.IsNullOrWhiteSpace(parent) && !IsProtectedPath(parent)) return parent;
        }
        return exeDir;
    }

    private static string FindLocalUninstallerExe(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return "";
        try
        {
            var match = Directory.EnumerateFiles(folder, "*unins*.exe", SearchOption.TopDirectoryOnly).FirstOrDefault();
            return match ?? "";
        }
        catch { return ""; }
    }

    private static string NormalizeFullPath(string path)
    {
        try { return Path.GetFullPath(path).TrimEnd('\\'); }
        catch { return path.Trim(); }
    }
}
