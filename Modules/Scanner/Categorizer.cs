using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Scanner;

/// <summary>What is known about a program when it is sorted. File is the real program file, if it was found.</summary>
internal sealed record ProgramFacts(
    string Name,
    string Exe = "",
    string Args = "",
    string Kind = "app",
    string Publisher = "",
    string? WingetId = null,
    string? Aumid = null,
    string File = "");

/// <param name="Why">The evidence that decided: pack, cli, store, id, file, name, exe, words or none.</param>
/// <param name="Helper">A runtime, driver, updater or uninstaller: hidden in the scan until asked for.</param>
internal sealed record Verdict(string Cat, string Why, bool Helper = false, KnownProgram? Known = null);

/// <summary>
/// Single owner of program and shortcut categories. Decides by evidence, best first; what a user chose is never asked here.
/// Folders say nothing about a program (a user can be called "steam"), so only a store's own records and the file name count.
/// </summary>
internal static class Categorizer
{
    public const string CommandLine = "Command line tools", Other = "Other";

    public static readonly string[] All =
    [
        "Games", "Game tools", "Emulators", "Browsers", "Communication", "Media", "Creative", "Office and notes",
        "Development", "AI", "Security and VPN", "Files and cloud", "System and drivers", "Utilities", CommandLine, Other,
    ];

    /// <summary>These start other things: their own name says nothing about what a shortcut opens.</summary>
    private static readonly HashSet<string> Hosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "cmd", "powershell", "pwsh", "conhost", "msiexec", "rundll32", "wscript", "cscript", "java", "javaw", "python", "pythonw", "mmc", "update",
    };

    public static Verdict Judge(ProgramFacts p, IReadOnlyList<(PackCategoryRule Rule, Dictionary<string, string> Vars)>? packRules = null)
    {
        if (TryMatchPackRules(p.Name, p.Exe, p.Args, packRules, out var packCat, out _)) return new(packCat, "pack");
        if (p.Kind.Equals("cli", StringComparison.OrdinalIgnoreCase)) return new(CommandLine, "cli");
        if (p.Kind.Equals("repo", StringComparison.OrdinalIgnoreCase)) return new("Development", "cli");

        var name = Simplify(p.Name);
        var stem = ExeStem(p.Exe);
        if (Hosts.Contains(stem) || ProgramScanner.IsWebApp(p.Args)) stem = "";
        bool webApp = ProgramScanner.IsWebApp(p.Args);   // its file is the browser
        var file = webApp ? "" : p.File.Length > 0 ? p.File : Path.IsPathRooted(p.Exe) && File.Exists(p.Exe) ? p.Exe : "";
        if (file.Length > 0 && !Hosts.Contains(ExeStem(file))) stem = ExeStem(file); else file = "";

        bool Agrees(KnownProgram k) => k.By.Length == 0 ||
            p.Publisher.Contains(k.By, StringComparison.OrdinalIgnoreCase) ||
            file.Length > 0 && (RealFile.Read(file).Company.Contains(k.By, StringComparison.OrdinalIgnoreCase) || RealFile.Signer(file).Contains(k.By, StringComparison.OrdinalIgnoreCase));

        // Steam and Epic sell programs too, so a well-known one keeps its category.
        if (p.Kind.Equals("game", StringComparison.OrdinalIgnoreCase) || file.Length > 0 && Games.Owns(file) || p.Args.Contains("--doorstop", StringComparison.OrdinalIgnoreCase))
            return KnownPrograms.ByName(name) is { By: "", IsHelper: false } sold ? Is(sold, "store") : new("Games", "store");

        if ((KnownPrograms.ById(p.WingetId) ?? KnownPrograms.ById(PackageName(p.WingetId, p.Aumid))) is { } byId) return Is(byId, "id");

        if (file.Length > 0)
        {
            var about = RealFile.Read(file);
            if (about.Company.Length > 0)
                foreach (var says in new[] { about.Product, about.Description })
                    if (says.Length > 0 && KnownPrograms.ByName(Simplify(says)) is { } k && Agrees(k)) return Is(k, "file");
        }

        if (KnownPrograms.ByName(name) is { } byName && (Agrees(byName) || byName.Exes.Contains(stem, StringComparer.OrdinalIgnoreCase))) return Is(byName, "name");
        if (KnownPrograms.ByExe(stem) is { } byExe && Agrees(byExe)) return Is(byExe, "exe");

        var words = KnownPrograms.WordsOf(name);
        bool helper = KnownPrograms.HelperWords.Any(h => h.AtStart ? words.Take(h.Words.Length).SequenceEqual(h.Words) : words.TakeLast(h.Words.Length).SequenceEqual(h.Words));
        if (helper) return new("System and drivers", "words", Helper: true);
        if (KnownPrograms.ByLead(words) is { } lead) return Is(lead, "words");
        foreach (var (hint, cat) in KnownPrograms.Words)
            if (Holds(words, hint)) return new(cat, "words");
        return new(Other, "none");

        static Verdict Is(KnownProgram k, string why) => new(k.IsHelper ? "System and drivers" : k.Cat, why, k.IsHelper, k);
    }

    private static bool Holds(string[] words, string[] hint)
    {
        for (int i = 0; i + hint.Length <= words.Length; i++)
            if (words.AsSpan(i, hint.Length).SequenceEqual(hint)) return true;
        return false;
    }

    /// <summary>"Adobe Photoshop 2025 (64-bit)" is Adobe Photoshop.</summary>
    internal static string Simplify(string name)
    {
        var s = Regex.Replace(name, "[™®©]", "").Trim();
        for (; ; )
        {
            var next = ProgramScanner.ShortName(s);
            next = Regex.Replace(next, @"[\s\-–—,]+$|[\s\-]+(?:(?:19|20)\d\d|x64|x86|64[- ]?bit|32[- ]?bit|preview|portable|\(preview\)|\(portable\)|\((?:19|20)\d\d\))$", "", RegexOptions.IgnoreCase).Trim();
            if (next.Length == 0 || next == s) return s;
            s = next;
        }
    }

    /// <summary>The Store name of a package: "Microsoft.Paint" of "Microsoft.Paint_8wekyb3d8bbwe!App" or "MSIX\Microsoft.Paint_11_x64__8wekyb3d8bbwe".</summary>
    private static string? PackageName(string? wingetId, string? aumid)
    {
        var id = !string.IsNullOrWhiteSpace(aumid) ? aumid
            : wingetId?.StartsWith("MSIX\\", StringComparison.OrdinalIgnoreCase) == true ? wingetId[5..] : null;
        return id?.Split('_', '!')[0];
    }

    public static void ClassifyDesktopItem(
        DeskItem it,
        IReadOnlyList<(PackCategoryRule Rule, Dictionary<string, string> Vars)>? packRules = null)
    {
        var name = (it.Name ?? "").ToLowerInvariant();
        var t = (it.Target ?? "").ToLowerInvariant();
        var u = (it.Url ?? "").ToLowerInvariant();

        if (u.StartsWith("steam://rungameid/", StringComparison.Ordinal) ||
            u.StartsWith("com.epicgames.launcher://", StringComparison.Ordinal))
        {
            it.Class = "game";
            it.Cat = "Games";
            return;
        }
        if (u.Length > 0)
        {
            it.Class = "web";
            it.Cat = "Web";
            return;
        }

        if (t.Contains("tcno-acc-switcher", StringComparison.Ordinal) || name.StartsWith("switch to ", StringComparison.Ordinal))
        {
            it.Class = "switcher";
            it.Cat = "Steam accounts";
            return;
        }

        if (TryMatchPackRules(name, t, it.Args, packRules, out var packCat, out var packClass))
        {
            it.Class = packClass;
            it.Cat = packCat;
            return;
        }

        it.Cat = Judge(new ProgramFacts(it.Name ?? "", it.Target ?? "", it.Args ?? "", File: RealFile.Of(it.Target, it.Args))).Cat;
        it.Class = it.Cat switch { "Games" => "game", "Game tools" => "gametool", _ => "app" };
    }

    public static string Categorize(
        string? name,
        string? exe,
        string? args,
        string kind,
        string? publisher = null,
        IReadOnlyList<(PackCategoryRule Rule, Dictionary<string, string> Vars)>? packRules = null,
        string? wingetId = null,
        string? aumid = null) =>
        Judge(new ProgramFacts(name ?? "", exe ?? "", args ?? "", kind, publisher ?? "", wingetId, aumid ?? ProgramScanner.ExtractAumid(exe, args)), packRules).Cat;

    /// <summary>Not a category: the updater's "Microsoft" rule and filter use it.</summary>
    public static bool IsMicrosoftApp(
        string? name,
        string? exe,
        string? args,
        string kind,
        string? publisher = null,
        string? wingetId = null,
        string? aumid = null)
    {
        if (string.Equals(kind, "game", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(kind, "folder", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(kind, "repo", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(kind, "group", StringComparison.OrdinalIgnoreCase))
            return false;

        var n = (name ?? "").ToLowerInvariant();
        var t = (exe ?? "").ToLowerInvariant();
        var wid = (wingetId ?? "").ToLowerInvariant();
        var am = (aumid ?? "").ToLowerInvariant();
        var pub = (publisher ?? "").ToLowerInvariant();
        var stem = ExeStem(t);

        if (t.StartsWith("steam://", StringComparison.Ordinal) ||
            t.StartsWith("com.epicgames.launcher://", StringComparison.Ordinal) ||
            t.Contains(@"\steamapps\common\", StringComparison.Ordinal) ||
            t.Contains(@"\steamlibrary\", StringComparison.Ordinal))
            return false;

        if (pub.Contains("microsoft", StringComparison.Ordinal))
            return true;

        if (wid.StartsWith("microsoft.", StringComparison.Ordinal) ||
            wid.StartsWith("microsoftcorporationii.", StringComparison.Ordinal) ||
            wid.StartsWith("msteams", StringComparison.Ordinal) ||
            wid.Contains(@"\microsoft.", StringComparison.Ordinal) ||
            wid.Contains(@"\microsoftcorporationii.", StringComparison.Ordinal) ||
            wid.Contains(@"\msteams_", StringComparison.Ordinal) ||
            wid.Contains("odphotosonedrivesetup", StringComparison.Ordinal))
            return true;

        if (am.StartsWith("microsoft.", StringComparison.Ordinal) ||
            am.StartsWith("microsoftcorporationii.", StringComparison.Ordinal) ||
            am.StartsWith("msteams_", StringComparison.Ordinal) ||
            am.StartsWith("windows.immersivecontrolpanel", StringComparison.Ordinal))
            return true;

        if (t.Contains(@"\microsoft edge\", StringComparison.Ordinal) ||
            t.Contains(@"\microsoft\edge", StringComparison.Ordinal) ||
            t.Contains(@"\microsoft\onedrive", StringComparison.Ordinal) ||
            t.Contains(@"\microsoft office", StringComparison.Ordinal) ||
            t.Contains(@"\microsoft visual studio", StringComparison.Ordinal) ||
            t.Contains(@"\microsoft vs code", StringComparison.Ordinal) ||
            t.Contains(@"\powertoys\", StringComparison.Ordinal) ||
            t.Contains(@"\windowsterminal", StringComparison.Ordinal) ||
            t.Contains(@"\windowsapps\microsoft.", StringComparison.Ordinal) ||
            t.Contains(@"\windowsapps\microsoftcorporationii.", StringComparison.Ordinal) ||
            t.Contains(@"\windowsapps\msteams_", StringComparison.Ordinal))
            return true;

        string[] exactStems =
        [
            "msedge", "onedrive", "winword", "excel", "powerpnt", "outlook",
            "onenote", "ms-teams", "powertoys", "olk", "copilot"
        ];
        if (stem.Length > 0 && exactStems.Any(ex => string.Equals(stem, ex, StringComparison.Ordinal)))
            return true;

        string[] msNames =
        [
            "microsoft ", "onedrive", "microsoft edge", "msedge", "webview2",
            "microsoft 365", "office 365", "microsoft teams", "msteams", "powertoys",
            "windows terminal", "windows security", "windows software development kit",
            "windows sdk", "windows subsystem for linux", "visual studio",
            "vs code", "vscode", "visual c++", "vcredist", ".net runtime",
            ".net sdk", "asp.net core", "windows desktop runtime", "powershell",
            "quick assist", "phone link", "pc health check", "clipchamp",
            "sysinternals", "dev home", "command palette", "sticky notes",
            "whiteboard", "outlook", "onenote", "winword", "game bar", "xbox",
            "microsoft copilot"
        ];
        return msNames.Any(k => ContainsTokenOrPhrase(n, k) || ContainsTokenOrPhrase(t, k));
    }

    private static bool TryMatchPackRules(
        string name,
        string target,
        string args,
        IReadOnlyList<(PackCategoryRule Rule, Dictionary<string, string> Vars)>? packRules,
        out string cat,
        out string cls)
    {
        cat = Other;
        cls = "pack";
        if (packRules is null) return false;

        foreach (var (rule, vars) in packRules)
        {
            bool matchPath = string.IsNullOrEmpty(rule.PathContains) ||
                             target.Contains(PackLoader.Expand(rule.PathContains, vars), StringComparison.OrdinalIgnoreCase);
            bool matchArgs = string.IsNullOrEmpty(rule.ArgsContains) ||
                             args.Contains(PackLoader.Expand(rule.ArgsContains, vars), StringComparison.OrdinalIgnoreCase);
            bool matchName = string.IsNullOrEmpty(rule.NamePrefix) ||
                             name.StartsWith(rule.NamePrefix, StringComparison.OrdinalIgnoreCase);
            if (matchPath && matchArgs && matchName)
            {
                cls = string.IsNullOrWhiteSpace(rule.Class) ? "pack" : rule.Class!;
                cat = string.IsNullOrWhiteSpace(rule.Cat) ? Other : rule.Cat;
                return true;
            }
        }
        return false;
    }

    internal static string ExeStem(string exeLower)
    {
        if (string.IsNullOrWhiteSpace(exeLower) || exeLower.StartsWith("shell:", StringComparison.Ordinal))
            return "";
        try
        {
            return Path.GetFileNameWithoutExtension(exeLower.Trim('"'));
        }
        catch
        {
            return "";
        }
    }

    private static bool ContainsTokenOrPhrase(string haystack, string needle)
    {
        if (string.IsNullOrEmpty(haystack) || string.IsNullOrEmpty(needle)) return false;
        if (needle.Length <= 4 && needle.All(char.IsLetterOrDigit))
            return Regex.IsMatch(haystack, $@"\b{Regex.Escape(needle)}\b", RegexOptions.CultureInvariant);
        return haystack.Contains(needle, StringComparison.Ordinal);
    }
}
