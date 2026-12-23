using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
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
    string ValueNameOrFile)
{
    /// <summary>Whether Windows runs it at sign-in, and whether that can be switched.</summary>
    public bool On => StartupSwitch.IsOn(this);
    public bool CanSwitch => StartupSwitch.IdFor(this, true) is not null;
}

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
    string AppKind = "win32",
    bool LocationNamed = false,
    bool PathDiffers = false)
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
    bool RequiresAdmin = false,
    bool SizeIsMinimum = false,
    int FileCount = 0,
    IReadOnlyList<string>? Files = null)
{
    /// <summary>Whether this is still what the user was shown: the same thing, with the same files in it.</summary>
    public bool IsAsShown(ResidueItem was) =>
        Path == was.Path && CheckedByDefault == was.CheckedByDefault && FileCount == was.FileCount && SizeIsMinimum == was.SizeIsMinimum;
}

/// <summary>What one look at the PC found. <paramref name="Gone"/>: the program itself is really no longer there.</summary>
internal sealed record ScanReport(IReadOnlyList<ResidueItem> Items, IReadOnlyList<LeftAloneItem> LeftAlone, bool Gone);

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
    string Path,
    int FileCount = 0,
    bool SizeIsMinimum = false);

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
        "Wow6432Node", "Windows", "Windows NT", "CurrentVersion", "ODBC", "Khronos", "OpenSSH", "Partner", "Setup", "Volatile",
    };

    private static readonly HashSet<string> GenericHostExes = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "conhost.exe",
        "msiexec.exe", "rundll32.exe", "wscript.exe", "cscript.exe", "mshta.exe", "mmc.exe", "javaw.exe", "java.exe",
        "python.exe", "pythonw.exe", "py.exe", "pyw.exe", "node.exe", "dotnet.exe", "electron.exe", "wsl.exe", "wslg.exe", "bash.exe",
        // browsers and stores: their web apps and games start through them
        "chrome_proxy.exe", "chrome.exe", "msedge_proxy.exe", "msedge.exe", "brave.exe", "vivaldi.exe", "opera.exe", "firefox.exe", "pwahelper.exe",
        "steam.exe", "epicgameslauncher.exe", "dosbox.exe", "retroarch.exe",
    };

    private static readonly HashSet<string> GenericTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "app", "apps", "client", "desktop", "launcher", "setup", "installer", "uninstaller",
        "update", "updater", "helper", "service", "tool", "tools", "utility", "utilities",
        "microsoft", "windows", "google", "adobe", "intel", "nvidia", "program", "files",
        "software", "system", "bin", "core", "common", "x64", "x86", "64bit", "32bit",
    };

    internal static bool IsGenericName(string normalized) => GenericTokens.Contains(normalized);

    /// <summary>A program that starts other programs. Its path says nothing about which one is meant.</summary>
    private static bool IsHost(string exe) => exe.Length > 0 && GenericHostExes.Contains(Path.GetFileName(exe));

    public static bool IsValidPackageFullName(string? fullName) =>
        !string.IsNullOrWhiteSpace(fullName) && SafePackageFullNameRegex().IsMatch(fullName);

    public static string? DetectRevoPath()
    {
        foreach (var cand in new[]
        {
            Path.Combine(PcEdge.Folder(Environment.SpecialFolder.ProgramFiles), @"VS Revo Group\Revo Uninstaller\RevoUnin.exe"),
            Path.Combine(PcEdge.Folder(Environment.SpecialFolder.ProgramFilesX86), @"VS Revo Group\Revo Uninstaller\RevoUnin.exe"),
            Path.Combine(PcEdge.Folder(Environment.SpecialFolder.ProgramFiles), @"VS Revo Group\Revo Uninstaller Pro\RevoUninPro.exe"),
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
        if (expandedExe.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))   // a tidied shortcut: its folder is ours, not the program's
            expandedExe = ExpandClean(Catalog.ResolveShortcut(expandedExe).Target);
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

        var installed = ReadInstalled();
        var (entry, pathDiffers) = FindEntry(name, expandedExe, publisherHint, installed);
        if (entry is not null)
        {
            var home = entry.Location;
            bool named = home.Length > 0;
            if (!named && entry.Home.Length > 0)
            {
                // The entry names no folder. The one its icon or uninstaller is in counts only if it carries the program's name.
                var probe = new UninstallTargetInfo(entry.Name, entry.Publisher, "", entry.Home, entry.IconExe, "", "", entry.Hive, entry.KeyPath, false, true);
                named = new Ownership(probe, installed, []).NameIs(Path.GetFileName(entry.Home));
                if (named) home = entry.Home;
            }
            var found = new UninstallTargetInfo(
                DisplayName: entry.Name,
                Publisher: entry.Publisher,
                Version: entry.Version,
                InstallLocation: home,
                // In another place, the clicked exe is another copy. From here on it is about the registered one.
                ExePath: !string.IsNullOrWhiteSpace(expandedExe) && !pathDiffers ? expandedExe : entry.IconExe,
                UninstallCommand: entry.Uninstall,
                QuietUninstallCommand: entry.QuietUninstall,
                RegistryHive: entry.Hive,
                RegistryKeyPath: entry.KeyPath,
                NeedsAdmin: entry.Hive == "HKLM",
                FoundInRegistry: true,
                WingetId: validWingetId,
                PackageFullName: "",
                AppKind: "win32",
                LocationNamed: named,
                PathDiffers: pathDiffers);
            if (string.IsNullOrWhiteSpace(found.UninstallCommand) && string.IsNullOrWhiteSpace(found.QuietUninstallCommand))
            {
                var local = named && new Ownership(found, installed, []).NotItsFolder(home) is null ? FindLocalUninstallerExe(home) : "";
                if (!string.IsNullOrWhiteSpace(local))
                    return found with { UninstallCommand = $"\"{local}\"" };
                if (!string.IsNullOrWhiteSpace(validWingetId))
                    return found with { UninstallCommand = $"winget uninstall --id {validWingetId} -e", AppKind = "winget" };
            }
            return found;
        }

        // Not registered. The folder is only a candidate; Ownership decides whether it is offered.
        var fallbackLoc = exeDir;
        var unregistered = new UninstallTargetInfo(name, publisherHint, "", exeDir, expandedExe, "", "", "", "", false, false);
        var localUnins = exeDir.Length > 0 && !IsHost(expandedExe) && new Ownership(unregistered, installed, []).NotItsFolder(exeDir) is null
            ? FindLocalUninstallerExe(exeDir) : "";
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
            // WinGet IDs are attached to scan results by name. Unless the ID carries the name, the user is asked first.
            var normId = ProgramScanner.NormalizeName(validWingetId);
            var normName = ProgramScanner.NormalizeName(ProgramScanner.StripVersionSuffix(name));
            return new UninstallTargetInfo(
                DisplayName: normName.Length >= 3 && normId.Contains(normName) ? name : validWingetId,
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

    /// <summary>Everything Windows lists as installed, for this user and for all users.</summary>
    internal static List<InstalledEntry> ReadInstalled()
    {
        var list = new List<InstalledEntry>();
        foreach (var hiveName in new[] { "HKCU", "HKLM" })
        {
            foreach (var subPath in UninstallSubKeys)
            {
                try
                {
                    using var root = PcEdge.Hive(hiveName).OpenSubKey(subPath, writable: false);
                    if (root is null) continue;
                    foreach (var keyName in root.GetSubKeyNames())
                    {
                        try
                        {
                            using var sub = root.OpenSubKey(keyName, writable: false);
                            string S(string value) => (sub?.GetValue(value)?.ToString() ?? "").Trim();
                            var dn = S("DisplayName");
                            if (dn.Length == 0) continue;
                            var loc = ExpandClean(S("InstallLocation")).TrimEnd('\\');
                            if (loc.Length > 0 && File.Exists(loc)) loc = Path.GetDirectoryName(loc) ?? "";
                            if (PathGuard.Real(loc) is { Length: > 0 } real) loc = real;
                            list.Add(new InstalledEntry(hiveName, $@"{subPath}\{keyName}", dn, S("Publisher"), S("DisplayVersion"),
                                loc, CleanExeFromIcon(S("DisplayIcon")), S("UninstallString"), S("QuietUninstallString")));
                        }
                        catch (Exception ex) when (IsReadProblem(ex)) { }
                    }
                }
                catch (Exception ex) when (IsReadProblem(ex)) { }
            }
        }
        return list;
    }

    private static bool IsReadProblem(Exception ex) => ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException;

    /// <summary>
    /// The uninstall entry of the clicked program: the same name, or the folder its exe is in. Part of a name is never
    /// enough, and two equally good entries mean none. PathDiffers: the name fits, but the entry lives somewhere else.
    /// </summary>
    private static (InstalledEntry? Entry, bool PathDiffers) FindEntry(string name, string exe, string publisher, List<InstalledEntry> installed)
    {
        var plainName = ProgramScanner.NormalizeName(name);
        var shortName = ProgramScanner.NormalizeName(ProgramScanner.ShortName(name));
        var path = Path.IsPathRooted(exe) && !IsHost(exe) ? PathGuard.Real(exe) : "";

        var ranked = new List<(int Rank, int Depth, bool Elsewhere, InstalledEntry Entry)>();
        foreach (var e in installed)
        {
            bool inside = path.Length > 0 && PathGuard.IsInside(path, e.Location);
            bool inFolder = inside && !PathGuard.IsProtected(e.Location) &&
                // a game below steamapps is not Steam
                !path[e.Location.Length..].Contains(@"\steamapps\", StringComparison.OrdinalIgnoreCase);
            bool atPath = inFolder || (path.Length > 0 && PathGuard.Same(path, PathGuard.Real(e.IconExe)));
            bool elsewhere = path.Length > 0 && !atPath && !inside && e.Location.Length > 0;

            bool sameName = plainName.Length >= 2 && ProgramScanner.NormalizeName(e.Name) == plainName;
            // "Studio" fits "Studio 2.1" when it is the only Studio, but "Studio 1.0" does not.
            bool sameShortName = !sameName && plainName == shortName && shortName.Length >= 2 && !elsewhere &&
                ProgramScanner.NormalizeName(ProgramScanner.ShortName(e.Name)) == shortName;

            int rank = atPath && sameName ? 5 : atPath && sameShortName ? 4 : sameName ? 3 : atPath ? 2 : sameShortName ? 1 : 0;
            if (rank > 0) ranked.Add((rank, inFolder ? e.Location.Length : 0, elsewhere, e));
        }
        if (ranked.Count == 0) return (null, false);

        var best = ranked.OrderByDescending(r => r.Rank).ThenByDescending(r => r.Depth)
            .ThenByDescending(r => publisher.Length > 0 && r.Entry.Publisher.Contains(publisher, StringComparison.OrdinalIgnoreCase)).ToList();
        var first = best[0];
        bool unclear = best.Skip(1).Any(r => r.Rank == first.Rank && r.Depth == first.Depth &&
            !(r.Entry.Name.Equals(first.Entry.Name, StringComparison.OrdinalIgnoreCase) &&
              (r.Entry.Location.Length == 0 || first.Entry.Location.Length == 0 || PathGuard.Same(r.Entry.Location, first.Entry.Location))));
        return unclear ? (null, false) : (first.Entry, first.Elsewhere);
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

    public static IReadOnlyList<StartupEntryInfo> ScanAllStartupEntries()
    {
        var list = new List<StartupEntryInfo>();

        foreach (var (hive, hiveName) in new[] { (PcEdge.Hive("HKCU"), "HKCU"), (PcEdge.Hive("HKLM"), "HKLM") })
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
            PcEdge.Folder(Environment.SpecialFolder.Startup),
            PcEdge.Folder(Environment.SpecialFolder.CommonStartup),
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

    /// <summary>"I have started a restart of Windows." Only then is one cancelled: any other may be the user's own.</summary>
    private const int StartedRestart = 1641;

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

            var ps = Elevated.HelperTool("powershell")!;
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

            return await RunCapturedUninstallerAsync(psiAppx, "AppX package removed.", "AppX removal", ct)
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

            return await RunCapturedUninstallerAsync(psiWg, "WinGet uninstaller finished.", "WinGet uninstaller", ct)
                .ConfigureAwait(false);
        }

        var raw = preferQuiet && !string.IsNullOrWhiteSpace(target.QuietUninstallCommand)
            ? target.QuietUninstallCommand
            : target.UninstallCommand;

        if (string.IsNullOrWhiteSpace(raw))
            return (false, -1, false, "No built-in uninstaller command registered for this app.");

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

        if (!Path.IsPathRooted(exe))   // "MsiExec.exe /X{…}": the one in System32, whatever else PATH offers
        {
            var inSystem = Path.Combine(PcEdge.Folder(Environment.SpecialFolder.System), Path.GetExtension(exe).Length > 0 ? exe : exe + ".exe");
            if (File.Exists(inSystem)) exe = inSystem;
        }

        bool needAdmin = target.NeedsAdmin ||
            exe.StartsWith(PcEdge.Folder(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase) ||
            exe.StartsWith(PcEdge.Folder(Environment.SpecialFolder.ProgramFilesX86), StringComparison.OrdinalIgnoreCase);

        var psi = new ProcessStartInfo(exe)
        {
            Arguments = args,
            UseShellExecute = true,
            Verb = needAdmin ? "runas" : "",
        };

        try
        {
            using var proc = needAdmin ? PcEdge.StartElevated(psi) : Process.Start(psi);
            if (proc is null)
                return (false, -1, true, "Failed to start uninstaller.");

            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            if (proc.ExitCode == StartedRestart) RestartGuard.TryAbortPendingShutdownWithFallback();
            bool ok = proc.ExitCode is 0 or 3010 or StartedRestart;
            return (ok, proc.ExitCode, true, ok
                ? "Uninstaller finished."
                : $"Uninstaller exited with code {proc.ExitCode}. The program may still be installed.");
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

            if (proc.ExitCode == StartedRestart) RestartGuard.TryAbortPendingShutdownWithFallback();
            bool ok = proc.ExitCode is 0 or 3010 or StartedRestart;
            if (ok)
                return (true, proc.ExitCode, true, successMessage);

            var detail = !string.IsNullOrWhiteSpace(stderr) ? stderr.Trim() : stdout.Trim();
            if (detail.Length > 260) detail = detail[..260] + "...";
            var msg = string.IsNullOrWhiteSpace(detail)
                ? $"{toolLabel} exited with code {proc.ExitCode}. The program may still be installed."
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

    /// <summary>
    /// Looks for what this program left behind. Things are ticked only when the program is really gone and they are tied to it
    /// by its uninstall entry or its path. Never ticked: what was found by name alone, the user's own data, a folder that still
    /// holds a file, and a shortcut, startup entry or task that still opens something.
    /// </summary>
    /// <param name="knownExes">Other programs the launcher knows of, so that a folder they live in is left alone.</param>
    public static ScanReport Scan(UninstallTargetInfo target, IEnumerable<string>? knownExes = null)
    {
        var items = new List<ResidueItem>();
        var alone = new List<LeftAloneItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var installed = ReadInstalled();
        var shortcuts = ReadShortcuts();
        // A host such as python.exe counts as the program only when it lies in the program's own, named folder.
        bool host = IsHost(target.ExePath);
        var exe = Path.IsPathRooted(target.ExePath) && (!host || (target.LocationNamed && PathGuard.IsInside(target.ExePath, target.InstallLocation))) ? target.ExePath : "";
        var owner = new Ownership(target, installed, shortcuts.Select(s => s.Target).Concat(knownExes ?? []).ToList());
        bool gone = IsGone(target, exe, installed);
        bool tickLinks = gone && !host;   // what runs through a host may be the user's own script

        void Leave(LeftAloneItem item) { if (alone.All(a => !PathGuard.Same(a.Path, item.Path))) alone.Add(item); }

        void AddPath(string kind, string label, string path, bool ticked)
        {
            var clean = PathGuard.Real(path);
            bool isDir = Directory.Exists(clean);
            if (clean.Length == 0 || (!isDir && !File.Exists(clean)) || seen.Contains(clean)) return;
            if (isDir ? PathGuard.IsProtected(clean) : !PathGuard.IsShortcutFile(clean)) return;
            bool needAdmin = RequiresAdminToDelete(clean);
            if (needAdmin && !(isDir ? PathGuard.HelperMayRemoveFolder(clean) : PathGuard.IsShortcutFile(clean, forEveryone: true)))
            {
                Leave(new(clean, "deep"));
                return;
            }
            seen.Add(clean);
            if (!isDir)
            {
                items.Add(new ResidueItem($"{kind}:{clean}", kind, label, clean, new FileInfo(clean).Length, ticked, needAdmin));
                return;
            }
            // Whose files these are cannot be known: the user's, another program's, or rubbish.
            var inside = FolderContents.Of(clean, PcEdge.SizeCountLimit);
            items.Add(new ResidueItem($"{kind}:{clean}", kind, label, clean, inside.Bytes, ticked && inside.IsEmpty, needAdmin, !inside.Complete, inside.Files, inside.Names));
        }

        // 1. Its own folder. Store apps are removed by Windows itself.
        var home = "";
        if (target.InstallLocation.Length > 0 && Directory.Exists(target.InstallLocation) && target.AppKind != "appx" && (target.LocationNamed || !host))
        {
            if (owner.NotItsFolder(target.InstallLocation) is { } why) Leave(why);
            else
            {
                home = target.InstallLocation;
                AddPath("folder", "Install folder", home, ticked: gone && target.LocationNamed);
            }
        }
        else if (target.LocationNamed && target.FoundInRegistry && owner.NotItsFolder(target.InstallLocation) is null)
        {
            home = target.InstallLocation;   // already removed; shortcuts and startup entries may still point into it
        }

        // 2. Data folders that carry the program's name: the user's own data, so never ticked.
        var names = NamesOf(target, home);
        foreach (var (root, label) in new[]
        {
            (PcEdge.Folder(Environment.SpecialFolder.ApplicationData), "AppData (Roaming)"),
            (PcEdge.Folder(Environment.SpecialFolder.LocalApplicationData), "AppData (Local)"),
            (PcEdge.Folder(Environment.SpecialFolder.CommonApplicationData), "ProgramData"),
            (Path.Combine(PcEdge.Folder(Environment.SpecialFolder.LocalApplicationData), "Programs"), "Local Programs"),
        })
        {
            ScanMatchingAppFolders(root, label, target.Publisher, names, (lbl, dir) =>
            {
                if (PathGuard.Same(dir, home) || alone.Any(a => PathGuard.Same(a.Path, dir))) return;
                if (owner.NotItsData(dir) is { } why) Leave(why);
                else AddPath("appdata", lbl, dir, ticked: false);
            });
        }

        // 3. Startup entries: by path, or by name (never ticked)
        foreach (var st in ScanAllStartupEntries())
        {
            bool byPath = CommandStartsIn(st.Command, exe, home);
            if (!byPath && !names.Contains(ProgramScanner.NormalizeName(st.Name))) continue;
            if (!byPath && owner.SharesName(st.Name) is not null) continue;
            bool dead = tickLinks && byPath && StartsNothing(st.Command);
            if (st.Id.StartsWith("file:", StringComparison.Ordinal))
                AddPath("startup", $"Startup shortcut ({st.Name})", st.ValueNameOrFile, dead);
            else if (seen.Add(st.Id))
                items.Add(new ResidueItem(st.Id, "startup", $"Startup registry ({st.Name})", $@"{st.Location} :: {st.Name} = {st.Command}", 0, dead, st.Hive == "HKLM"));
        }

        // 4. Desktop and Start menu shortcuts that open it
        foreach (var (lnk, opens) in shortcuts)
        {
            if ((exe.Length > 0 && PathGuard.Same(opens, exe)) || PathGuard.IsInside(opens, home))
                AddPath("shortcut", $"Shortcut ({Path.GetFileNameWithoutExtension(lnk)})", lnk, tickLinks && IsMissing(opens));
        }

        // 5. Its uninstall entry, once the program is gone, and registry keys with its name
        if (gone && target.FoundInRegistry && installed.Any(e => e.Hive == target.RegistryHive && e.KeyPath.Equals(target.RegistryKeyPath, StringComparison.OrdinalIgnoreCase)))
        {
            items.Add(new ResidueItem($"regkey:{target.RegistryHive}:{target.RegistryKeyPath}", "registry", "Orphaned Uninstall registry key",
                $@"{target.RegistryHive}\{target.RegistryKeyPath}", 0, true, target.RegistryHive == "HKLM"));
        }
        ScanSoftwareRegistryKeys(target.Publisher, names, (id, name, path, requiresAdmin) =>
        {
            if (owner.SharesName(name) is { } other) Leave(new(path, "other", other));
            else if (IsAllowedRegistryKeyId(id) && seen.Add(id)) items.Add(new ResidueItem(id, "registry", path, path, 0, false, requiresAdmin));
        });

        // 6. Scheduled tasks that run it
        ScanScheduledTasks(home, exe, (file, relName, size, dead) =>
        {
            if (IsAllowedTaskFilePath(file) && seen.Add(file))
                items.Add(new ResidueItem($"task:{file}", "task", $"Scheduled Task ({relName})", file, size, tickLinks && dead, true));
        });

        return new ScanReport(items, alone, gone);
    }

    /// <summary>True only when there is proof: its entry or everything it points to has disappeared, and its exe with it.</summary>
    private static bool IsGone(UninstallTargetInfo t, string exe, List<InstalledEntry> installed)
    {
        if (t.AppKind == "appx") return t.PackageFullName.Length > 0 && !PcEdge.AppxInstalled(t.PackageFullName);
        if (exe.Length > 0 && File.Exists(exe)) return false;
        // On a drive that is not there right now, everything looks missing. That proves nothing.
        if (new[] { exe, t.InstallLocation }.Any(p => p.Length > 0 && !Directory.Exists(Path.GetPathRoot(p)))) return false;
        if (!t.FoundInRegistry) return exe.Length > 0;
        var entry = installed.FirstOrDefault(e => e.Hive == t.RegistryHive && e.KeyPath.Equals(t.RegistryKeyPath, StringComparison.OrdinalIgnoreCase));
        if (entry is null) return !installed.Any(e => IsSameProgram(e, t));
        // Still listed. An orphan only if everything the entry names is missing, its uninstaller first of all. Folders and icons in
        // an entry may be out of date, and a program removed through Steam or Windows Installer has no uninstaller of its own to look for.
        var uninstallers = new[] { entry.Uninstall, entry.QuietUninstall }.Where(c => c.Length > 0).Select(c => ParseCommandLine(c).Exe).ToList();
        bool Tells(string file) => Path.IsPathRooted(file) && Path.HasExtension(file) && !IsHost(file);   // no extension: a path without quotes, cut at a space
        if (uninstallers.Any(u => !Tells(u) || File.Exists(u))) return false;
        if (entry.IconExe.Length > 0 && File.Exists(entry.IconExe)) return false;
        if (entry.Location.Length > 0) return !Directory.Exists(entry.Location);
        return exe.Length > 0 && entry.IconExe.Length > 0 && uninstallers.Count > 0;
    }

    /// <summary>Another entry for the program whose own entry has disappeared: its "uninstaller" was an update, or it was installed again.</summary>
    private static bool IsSameProgram(InstalledEntry e, UninstallTargetInfo t)
    {
        static string Short(string name) => ProgramScanner.NormalizeName(ProgramScanner.ShortName(name));
        if (Short(e.Name) != Short(t.DisplayName)) return false;
        if (e.Home.Length == 0 || PathGuard.IsProtected(e.Home)) return e.Name.Equals(t.DisplayName, StringComparison.OrdinalIgnoreCase);   // no telling where it is
        return Directory.Exists(e.Home) && (t.InstallLocation.Length == 0 || PathGuard.Same(e.Home, t.InstallLocation) ||
            PathGuard.IsInside(e.Home, t.InstallLocation) || PathGuard.IsInside(t.InstallLocation, e.Home));
    }

    private static List<(string Lnk, string Target)> ReadShortcuts()
    {
        var list = new List<(string, string)>();
        foreach (var place in new[]
        {
            Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory,
            Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms,
        })
        {
            var dir = PcEdge.Folder(place);
            if (!Directory.Exists(dir)) continue;
            var all = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var lnk in Directory.EnumerateFiles(dir, "*.lnk", all))
            {
                try
                {
                    var opens = ExpandClean(Catalog.ResolveShortcut(lnk).Target);
                    if (Path.IsPathRooted(opens)) list.Add((lnk, opens));
                }
                catch (Exception ex) when (ex is COMException || IsReadProblem(ex)) { }
            }
        }
        return list;
    }

    public static IReadOnlyList<CleanOutcomeItem> CleanResidues(IReadOnlyList<ResidueItem> selected, string appName) =>
        CleanResiduesAsync(selected, appName).GetAwaiter().GetResult();

    /// <summary>
    /// Removes the chosen items. The registry is backed up first; if that fails, nothing at all is removed.
    /// Each item passes the same guard again here, whatever the list says.
    /// </summary>
    public static async Task<IReadOnlyList<CleanOutcomeItem>> CleanResiduesAsync(IReadOnlyList<ResidueItem> selected, string appName, CancellationToken ct = default)
    {
        var outcomes = new CleanOutcomeItem?[selected.Count];
        for (int i = 0; i < selected.Count; i++)
        {
            if (Refusal(selected[i], helper: false, appName) is { } why)
                outcomes[i] = new CleanOutcomeItem(selected[i].Id, selected[i].Kind, selected[i].Path, false, why);
        }

        var allowed = Enumerable.Range(0, selected.Count).Where(i => outcomes[i] is null).ToList();
        if (!BackupRegistry(allowed.Select(i => selected[i]).ToList(), appName, out var error))
        {
            Log.Info("clean uninstall stopped, no backup: " + error);
            foreach (var i in allowed) outcomes[i] = new CleanOutcomeItem(selected[i].Id, selected[i].Kind, selected[i].Path, false, BackupFailed);
            return outcomes.Select(o => o!).ToList();
        }

        var forHelper = new List<int>();
        foreach (var i in allowed)
        {
            var item = selected[i];
            if (!PcEdge.IsAdmin() && (item.RequiresAdmin || RequiresAdminForItem(item.Id, item.Kind, item.Path))) forHelper.Add(i);
            else outcomes[i] = Execute(item);
        }

        if (forHelper.Count > 0)
        {
            var results = await RunElevatedCleanBatchAsync(appName, forHelper.Select(i => ToManifest(selected[i])).ToList(), ct).ConfigureAwait(false);
            for (int j = 0; j < forHelper.Count; j++) outcomes[forHelper[j]] = results[j];
        }
        return outcomes.Select(o => o!).ToList();
    }

    private const string BackupFailed = "The backup could not be written, so nothing was removed.";
    private const string MoreFiles = "Left alone: it holds more files now than when the list was shown.";
    private const string Refused = "Left alone: Elauncher is not allowed to remove this.";

    /// <summary>Where the .reg and task backups go. Shown to the user after cleaning.</summary>
    public static string BackupDir => Path.Combine(Paths.LogsDir, "uninstall-backups");

    private static CleanManifestItem ToManifest(ResidueItem i) => new(i.Id, i.Kind, i.Label, i.Path, i.FileCount, i.SizeIsMinimum);

    internal static CleanOutcomeItem ExecuteCleanItemElevated(CleanManifestItem item, string appName = "")
    {
        var full = new ResidueItem(item.Id, item.Kind, item.Label, item.Path, 0, true, RequiresAdmin: true, item.SizeIsMinimum, item.FileCount);
        return Refusal(full, helper: true, appName) is { } why ? new CleanOutcomeItem(item.Id, item.Kind, item.Path, false, why) : Execute(full);
    }

    /// <summary>Null when this may be removed. The helper runs as administrator and accepts much less than the app itself.</summary>
    private static string? Refusal(ResidueItem item, bool helper, string appName)
    {
        if (item.Id.StartsWith("reg:", StringComparison.Ordinal))
            return IsAllowedRegistryValueId(item.Id) && (!helper || item.Id.StartsWith("reg:HKLM:", StringComparison.Ordinal)) ? null : Refused;
        if (item.Id.StartsWith("regkey:", StringComparison.Ordinal))
            return IsAllowedRegistryKeyId(item.Id) && (!helper || item.Id.StartsWith("regkey:HKLM:", StringComparison.Ordinal)) ? null : Refused;
        if (item.Id.StartsWith("switch:", StringComparison.Ordinal))
            return StartupSwitch.TryParse(item.Id, out var sw) && (!helper || sw.Hive == "HKLM") ? null : Refused;

        switch (item.Kind)
        {
            case "task":
                return IsAllowedTaskFilePath(item.Path) ? null : Refused;
            case "shortcut" or "startup":
                return PathGuard.IsShortcutFile(item.Path, forEveryone: helper) || IsMissing(item.Path) ? null : Refused;
            case "folder" or "appdata":
                if (helper ? !PathGuard.HelperMayRemoveFolder(item.Path) : PathGuard.IsProtected(item.Path)) return Refused;
                var inside = ReadInstalled().FirstOrDefault(e => Ownership.LivesIn(e, item.Path) &&
                    !(e.Name.Equals(appName, StringComparison.OrdinalIgnoreCase) && PathGuard.Same(e.Home, item.Path)));
                if (inside is not null) return $"Left alone: {inside.Name} is in this folder.";
                if (item.SizeIsMinimum || !Directory.Exists(item.Path)) return null;   // the user was told that there is more than was counted
                var now = FolderContents.Of(item.Path, PcEdge.SizeCountLimit);
                return now.Complete && now.Files <= item.FileCount ? null : MoreFiles;
            default:
                return Refused;
        }
    }

    private static bool IsMissing(string path) => PathGuard.Real(path).Length > 0 && !File.Exists(path) && !Directory.Exists(path);

    private static CleanOutcomeItem Execute(ResidueItem item)
    {
        var (ok, message) =
            item.Id.StartsWith("reg:", StringComparison.Ordinal) ? DeleteRegistryValueById(item.Id) :
            item.Id.StartsWith("regkey:", StringComparison.Ordinal) ? DeleteRegistryKeyById(item.Id) :
            item.Id.StartsWith("switch:", StringComparison.Ordinal) ? StartupSwitch.Apply(item.Id) :
            item.Kind == "task" ? RemoveTask(item.Path) :
            Recycle(item.Path);
        return new CleanOutcomeItem(item.Id, item.Kind, item.Path, ok, message);
    }

    private static (bool Ok, string Message) Recycle(string path)
    {
        if (IsMissing(path)) return (true, "Already removed.");
        var (ok, err) = PcEdge.Recycle(path);
        return (ok, ok && err.Length == 0 ? "Moved to Recycle Bin." : err);
    }

    private static (bool Ok, string Message) RemoveTask(string file)
    {
        try
        {
            Directory.CreateDirectory(BackupDir);
            var name = TaskName(file);
            var backup = Path.Combine(BackupDir, $"{DateTime.Now:yyyyMMdd-HHmmss}-task-{Store.Slug(name)}.xml");
            var (ok, err) = PcEdge.RemoveTask(name, backup);
            return (ok, ok ? "Scheduled task removed." : err);
        }
        catch (Exception ex) when (ex is COMException || IsReadProblem(ex)) { return (false, ex.Message); }
    }

    /// <summary>Asks Windows to start or stop running a program at sign-in, with the same on/off switch as Task Manager.</summary>
    public static async Task<(bool Ok, string Message)> SwitchStartupAsync(StartupEntryInfo entry, bool on, CancellationToken ct = default)
    {
        var id = StartupSwitch.IdFor(entry, on);
        if (id is null) return (false, "Windows has no on/off switch for this entry.");
        var item = new ResidueItem(id, "startup", entry.Name, entry.Name, 0, true, entry.Hive == "HKLM");
        var outcome = (await CleanResiduesAsync([item], entry.Name, ct).ConfigureAwait(false))[0];
        return (outcome.Ok, outcome.Message);
    }

    private static async Task<IReadOnlyList<CleanOutcomeItem>> RunElevatedCleanBatchAsync(
        string appName,
        IReadOnlyList<CleanManifestItem> batch,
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
            var payload = JsonSerializer.SerializeToUtf8Bytes(new CleanManifest(appName, batch), CleanJsonOptions);
            File.WriteAllBytes(manifestPath, payload);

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
            // The list lies where other programs can write. The helper acts only on the exact bytes approved here.
            psi.ArgumentList.Add("--sha256");
            psi.ArgumentList.Add(Convert.ToHexString(SHA256.HashData(payload)));

            using var proc = PcEdge.StartElevated(psi);
            if (proc is null)
                return batch.Select(b => new CleanOutcomeItem(b.Id, b.Kind, b.Path, false, "Failed to start elevated helper.")).ToList();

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

    internal static bool IsProtectedPath(string? path) => PathGuard.IsProtected(path);

    private static string TasksRoot => Path.Combine(PcEdge.Folder(Environment.SpecialFolder.Windows), "System32", "Tasks");

    /// <summary>The name Task Scheduler knows a task file by.</summary>
    private static string TaskName(string file) => "\\" + Path.GetFullPath(file)[(TasksRoot.Length + 1)..];

    internal static bool IsAllowedTaskFilePath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath) || !Path.IsPathFullyQualified(rawPath) || rawPath.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        try
        {
            var tasksRoot = TasksRoot + "\\";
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
        int c2 = c1 < 0 ? -1 : rest.IndexOf(':', c1 + 1);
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
            id.StartsWith("switch:HKLM:", StringComparison.OrdinalIgnoreCase) ||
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
            PcEdge.Folder(Environment.SpecialFolder.ProgramFiles),
            PcEdge.Folder(Environment.SpecialFolder.ProgramFilesX86),
            PcEdge.Folder(Environment.SpecialFolder.CommonApplicationData),
            PcEdge.Folder(Environment.SpecialFolder.CommonPrograms),
            PcEdge.Folder(Environment.SpecialFolder.CommonDesktopDirectory),
            Path.Combine(PcEdge.Folder(Environment.SpecialFolder.Windows), "System32", "Tasks"),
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

    /// <summary>Whether the program a startup command names is certainly missing.</summary>
    private static bool StartsNothing(string command)
    {
        var (program, _) = ParseCommandLine(command);
        // Without quotes, only ".exe" shows where the path ends. If that is unclear, it may well start something.
        return (command.TrimStart().StartsWith('"') || program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) && IsMissing(program);
    }

    /// <summary>Whether a startup command runs the program itself or something in its folder.</summary>
    private static bool CommandStartsIn(string command, string exe, string home)
    {
        var (program, _) = ParseCommandLine(command);
        return (exe.Length > 0 && PathGuard.Same(program, exe)) || PathGuard.IsInside(program, home);
    }

    /// <summary>The names, normalised, under which this program may have left things: its own, and that of its own folder.</summary>
    private static HashSet<string> NamesOf(UninstallTargetInfo target, string home)
    {
        var names = new HashSet<string>
        {
            ProgramScanner.NormalizeName(target.DisplayName),
            ProgramScanner.NormalizeName(ProgramScanner.ShortName(target.DisplayName)),
        };
        if (home.Length > 0) names.Add(ProgramScanner.NormalizeName(Path.GetFileName(home)));
        names.RemoveWhere(n => n.Length < 4 || GenericTokens.Contains(n));
        return names;
    }

    private static void ScanMatchingAppFolders(string rootDir, string label, string publisher, HashSet<string> names, Action<string, string> onHit)
    {
        if (names.Count == 0 || !Directory.Exists(rootDir)) return;
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(rootDir))
            {
                var leaf = Path.GetFileName(dir);
                if (names.Contains(ProgramScanner.NormalizeName(leaf)))
                {
                    onHit($"{label}: {leaf}", dir);
                    continue;
                }
                if (!IsPublisherName(leaf, publisher)) continue;
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    var subLeaf = Path.GetFileName(sub);
                    if (names.Contains(ProgramScanner.NormalizeName(subLeaf))) onHit($"{label}: {leaf}\\{subLeaf}", sub);
                }
            }
        }
        catch (Exception ex) when (IsReadProblem(ex)) { }
    }

    private static bool IsPublisherName(string name, string publisher)
    {
        var n = ProgramScanner.NormalizeName(name);
        return n.Length >= 2 && (n == ProgramScanner.NormalizeName(publisher) || n == Ownership.Company(publisher));
    }

    private static void ScanSoftwareRegistryKeys(string publisher, HashSet<string> names, Action<string, string, string, bool> onHit)
    {
        if (names.Count == 0) return;
        foreach (var (hiveName, rootPath) in new[] { ("HKCU", "Software"), ("HKLM", "SOFTWARE"), ("HKLM", @"SOFTWARE\WOW6432Node") })
        {
            void Hit(string path, string name) => onHit($"regkey:{hiveName}:{path}", name, $@"{hiveName}\{path}", hiveName == "HKLM");
            try
            {
                using var sw = PcEdge.Hive(hiveName).OpenSubKey(rootPath, writable: false);
                if (sw is null) continue;
                foreach (var subName in sw.GetSubKeyNames())
                {
                    if (ReservedRegistryRoots.Contains(subName)) continue;
                    if (names.Contains(ProgramScanner.NormalizeName(subName)))
                    {
                        Hit($@"{rootPath}\{subName}", subName);
                        continue;
                    }
                    if (!IsPublisherName(subName, publisher)) continue;
                    using var pubKey = sw.OpenSubKey(subName, writable: false);
                    foreach (var child in pubKey?.GetSubKeyNames() ?? [])
                        if (names.Contains(ProgramScanner.NormalizeName(child))) Hit($@"{rootPath}\{subName}\{child}", child);
                }
            }
            catch (Exception ex) when (IsReadProblem(ex)) { }
        }
    }

    private static void ScanScheduledTasks(string installLoc, string exePath, Action<string, string, long, bool> onHit)
    {
        var tasksRoot = TasksRoot;
        if (!Directory.Exists(tasksRoot) || (installLoc.Length == 0 && exePath.Length == 0)) return;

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
                        if (!TaskXmlReferencesTarget(file, exePath, installLoc, out bool dead)) continue;

                        onHit(file, file[(tasksRoot.Length + 1)..], fi.Length, dead);
                    }
                    catch { }
                }
            }
            catch { }
        }
    }

    /// <param name="dead">Everything the task runs belongs to the program and is missing.</param>
    private static bool TaskXmlReferencesTarget(string xmlFile, string exePath, string installLoc, out bool dead)
    {
        bool Belongs(string file) => PathGuard.Same(file, exePath) || PathGuard.Same(file, installLoc) || PathGuard.IsInside(file, installLoc);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        };
        using var fs = new FileStream(xmlFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = XmlReader.Create(fs, settings);
        var doc = XDocument.Load(reader);

        var runs = doc.Descendants().Where(e => e.Name.LocalName == "Command").Select(e => Catalog.Expand((e.Value ?? "").Trim()).Trim().Trim('"')).Where(c => c.Length > 0).ToList();
        dead = runs.All(c => Belongs(c) && IsMissing(c)) && !doc.Descendants().Any(e => e.Name.LocalName == "ComHandler");
        return runs.Any(Belongs);
    }

    /// <summary>Exports every registry key the items touch. False if one export is missing or empty: then nothing may be removed.</summary>
    internal static bool BackupRegistry(IReadOnlyList<ResidueItem> items, string appName, out string error)
    {
        error = "";
        var keys = new List<string>();
        foreach (var item in items)
        {
            if (!TryExtractHiveAndSubKey(item.Id, out var hiveName, out var subKey)) continue;
            var full = $@"{hiveName}\{subKey}";
            if (!keys.Contains(full, StringComparer.OrdinalIgnoreCase)) keys.Add(full);
        }
        if (keys.Count == 0) return true;

        try
        {
            Directory.CreateDirectory(BackupDir);
            var name = $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}-{Store.Slug(string.IsNullOrWhiteSpace(appName) ? "app" : appName)}";
            var log = new StringBuilder($"# Registry backup before Clean Uninstall of {appName}, {DateTime.Now:O}\r\n# To undo, double-click the .reg files.\r\n");
            for (int i = 0; i < keys.Count; i++)
            {
                using (var there = PcEdge.Hive(keys[i][..4]).OpenSubKey(keys[i][5..], writable: false))
                    if (there is null) continue;   // nothing to lose
                var file = Path.Combine(BackupDir, $"{name}-{i + 1:D2}.reg");
                if (!PcEdge.ExportKey(keys[i], file) || !File.Exists(file) || new FileInfo(file).Length == 0)
                {
                    error = "export failed: " + keys[i];
                    return false;
                }
                log.Append($"{keys[i]}\t->\t{Path.GetFileName(file)}\r\n");
            }
            File.WriteAllText(Path.Combine(BackupDir, name + ".txt"), log.ToString(), new UTF8Encoding(false));
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException || IsReadProblem(ex))
        {
            error = ex.Message;
            return false;
        }
    }

    private static bool TryExtractHiveAndSubKey(string id, out string hiveName, out string subKey)
    {
        hiveName = "";
        subKey = "";
        if (id.StartsWith("reg:", StringComparison.OrdinalIgnoreCase))
        {
            var rest = id["reg:".Length..];
            int c1 = rest.IndexOf(':');
            int c2 = c1 < 0 ? -1 : rest.IndexOf(':', c1 + 1);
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
            int c2 = c1 < 0 ? -1 : rest.IndexOf(':', c1 + 1);
            if (c1 <= 0 || c2 <= c1) return (false, "Invalid registry value id.");
            var hiveName = rest[..c1];
            var subPath = rest[(c1 + 1)..c2];
            var valName = rest[(c2 + 1)..];
            var hive = PcEdge.Hive(hiveName);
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
            var hive = PcEdge.Hive(hiveName);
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

    private static string ExpandClean(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        return PathGuard.WithoutPrefix(Catalog.Expand(raw).Trim().Trim('"'));
    }

    private static string CleanExeFromIcon(string raw)
    {
        var s = ExpandClean(raw);
        if (string.IsNullOrEmpty(s)) return "";
        int comma = s.LastIndexOf(',');
        if (comma > 0 && int.TryParse(s[(comma + 1)..].Trim(), out _)) s = s[..comma].Trim().Trim('"');
        return s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s : "";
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
}
