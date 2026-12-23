using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Scanner;

/// <summary>One program as Windows lists it under Installed apps.</summary>
internal sealed record InstalledEntry(
    string Hive, string KeyPath, string Name, string Publisher, string Version, string Location, string IconExe, string Uninstall, string QuietUninstall)
{
    /// <summary>The folder it lives in: the one it names, else the one its icon or uninstaller is in.</summary>
    public string Home => Location.Length > 0 ? Location
        : IconExe.Length > 0 ? Path.GetDirectoryName(IconExe) ?? ""
        : UninstallerFolder;

    public string UninstallerFolder
    {
        get
        {
            var (exe, _) = CleanUninstaller.ParseCommandLine(Uninstall);
            exe = PathGuard.WithoutPrefix(exe);
            return Path.IsPathRooted(exe) ? Path.GetDirectoryName(exe) ?? "" : "";
        }
    }
}

/// <summary>Why something was not offered. <paramref name="Reason"/> is a word the page turns into a sentence.</summary>
public sealed record LeftAloneItem(string Path, string Reason, string Other = "");

/// <summary>
/// The one answer to "does this folder or registry key belong to the program being removed?".
/// When it is not sure, the answer is no, with the reason.
/// </summary>
internal sealed partial class Ownership(UninstallTargetInfo target, IReadOnlyList<InstalledEntry> installed, IReadOnlyList<string> otherExes)
{
    [GeneratedRegex(@"[\s\-_.]+v?\d+(\.\d+)*([\s\-_.].*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FolderVersion();

    private static readonly HashSet<string> LegalForms = new(StringComparer.OrdinalIgnoreCase)
        { "inc", "llc", "ltd", "limited", "corp", "corporation", "gmbh", "co", "company", "sa", "srl", "bv", "ab", "ag", "oy", "as", "pty", "plc", "incorporated" };

    private readonly string _app = Norm(ProgramScanner.ShortName(target.DisplayName));
    private readonly List<InstalledEntry> _others = installed.Where(e => !IsTarget(e, target)).ToList();

    private static string Norm(string s) => ProgramScanner.NormalizeName(s);

    /// <summary>Its own entry, or the same program listed twice. The same name in another folder is another copy.</summary>
    public static bool IsTarget(InstalledEntry e, UninstallTargetInfo t) =>
        (e.Hive == t.RegistryHive && e.KeyPath.Equals(t.RegistryKeyPath, StringComparison.OrdinalIgnoreCase)) ||
        (e.Name.Equals(t.DisplayName, StringComparison.OrdinalIgnoreCase) &&
            (e.Location.Length == 0 || t.InstallLocation.Length == 0 || PathGuard.Same(e.Location, t.InstallLocation)));

    /// <summary>The program's own folder. Null means yes.</summary>
    public LeftAloneItem? NotItsFolder(string folder)
    {
        LeftAloneItem No(string reason, string other = "") => new(folder, reason, other);
        if (PathGuard.IsProtected(folder)) return No("shared");
        if (OtherInside(folder) is { } other) return No("other", other.Name);

        var leaf = Path.GetFileName(folder.TrimEnd('\\'));
        if (target.LocationNamed)
            return Norm(leaf) == Company(target.Publisher) && Norm(leaf) != _app ? No("vendor")
                : !NameFits(leaf) ? No("unsure")
                : null;

        // No uninstall entry names it: only a folder that carries the program's own name, with nothing else in it.
        if (PcEdge.PathDirs().Any(d => PathGuard.Same(d, folder) || PathGuard.IsInside(d, folder))) return No("path");
        if (!NameIs(leaf) || !ExeFits(leaf)) return No("unsure");
        if (_others.FirstOrDefault(e => PathGuard.IsInside(folder, e.Home) && !PathGuard.IsProtected(e.Home)) is { } around) return No("other", around.Name);
        if (otherExes.FirstOrDefault(x => PathGuard.IsInside(x, folder) && !PathGuard.Same(x, target.ExePath) && File.Exists(x)) is { } exe)
            return No("other", Path.GetFileName(exe));
        return null;
    }

    /// <summary>A data folder found only by its name. Null means it may be offered, never ticked.</summary>
    public LeftAloneItem? NotItsData(string folder)
    {
        if (PathGuard.IsProtected(folder)) return new(folder, "shared");
        if (OtherInside(folder) is { } other) return new(folder, "other", other.Name);
        if (PcEdge.PathDirs().Any(d => PathGuard.Same(d, folder) || PathGuard.IsInside(d, folder))) return new(folder, "path");
        return SharesName(Path.GetFileName(folder)) is { } same ? new(folder, "other", same) : null;
    }

    /// <summary>Another installed program that goes by this name too: a second version, or the same maker.</summary>
    public string? SharesName(string name)
    {
        var n = Norm(name);
        return _others.FirstOrDefault(e => Norm(ProgramScanner.ShortName(e.Name)) == n || Company(e.Publisher) == n)?.Name;
    }

    private InstalledEntry? OtherInside(string folder) => _others.FirstOrDefault(e => LivesIn(e, folder));

    /// <summary>Whether an installed program or its uninstaller is in this folder.</summary>
    public static bool LivesIn(InstalledEntry e, string folder) => new[] { e.Location, e.Home, e.UninstallerFolder }
        .Any(h => h.Length > 0 && (PathGuard.Same(h, folder) || PathGuard.IsInside(h, folder)) && Directory.Exists(h));

    /// <summary>"KeePass-2.57" is the folder of KeePass.</summary>
    public bool NameIs(string leaf) =>
        _app.Length >= 4 && !CleanUninstaller.IsGenericName(_app) && (Norm(leaf) == _app || Norm(FolderVersion().Replace(leaf, "")) == _app);

    private bool ExeFits(string leaf)
    {
        var exe = Norm(Path.GetFileNameWithoutExtension(target.ExePath));
        var own = Norm(FolderVersion().Replace(leaf, ""));
        return exe.Length >= 3 && (exe.Contains(own) || own.Contains(exe));
    }

    /// <summary>For a folder the uninstall entry names: does it have anything to do with the program's name?
    /// "D:\Games", chosen by the user during setup, does not. One whole word in common is enough ("Python311" for Python).</summary>
    private bool NameFits(string leaf)
    {
        static HashSet<string> Words(string s) => Regex.Split(s.ToLowerInvariant(), @"[^\p{L}\p{Nd}]+").Select(w => w.TrimEnd("0123456789".ToCharArray()))
            .Where(w => w.Length >= 3 && !CleanUninstaller.IsGenericName(w) && !CommonWords.Contains(w)).ToHashSet();
        var l = Norm(leaf);
        return l.Length >= 3 && (l == _app || l == Norm(target.DisplayName) || Words(leaf).Overlaps(Words(target.DisplayName))) && !CleanUninstaller.IsGenericName(l);
    }

    private static readonly HashSet<string> CommonWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "for", "the", "and", "with", "new", "pro", "free", "game", "games", "portable", "media", "data", "music", "video", "videos", "photo", "photos",
        "player", "manager", "studio", "project", "projects", "work", "edition", "version", "release", "bit", "user", "home", "stable", "preview",
    };

    internal static string Company(string publisher)
    {
        var words = Regex.Split(publisher ?? "", @"[^\p{L}\p{Nd}]+").Where(w => w.Length > 0).ToList();
        while (words.Count > 1 && LegalForms.Contains(words[^1])) words.RemoveAt(words.Count - 1);
        return Norm(string.Concat(words));
    }
}
