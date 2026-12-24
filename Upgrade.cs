using System;
using System.Collections.Generic;
using System.Linq;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Ai;
using EmilyLauncher.Modules.Scanner;

namespace EmilyLauncher;

/// <summary>Brings a catalog from before 2.2.0 up to date, once. The file is backed up before this runs.</summary>
internal static class Upgrade
{
    public const int Rev = 220;

    /// <summary>The programs every catalog started with until 2.1.1, whether they were on the PC or not. Frozen: never add to it.</summary>
    private static readonly (string Cat, string Name, string Path, string Note, bool Pinned, int Port, bool Gpu)[] OldStarters =
    [
        ("Local AI", "Ollama", @"%LOCALAPPDATA%\Programs\Ollama\ollama app.exe", "local LLM runtime", true, 11434, false),
        ("Local AI", "LM Studio", @"%LOCALAPPDATA%\Programs\LM Studio\LM Studio.exe", "local LLM GUI", false, 0, false),
        ("Local AI", "ComfyUI", @"%USERPROFILE%\tools\start-comfyui.bat", "image generation · localhost:8188", false, 8188, true),
        ("Content", "OBS Studio", @"C:\Program Files\obs-studio\bin\64bit\obs64.exe", "recording / streaming", false, 0, false),
        ("Content", "Audacity", @"C:\Program Files\Audacity\audacity.exe", "audio editor", false, 0, false),
        ("Content", "GIMP", @"%LOCALAPPDATA%\Programs\GIMP 3\bin\gimp-3.exe", "image editor", false, 0, false),
        ("Content", "Upscayl", @"C:\Program Files\Upscayl\Upscayl.exe", "AI image upscaler", false, 0, true),
        ("Content", "ShareX", @"C:\Program Files\ShareX\ShareX.exe", "screenshot / capture", true, 0, false),
        ("Dev", "VS Code", @"%LOCALAPPDATA%\Programs\Microsoft VS Code\Code.exe", "editor", true, 0, false),
        ("Dev", "Everything", @"C:\Program Files\Everything\Everything.exe", "instant file search", false, 0, false),
        ("Dev", "PowerToys", @"%LOCALAPPDATA%\PowerToys\PowerToys.exe", "utility suite", false, 0, false),
        ("Dev", "Notepad++", @"C:\Program Files\Notepad++\notepad++.exe", "text editor", false, 0, false),
        ("Dev", "7-Zip", @"C:\Program Files\7-Zip\7zFM.exe", "archive manager", false, 0, false),
        ("System", "System Informer", @"C:\Program Files\SystemInformer\systeminformer.exe", "task manager+", false, 0, false),
        ("System", "WizTree", @"C:\Program Files\WizTree\WizTree.exe", "disk space", false, 0, false),
        ("System", "CrystalDiskInfo", @"C:\Program Files\CrystalDiskInfo\DiskInfo64.exe", "disk health", false, 0, false),
        ("Productivity", "Obsidian", @"%LOCALAPPDATA%\Programs\Obsidian\Obsidian.exe", "notes & knowledge base", true, 0, false),
        ("Productivity", "Bitwarden", @"%LOCALAPPDATA%\Programs\Bitwarden\Bitwarden.exe", "password manager", false, 0, false),
    ];

    /// <summary>Where an entry goes when its old category is all that is known about it.</summary>
    private static readonly Dictionary<string, string> Renamed = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Local AI"] = "AI", ["Content"] = "Media", ["Dev"] = "Development", ["Network"] = "Files and cloud", ["Productivity"] = "Office and notes",
        ["System"] = "Utilities", ["Microsoft"] = Categorizer.Other, ["Apps"] = Categorizer.Other,
    };

    /// <param name="packNames">Names of entries that service packs bring along. They are never touched.</param>
    /// <param name="allPacksRead">False when a pack could not be read. An entry of that pack cannot be told from ours, so none is removed.</param>
    public static bool Run(Config c, IReadOnlySet<string> packNames, bool allPacksRead = true)
    {
        if (c.UpgradeRev >= Rev) return false;
        c.UpgradeRev = Rev;
        var notice = new UpgradeNotice();

        if (allPacksRead) RemoveMissingStarters(c, packNames, notice);
        notice.Resorted = MoveToNewCategories(c, packNames);
        if (c.Settings.Theme.Scale == 1.0)
        {
            c.Settings.Theme.Scale = ThemeSettings.DefaultScale;
            notice.Resized = true;
            // The same content needs a window that is larger by as much. PositionWindow keeps it on the screen.
            if (!c.Settings.Compact) { c.Settings.W = (int)(c.Settings.W * ThemeSettings.DefaultScale); c.Settings.H = (int)(c.Settings.H * ThemeSettings.DefaultScale); }
        }

        if (notice.Removed.Count > 0 || notice.Resized || notice.Resorted) c.Notice = notice;
        return true;
    }

    // ------------------------------------------------------------------ programs that were never on this PC

    private static void RemoveMissingStarters(Config c, IReadOnlySet<string> packNames, UpgradeNotice notice)
    {
        bool Used(string id) => c.Usage.TryGetValue(id, out var u) && u.Count > 0;
        bool Plain(AppEntry a) => a.Pack.Length == 0 && !packNames.Contains(a.Name) && a.Batch.Length == 0 && a.GameId.Length == 0 && a.Icon.Length == 0 && !a.Admin && !a.Archived && !Used(a.Id);
        var ownProfiles = c.Settings.Profiles.Where(p => !IsStarterProfile(p)).ToList();
        bool Wanted(string id) =>
            c.Settings.Layouts.Any(l => l.Items.Any(i => i.Ref == id)) ||
            ownProfiles.Any(p => p.Pins.Contains(id) || p.Start == id) ||
            c.Apps.Any(g => g.Items.Any(i => i.Ref == id));
        bool Gone(AppEntry a) => !Catalog.Exists(a) && !Catalog.IsOffline(a);

        void Remove(AppEntry a)
        {
            var pinnedIn = c.Settings.Profiles.Where(p => p.Pins.Contains(a.Id) || p.Start == a.Id).ToList();
            notice.Removed.Add(new RemovedEntry { Index = c.Apps.IndexOf(a), App = a, Profiles = pinnedIn.Select(p => p.Id).ToList() });
            c.Apps.Remove(a);
            foreach (var p in pinnedIn) { p.Pins.Remove(a.Id); if (p.Start == a.Id) p.Start = ""; }
        }

        // The group first: as long as it is there, its parts are in use.
        var stack = c.Apps.FirstOrDefault(a => a.Kind == "group" && a.Name == "AI stack" && a.Cat == "Workspaces" && a.Note == "Ollama + ComfyUI" && a.Mode == "all" &&
            !a.Pinned && Plain(a) && a.Items.Count == 2 && a.Items[0].Ref == "ollama" && a.Items[1].Ref == "comfyui" && a.Items.All(i => i.Place is null && !i.Admin));
        if (stack is not null && !Wanted(stack.Id) && stack.Items.All(i => c.Apps.FirstOrDefault(a => a.Id == i.Ref) is not { } part || Gone(part))) Remove(stack);

        foreach (var a in c.Apps.Where(a => IsUntouchedStarter(a) && Plain(a) && Gone(a) && !Wanted(a.Id)).ToList()) Remove(a);
    }

    private static bool IsUntouchedStarter(AppEntry a) => a.Kind == "app" && a.Args.Length == 0 && a.Items.Count == 0 && OldStarters.Any(s =>
        s.Name == a.Name && s.Path == a.Path && s.Cat == a.Cat && s.Note == a.Note && s.Pinned == a.Pinned && (a.Port == s.Port || a.Port == 0) && (!a.GpuHeavy || s.Gpu));

    /// <summary>The three profiles every catalog got. What they list was not the user's choice.</summary>
    private static bool IsStarterProfile(Profile p)
    {
        string[]? pins = (p.Id, p.Name) switch
        {
            ("study", "Study") => ["obsidian", "documents", "downloads"],
            ("gaming", "Gaming") => ["steam", "discord"],
            ("work", "Work") => ["vs-code", "obsidian", "ollama"],
            _ => null,
        };
        return pins is not null && p.Pins.All(pins.Contains) && (p.Start.Length == 0 || p.Id == "work" && p.Start == "ai-stack") &&
            p.Theme is null && p.Layout.Length == 0 && p.PowerPlan.Length == 0 && p.DesktopIcons.Length == 0;
    }

    public static int UndoRemoval(Config c)
    {
        var removed = c.Notice?.Removed ?? [];
        int back = 0;
        foreach (var r in Enumerable.Reverse(removed))   // last out, first in, so every place is right again
        {
            if (c.Apps.Any(a => a.Id == r.App.Id)) continue;
            c.Apps.Insert(Math.Clamp(r.Index, 0, c.Apps.Count), r.App);
            foreach (var p in c.Settings.Profiles.Where(p => r.Profiles.Contains(p.Id)))
                if (r.App.Kind == "group") p.Start = r.App.Id; else p.Pins.Add(r.App.Id);
            back++;
        }
        if (c.Notice is not null) c.Notice.Removed = new();
        return back;
    }

    // ------------------------------------------------------------------ the new categories

    private static bool MoveToNewCategories(Config c, IReadOnlySet<string> packNames)
    {
        var went = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);   // old name → where its entries went
        var before = c.Apps.ToDictionary(a => a, a => a.Cat);
        foreach (var a in c.Apps)
        {
            if (a.Pack.Length > 0 || packNames.Contains(a.Name) || a.Kind == "folder" && a.Note != "Repository" || !PlacedByUs(a)) continue;
            if (!Renamed.TryGetValue(a.Cat, out var fallback)) { a.AutoCat = a.Cat; continue; }   // "Games" and its like keep their name
            var found = a.Kind == "group" ? Categorizer.Other : Organizer.Judge(a).Cat;
            var cat = found != Categorizer.Other ? found : a.Kind == "group" && a.Cat == "Content" ? "Creative" : fallback;
            if (!went.TryGetValue(a.Cat, out var list)) went[a.Cat] = list = new();
            if (!list.Contains(cat)) list.Add(cat);
            a.Cat = a.AutoCat = cat;
        }

        var s = c.Settings;
        var inUse = c.Apps.Select(a => a.Cat).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // An old name stays wherever the user put something under it.
        List<string> Follow(IEnumerable<string> names, Func<string, bool> ok) => names
            .SelectMany(n => !Renamed.TryGetValue(n, out var plain) ? [n]
                : (inUse.Contains(n) ? new[] { n } : []).Concat((went.GetValueOrDefault(n) ?? [plain]).OrderBy(x => Array.IndexOf(Categorizer.All, x)).Where(ok)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        foreach (var (old, color) in s.CatColors.ToList())
        {
            if (!Renamed.ContainsKey(old)) continue;
            foreach (var cat in went.GetValueOrDefault(old) ?? []) s.CatColors.TryAdd(cat, color);
            if (!inUse.Contains(old)) s.CatColors.Remove(old);
        }
        s.Rail.CategoryOrder = Follow(s.Rail.CategoryOrder, _ => true);
        // Hide a new category only if everything in it was hidden before.
        bool AllFrom(List<string> hidden, string cat) => c.Apps.Where(a => a.Cat == cat).All(a => hidden.Contains(before[a], StringComparer.OrdinalIgnoreCase));
        var hiddenBefore = s.Rail.HiddenCategories.ToList();
        s.Rail.HiddenCategories = Follow(hiddenBefore, cat => AllFrom(hiddenBefore, cat));
        foreach (var p in s.Profiles) { var was = p.HideCats.ToList(); p.HideCats = Follow(was, cat => AllFrom(was, cat)); }
        return went.Count > 0;
    }

    /// <summary>Nobody wrote down who chose a category, so ask the old rules: if they agree with it, it was the scan.</summary>
    private static bool PlacedByUs(AppEntry a)
    {
        if (a.Cat == "Apps") return true;   // the old word for "not sorted"
        if (a.Kind == "group") return a.Batch.StartsWith("organise-", StringComparison.Ordinal);
        if (OldStarters.Any(s => s.Name == a.Name && s.Path == a.Path && s.Cat == a.Cat)) return true;
        var (exe, args) = a.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(Catalog.Expand(a.Path))
            ? Catalog.ResolveShortcut(Catalog.Expand(a.Path)) : (a.Path, a.Args);
        var kind = a.Kind switch { "url" => "game", "folder" => "repo", _ => a.Note == "CLI tool" ? "cli" : "app" };
        return OldCategories.Of(a.Name, exe, args, kind, a.Path == exe ? a.Note : "").Equals(a.Cat, StringComparison.OrdinalIgnoreCase);
    }
}
