using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using SF = System.Environment.SpecialFolder;

namespace EmilyLauncher.Core;

/// <summary>
/// The one answer to "may anything here ever be removed?", used by the app and by its administrator helper.
/// It works on the real path: links, short names (PROGRA~1) and substituted drives are resolved first.
/// Everything it cannot be sure about counts as protected.
/// </summary>
internal static class PathGuard
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, uint size, uint flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern string SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token);

    private static readonly Guid DownloadsId = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>The path as Windows really sees it, or "" for a network, device, relative or otherwise unclear path.
    /// A link as the last part stays the link itself, because removing it removes only the link.</summary>
    public static string Real(string? raw)
    {
        var full = Plain(raw);
        if (full.Length == 0 || (!File.Exists(full) && !Directory.Exists(full))) return full;

        const uint shareAll = 7, openExisting = 3, backupSemantics = 0x02000000, openReparsePoint = 0x00200000;
        using var h = CreateFile(full, 0, shareAll, IntPtr.Zero, openExisting, backupSemantics | openReparsePoint, IntPtr.Zero);
        if (h.IsInvalid) return "";
        var sb = new StringBuilder(1024);
        uint n = GetFinalPathNameByHandle(h, sb, (uint)sb.Capacity, 0);
        if (n == 0 || n >= sb.Capacity) return "";
        var real = sb.ToString();
        return Plain(real.StartsWith(@"\\?\", StringComparison.Ordinal) ? real[4..] : real);   // "\\?\UNC\…" fails Plain, as it should
    }

    private static string Plain(string? raw)
    {
        var s = (raw ?? "").Trim();
        if (s.Length < 3 || !char.IsAsciiLetter(s[0]) || s[1] != ':' || s[2] is not ('\\' or '/')) return "";
        if (s.IndexOfAny(['*', '?', '"', '<', '>', '|']) >= 0 || s.IndexOf(':', 2) >= 0) return "";
        try
        {
            var full = Path.GetFullPath(s);
            return full.Length > 3 ? full.TrimEnd('\\') : full;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return ""; }
    }

    /// <summary>"\\?\C:\App" is C:\App. For reading what installers wrote; what is to be removed never may be spelled like that.</summary>
    public static string WithoutPrefix(string path) =>
        path.Length > 6 && path[0] == '\\' && path[3] == '\\' && path[1..3] is @"\?" or @"\." or "??" && path[5] == ':' ? path[4..] : path;

    public static bool IsInside(string path, string folder) =>
        folder.Length > 0 && path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    public static bool Same(string a, string b) =>
        a.Length > 0 && a.TrimEnd('\\').Equals(b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    public static bool IsProtected(string? raw)
    {
        var real = Real(raw);
        if (real.Length <= 3) return true;   // unclear, or a drive itself
        var given = Plain(raw);

        foreach (var path in new[] { real, given })
        {
            var parts = path.Split('\\');
            if (SystemNamesOnAnyDrive.Contains(parts[1])) return true;
            if (Closed().Any(c => Same(path, c) || IsInside(path, c))) return true;
            // a known folder itself, or anything that contains one
            if (Closed().Concat(Shared()).Any(k => Same(path, k) || IsInside(k, path))) return true;

            var profile = PcEdge.Folder(SF.UserProfile);
            var users = Path.GetDirectoryName(profile.TrimEnd('\\')) ?? "";
            if (IsInside(path, users) && !IsInside(path, profile)) return true;                      // somebody else's
            if (IsInside(path, profile) && path[(profile.TrimEnd('\\').Length + 1)..].StartsWith('.')) return true;   // .ssh, .cargo, …
        }
        return false;
    }

    /// <summary>A shortcut file on the desktop or in the Start menu, which are otherwise protected places.</summary>
    public static bool IsShortcutFile(string? raw, bool forEveryone = false)
    {
        var real = Real(raw);
        if (real.Length == 0 || !File.Exists(real) || IsLink(real)) return false;
        if (Path.GetExtension(real).ToLowerInvariant() is not (".lnk" or ".url")) return false;
        SF[] places = forEveryone
            ? [SF.CommonStartMenu, SF.CommonPrograms, SF.CommonStartup, SF.CommonDesktopDirectory]
            : [SF.StartMenu, SF.Programs, SF.Startup, SF.DesktopDirectory, SF.CommonStartMenu, SF.CommonPrograms, SF.CommonStartup, SF.CommonDesktopDirectory];
        return places.Select(PcEdge.Folder).Any(p => IsInside(real, p) || IsInside(real, Real(p)));
    }

    /// <summary>
    /// The only folders the administrator helper removes: a program's folder directly in Program Files or ProgramData, or
    /// one level deeper (Vendor\App) in Program Files. Not deeper in ProgramData: any program may replace folders there.
    /// </summary>
    public static bool HelperMayRemoveFolder(string? raw)
    {
        var path = Plain(raw);
        if (path.Length == 0 || !path.Equals(raw, StringComparison.OrdinalIgnoreCase) || !Same(path, Real(path))) return false;
        if (!Directory.Exists(path) || IsLink(path) || IsProtected(path)) return false;
        var parent = Path.GetDirectoryName(path) ?? "";
        var above = Path.GetDirectoryName(parent) ?? "";
        string[] programs = [PcEdge.Folder(SF.ProgramFiles), PcEdge.Folder(SF.ProgramFilesX86)];
        return programs.Any(p => Same(parent, p) || Same(above, p)) || Same(parent, PcEdge.Folder(SF.CommonApplicationData));
    }

    private static bool IsLink(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    private static readonly HashSet<string> SystemNamesOnAnyDrive = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "Windows.old", "$Recycle.Bin", "$WinREAgent", "System Volume Information", "Recovery", "Boot", "EFI", "PerfLogs",
    };

    /// <summary>Nothing in here is ever removed.</summary>
    private static IEnumerable<string> Closed()
    {
        var list = new List<string> { PcEdge.Folder(SF.Windows), PcEdge.Folder(SF.CommonProgramFiles), PcEdge.Folder(SF.CommonProgramFilesX86), Paths.DataDir, Paths.LocalDir };
        foreach (var programs in new[] { SF.ProgramFiles, SF.ProgramFilesX86 })
            foreach (var name in new[]
            {
                "WindowsApps", "ModifiableWindowsApps", "Microsoft", "Common Files", "Windows NT", "Windows Defender",
                "Windows Defender Advanced Threat Protection", "Windows Security", "Windows Mail", "Windows Media Player", "Windows Multimedia Platform",
                "Windows Photo Viewer", "Windows Portable Devices", "Windows Sidebar", "WindowsPowerShell", "Internet Explorer", "Microsoft Update Health Tools",
                "Uninstall Information", "InstallShield Installation Information", "Reference Assemblies", "MSBuild", "dotnet",
                "Windows Kits", "Microsoft SDKs", "Microsoft.NET", "Hyper-V", "WSL", "PackageManagement", "IIS",
            })
                list.Add(Path.Combine(PcEdge.Folder(programs), name));
        foreach (var name in new[] { "Microsoft", "Package Cache", "Packages", "USOShared", "USOPrivate", "ssh", "SoftwareDistribution", "Windows App Certification Kit" })
            list.Add(Path.Combine(PcEdge.Folder(SF.CommonApplicationData), name));
        list.Add(Path.Combine(PcEdge.Folder(SF.ApplicationData), "Microsoft"));
        list.Add(Path.Combine(PcEdge.Folder(SF.LocalApplicationData), "Microsoft"));
        list.Add(Path.Combine(PcEdge.Folder(SF.LocalApplicationData), "Packages"));
        return WithReal(list);
    }

    /// <summary>Places many programs or the user's own files share. A program's folder may be in them, but never is one of them.</summary>
    private static IEnumerable<string> Shared()
    {
        var list = new[]
        {
            SF.ProgramFiles, SF.ProgramFilesX86, SF.CommonApplicationData, SF.ApplicationData, SF.LocalApplicationData, SF.UserProfile,
            SF.DesktopDirectory, SF.CommonDesktopDirectory, SF.MyDocuments, SF.MyPictures, SF.MyMusic, SF.MyVideos,
            SF.StartMenu, SF.Programs, SF.Startup, SF.CommonStartMenu, SF.CommonPrograms, SF.CommonStartup,
        }.Select(PcEdge.Folder).ToList();
        list.Add(Path.Combine(PcEdge.Folder(SF.LocalApplicationData), "Programs"));
        list.Add(Path.Combine(PcEdge.Folder(SF.LocalApplicationData), "Temp"));
        foreach (var name in new[] { "Downloads", "Documents", "Desktop", "Pictures", "Music", "Videos", "Saved Games", "Contacts", "Favorites", "Links", "Searches", "3D Objects", "OneDrive", @"AppData\LocalLow" })
            list.Add(Path.Combine(PcEdge.Folder(SF.UserProfile), name));
        foreach (var name in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
            list.Add(Environment.GetEnvironmentVariable(name) ?? "");
        try { list.Add(SHGetKnownFolderPath(DownloadsId, 0, IntPtr.Zero)); } catch (Exception ex) when (ex is COMException or IOException) { }
        return WithReal(list);
    }

    // A known folder can itself be a link (AppData moved to another drive), so both spellings count.
    private static IEnumerable<string> WithReal(IEnumerable<string> folders) =>
        folders.Where(f => !string.IsNullOrWhiteSpace(f)).SelectMany(f => new[] { f.TrimEnd('\\'), Real(f) }).Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);
}
