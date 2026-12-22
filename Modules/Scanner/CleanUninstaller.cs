using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;
using Microsoft.Win32;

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
    bool FoundInRegistry);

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

internal static class CleanUninstaller
{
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

    private static readonly HashSet<string> GenericTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "app", "apps", "client", "desktop", "launcher", "setup", "installer", "uninstaller",
        "update", "updater", "helper", "service", "tool", "tools", "utility", "utilities",
        "microsoft", "windows", "google", "adobe", "intel", "nvidia", "program", "files",
        "software", "system", "bin", "core", "common", "x64", "x86", "64bit", "32bit",
    };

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

    public static UninstallTargetInfo InspectTarget(string name, string exePath, string publisherHint = "")
    {
        var expandedExe = ExpandClean(exePath);
        var exeDir = (!string.IsNullOrWhiteSpace(expandedExe) && File.Exists(expandedExe))
            ? (Path.GetDirectoryName(expandedExe) ?? "")
            : "";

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
                                    FoundInRegistry: true);
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }

        if (best is not null && bestScore >= 40)
            return best;

        var fallbackLoc = InferAppFolder(name, exeDir);
        return new UninstallTargetInfo(
            DisplayName: name,
            Publisher: publisherHint,
            Version: "",
            InstallLocation: fallbackLoc,
            ExePath: expandedExe,
            UninstallCommand: FindLocalUninstallerExe(fallbackLoc),
            QuietUninstallCommand: "",
            RegistryHive: "",
            RegistryKeyPath: "",
            NeedsAdmin: fallbackLoc.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase),
            FoundInRegistry: false);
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
        var raw = preferQuiet && !string.IsNullOrWhiteSpace(target.QuietUninstallCommand)
            ? target.QuietUninstallCommand
            : target.UninstallCommand;

        if (string.IsNullOrWhiteSpace(raw))
            return (false, -1, false, "No built-in uninstaller command registered for this app — use Scan residues.");

        var (exe, args) = ParseCommandLine(raw);
        if (string.IsNullOrWhiteSpace(exe))
            return (false, -1, false, "Could not parse uninstaller command.");

        if (Path.GetFileName(exe).Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase))
        {
            args = NormalizeMsiUninstallArgs(args, preferQuiet);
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
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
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

        void AddPathItem(string kind, string label, string path, bool checkedDefault)
        {
            var clean = NormalizeFullPath(path);
            if (string.IsNullOrEmpty(clean) || IsProtectedPath(clean)) return;
            if (!seenPaths.Add(clean)) return;

            bool isDir = Directory.Exists(clean);
            bool isFile = !isDir && File.Exists(clean);
            if (!isDir && !isFile) return;

            long size = isDir ? SafeDirSize(clean) : new FileInfo(clean).Length;
            bool needAdmin = RequiresAdminToDelete(clean);
            results.Add(new ResidueItem(
                Id: $"{kind}:{clean}",
                Kind: kind,
                Label: label,
                Path: clean,
                SizeBytes: size,
                CheckedByDefault: checkedDefault,
                RequiresAdmin: needAdmin));
        }

        // 1. Install directory (strictly guarded)
        if (!string.IsNullOrWhiteSpace(target.InstallLocation) && Directory.Exists(target.InstallLocation))
        {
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
            else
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

        // 5. Uninstall key (if exe/install folder is already missing) & HKCU\Software\<App>
        bool appGone = !File.Exists(target.ExePath) && !Directory.Exists(target.InstallLocation);
        if (target.FoundInRegistry && !string.IsNullOrWhiteSpace(target.RegistryKeyPath))
        {
            results.Add(new ResidueItem(
                Id: $"regkey:{target.RegistryHive}:{target.RegistryKeyPath}",
                Kind: "registry",
                Label: appGone ? "Orphaned Uninstall registry key" : "Uninstall registry key",
                Path: $@"{target.RegistryHive}\{target.RegistryKeyPath}",
                SizeBytes: 0,
                CheckedByDefault: appGone,
                RequiresAdmin: target.RegistryHive == "HKLM"));
        }

        ScanSoftwareRegistryKeys(target.DisplayName, target.Publisher, appTokens, (id, label, path) =>
        {
            results.Add(new ResidueItem(id, "registry", label, path, 0, CheckedByDefault: true, RequiresAdmin: false));
        });

        return results;
    }

    public static IReadOnlyList<CleanOutcomeItem> CleanResidues(
        IReadOnlyList<ResidueItem> selected,
        string appName)
    {
        var outcomes = new List<CleanOutcomeItem>();
        BackupRegistryTargets(selected, appName);

        foreach (var item in selected)
        {
            if (item.Kind is "folder" or "appdata" or "shortcut" || item.Id.StartsWith("file:", StringComparison.Ordinal))
            {
                var targetPath = item.Id.StartsWith("file:", StringComparison.Ordinal) ? item.Id["file:".Length..] : item.Path;
                if (IsProtectedPath(targetPath))
                {
                    outcomes.Add(new CleanOutcomeItem(item.Id, item.Kind, targetPath, false, "Refused protected system path."));
                    continue;
                }
                var (ok, err) = Native.MoveToRecycleBin(targetPath);
                if (ok)
                {
                    outcomes.Add(new CleanOutcomeItem(item.Id, item.Kind, targetPath, true, "Moved to Recycle Bin."));
                }
                else
                {
                    outcomes.Add(new CleanOutcomeItem(item.Id, item.Kind, targetPath, false,
                        item.RequiresAdmin ? $"Needs administrator permission ({err})." : err));
                }
                continue;
            }

            if (item.Id.StartsWith("reg:", StringComparison.Ordinal))
            {
                var (ok, msg) = DeleteRegistryValueById(item.Id);
                outcomes.Add(new CleanOutcomeItem(item.Id, item.Kind, item.Path, ok, msg));
                continue;
            }

            if (item.Id.StartsWith("regkey:", StringComparison.Ordinal))
            {
                var (ok, msg) = DeleteRegistryKeyById(item.Id);
                outcomes.Add(new CleanOutcomeItem(item.Id, item.Kind, item.Path, ok, msg));
            }
        }

        return outcomes;
    }

    public static (bool Ok, string Message) DisableStartupEntry(StartupEntryInfo entry)
    {
        if (entry.Id.StartsWith("file:", StringComparison.Ordinal))
        {
            var (ok, err) = Native.MoveToRecycleBin(entry.ValueNameOrFile);
            return ok ? (true, $"Startup shortcut moved to Recycle Bin.") : (false, err);
        }
        if (entry.Id.StartsWith("reg:", StringComparison.Ordinal))
        {
            return DeleteRegistryValueById(entry.Id);
        }
        return (false, "Unsupported startup entry.");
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

        int exeIdx = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
        {
            int end = exeIdx + 4;
            return (s[..end].Trim(), s[end..].Trim());
        }

        int space = s.IndexOf(' ');
        if (space > 0)
            return (s[..space].Trim(), s[(space + 1)..].Trim());
        return (s, "");
    }

    private static string NormalizeMsiUninstallArgs(string args, bool quiet)
    {
        var updated = RegexReplaceMsi(args);
        if (quiet && !updated.Contains("/quiet", StringComparison.OrdinalIgnoreCase) && !updated.Contains("/q", StringComparison.OrdinalIgnoreCase))
            updated += " /passive /norestart";
        else if (!updated.Contains("/norestart", StringComparison.OrdinalIgnoreCase))
            updated += " /norestart";
        return updated.Trim();
    }

    private static string RegexReplaceMsi(string args) =>
        System.Text.RegularExpressions.Regex.Replace(args, @"/I(?=\{)", "/X", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    internal static bool IsProtectedPath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return true;
        string full;
        try { full = Path.GetFullPath(rawPath).TrimEnd('\\'); }
        catch { return true; }

        if (full.Length <= 3) return true; // drive root like C:\

        var protectedSet = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages"),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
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
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps"),
        };

        foreach (var p in protectedSet)
        {
            if (!string.IsNullOrWhiteSpace(p) &&
                full.Equals(Path.GetFullPath(p).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool RequiresAdminToDelete(string path)
    {
        foreach (var root in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
        })
        {
            if (!string.IsNullOrWhiteSpace(root) && path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return true;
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
        Action<string, string, string> onHit)
    {
        var normApp = ProgramScanner.NormalizeName(ProgramScanner.StripVersionSuffix(displayName));
        if (normApp.Length < 4 || GenericTokens.Contains(normApp)) return;

        try
        {
            using var sw = Registry.CurrentUser.OpenSubKey("Software", writable: false);
            if (sw is null) return;
            foreach (var subName in sw.GetSubKeyNames())
            {
                if (subName is "Microsoft" or "Classes" or "Policies" or "Clients" or "RegisteredApplications" or "Wow6432Node")
                    continue;
                var normSub = ProgramScanner.NormalizeName(subName);
                if (normSub == normApp || tokens.Any(t => ProgramScanner.NormalizeName(t) == normSub))
                {
                    onHit($@"regkey:HKCU:Software\{subName}", $"HKCU\\Software\\{subName}", $@"HKCU\Software\{subName}");
                    continue;
                }
                if (!string.IsNullOrWhiteSpace(publisher) && ProgramScanner.NormalizeName(publisher) == normSub)
                {
                    using var pubKey = sw.OpenSubKey(subName, writable: false);
                    if (pubKey is null) continue;
                    foreach (var child in pubKey.GetSubKeyNames())
                    {
                        if (ProgramScanner.NormalizeName(child) == normApp)
                            onHit($@"regkey:HKCU:Software\{subName}\{child}", $"HKCU\\Software\\{subName}\\{child}", $@"HKCU\Software\{subName}\{child}");
                    }
                }
            }
        }
        catch { }
    }

    private static void BackupRegistryTargets(IReadOnlyList<ResidueItem> items, string appName)
    {
        var regItems = items.Where(i => i.Kind is "registry" || i.Id.StartsWith("reg:", StringComparison.Ordinal)).ToList();
        if (regItems.Count == 0) return;

        try
        {
            var dir = Path.Combine(Paths.LogsDir, "uninstall-backups");
            Directory.CreateDirectory(dir);
            var safe = Store.Slug(appName);
            var file = Path.Combine(dir, $"{DateTime.Now:yyyyMMdd-HHmmss}-{safe}.txt");
            var sb = new StringBuilder();
            sb.AppendLine($"# Backup log before Clean Uninstall of {appName} at {DateTime.Now:O}");
            foreach (var r in regItems)
                sb.AppendLine($"{r.Kind}\t{r.Path}");
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
        }
        catch { }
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
            var hive = hiveName == "HKLM" ? Registry.LocalMachine : Registry.CurrentUser;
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
            var hive = hiveName == "HKLM" ? Registry.LocalMachine : Registry.CurrentUser;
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
