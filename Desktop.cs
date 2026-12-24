using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Scanner;

namespace EmilyLauncher;

/// <summary>One shortcut found lying on the desktop.</summary>
public sealed class DeskItem
{
    public string File { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Public { get; set; }
    public string Ext { get; set; } = "";
    public string Target { get; set; } = "";
    public string Args { get; set; } = "";
    public string Url { get; set; } = "";
    public string Class { get; set; } = "app";
    public string Cat { get; set; } = "Other";
    public string GameId { get; set; } = "";
    public bool Admin { get; set; }
    public string Kind { get; set; } = "app";
    public string Covered { get; set; } = "";
}

/// <summary>Everything about the Windows desktop: scanning, tidying, undo, the "hide icons" toggle.</summary>
internal static class Desktop
{
    private static readonly string[] Skip = { "elauncher.lnk", "desktop.ini" };

    private static bool IsSelfShortcut(string fileName)
    {
        var low = fileName.ToLowerInvariant();
        if (Skip.Contains(low)) return true;
        var branded = EditionKey.GetActiveBranding()?.ShortcutName;
        return !string.IsNullOrWhiteSpace(branded) &&
            low.Equals(branded + ".lnk", StringComparison.OrdinalIgnoreCase);
    }

    public static string UserDesktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public static string PublicDesktop => Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
    public static IEnumerable<string> Roots => new[] { UserDesktop, PublicDesktop }.Where(Directory.Exists);

    public static string FindTidyFolder() => Paths.ShortcutsDefault;

    // ------------------------------------------------------------------ scan

    public static List<DeskItem> Scan(Config cfg, IReadOnlyList<(PackCategoryRule Rule, Dictionary<string, string> Vars)>? packRules = null)
    {
        var items = new List<DeskItem>();
        var covered = cfg.Apps.Where(a => a.Kind == "app").ToList();

        foreach (var root in Roots)
        {
            bool pub = string.Equals(root, PublicDesktop, StringComparison.OrdinalIgnoreCase);
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(root).ToList(); } catch { continue; }
            foreach (var f in files)
            {
                var file = Path.GetFileName(f);
                if (IsSelfShortcut(file)) continue;
                var ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext is not (".lnk" or ".url")) continue;

                var it = new DeskItem
                {
                    File = f, Name = Path.GetFileNameWithoutExtension(f), Public = pub, Ext = ext,
                };
                if (ext == ".lnk")
                {
                    var (t, a) = Catalog.ResolveShortcut(f);
                    it.Target = t; it.Args = a; it.Admin = Catalog.LnkRunsAsAdmin(f);
                    if (Directory.Exists(t)) it.Kind = "folder";
                }
                else
                {
                    it.Url = ReadIni(f, "URL");
                    it.Kind = "url";
                    var m = Regex.Match(it.Url, @"^steam://rungameid/(\d+)", RegexOptions.IgnoreCase);
                    if (m.Success) it.GameId = m.Groups[1].Value;
                }

                Categorizer.ClassifyDesktopItem(it, packRules);

                var tp = Catalog.Expand(it.Target).ToLowerInvariant();
                var ar = Catalog.Expand(it.Args).Trim().ToLowerInvariant();
                var hit = covered.FirstOrDefault(c =>
                    tp.Length > 0 &&
                    Catalog.Expand(c.Path).ToLowerInvariant() == tp &&
                    Catalog.Expand(c.Args).Trim().ToLowerInvariant() == ar);
                if (hit is not null) it.Covered = hit.Id;

                items.Add(it);
            }
        }
        return items.OrderBy(i => i.Class).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string ReadIni(string file, string key)
    {
        try
        {
            foreach (var line in File.ReadLines(file))
                if (line.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)) return line[(key.Length + 1)..].Trim();
        }
        catch { }
        return "";
    }

    // ------------------------------------------------------------------ import / undo

    private static string LogPath => Path.Combine(Store.Dir, "desktop-imports.tsv");

    public sealed class MoveResult
    {
        public string From { get; set; } = "";
        public string To { get; set; } = "";
        public string Error { get; set; } = "";
    }

    /// <summary>Moves the chosen shortcuts into the tidy folder (never deletes) and logs them for undo.</summary>
    public static List<MoveResult> Tidy(IEnumerable<string> files, string folder, string batch)
    {
        var res = new List<MoveResult>();
        try { Directory.CreateDirectory(folder); }
        catch (Exception ex) { return files.Select(f => new MoveResult { From = f, Error = ex.Message }).ToList(); }

        foreach (var f in files)
        {
            var r = new MoveResult { From = f };
            try
            {
                if (!File.Exists(f)) { r.Error = "no longer on the desktop"; res.Add(r); continue; }
                var name = Path.GetFileName(f);
                var dst = Path.Combine(folder, name);
                for (int n = 2; File.Exists(dst); n++)
                    dst = Path.Combine(folder, Path.GetFileNameWithoutExtension(name) + $" ({n})" + Path.GetExtension(name));
                // Written first: if anything stops between the two steps, Undo still knows where the shortcut went.
                Directory.CreateDirectory(Store.Dir);
                File.AppendAllText(LogPath, $"{batch}\t{f}\t{dst}{Environment.NewLine}");
                File.Move(f, dst);
                r.To = dst;
            }
            catch (Exception ex) { r.Error = ex.Message; }
            res.Add(r);
        }
        return res;
    }

    /// <summary>Puts a whole import batch back on the desktop where it came from.</summary>
    public static List<MoveResult> Undo(string batch)
    {
        var res = new List<MoveResult>();
        if (!File.Exists(LogPath)) return res;
        var keep = new List<string>();
        foreach (var line in File.ReadAllLines(LogPath))
        {
            var p = line.Split('\t');
            if (p.Length < 3 || p[0] != batch) { keep.Add(line); continue; }
            if (!File.Exists(p[2]) && File.Exists(p[1])) continue;   // was never moved, or is back already
            var r = new MoveResult { From = p[2], To = p[1] };
            try
            {
                if (File.Exists(p[2]) && !File.Exists(p[1]))
                    File.Move(p[2], p[1]);
                else if (!File.Exists(p[2])) r.Error = "already gone";
                else r.Error = "something with that name is on the desktop already";
            }
            catch (Exception ex) { r.Error = ex.Message; }
            if (r.Error.Length > 0 && File.Exists(p[2])) keep.Add(line);   // still in the tidy folder: the next Undo tries again
            res.Add(r);
        }
        try { File.WriteAllLines(LogPath, keep); } catch { }
        return res;
    }

    // ------------------------------------------------------------------ hide / show desktop icons

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);

    private static IntPtr DefView()
    {
        var progman = FindWindow("Progman", null);
        var dv = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (dv != IntPtr.Zero) return dv;
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            var d = FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (d != IntPtr.Zero) { found = d; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static bool IconsVisible()
    {
        var dv = DefView();
        if (dv == IntPtr.Zero) return true;
        var lv = FindWindowEx(dv, IntPtr.Zero, "SysListView32", null);
        return lv == IntPtr.Zero || IsWindowVisible(lv);
    }

    /// <summary>Same as right-click → View → Show desktop icons.</summary>
    public static bool ToggleIcons()
    {
        var dv = DefView();
        if (dv == IntPtr.Zero) return false;
        SendMessage(dv, 0x0111 /*WM_COMMAND*/, (IntPtr)0x7402, IntPtr.Zero);
        return true;
    }
}
