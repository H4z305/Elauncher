using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace EmilyLauncher;

/// <summary>The one place that knows how to actually start an entry (UI, tray, workspaces and the CLI all use it).</summary>
internal static class Launcher
{
    public static void Start(AppEntry e, bool admin)
    {
        admin |= e.Admin;
        var path = Catalog.Expand(e.Path).Trim();
        var args = Catalog.Expand(e.Args).Trim();

        if (e.Kind == "url")
        {
            // Steam: per-game launch options travel as steam://run/<id>//<options>/
            var m = Regex.Match(path, @"^steam://rungameid/(\d+)$", RegexOptions.IgnoreCase);
            if (m.Success && args.Length > 0) path = $"steam://run/{m.Groups[1].Value}//{Uri.EscapeDataString(args)}/";
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            return;
        }
        if (e.Kind == "folder")
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true })?.Dispose();
            return;
        }

        var psi = new ProcessStartInfo(path) { UseShellExecute = true };
        if (args.Length > 0) psi.Arguments = args;
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) psi.WorkingDirectory = dir;
        }
        catch { }
        if (admin && !path.EndsWith(".url", StringComparison.OrdinalIgnoreCase)) psi.Verb = "runas";
        Process.Start(psi)?.Dispose();
    }

    /// <summary>Starts one workspace/menu item; returns the exe name to watch for window placement (or null).</summary>
    public static string? StartSub(Config cfg, SubItem it, bool admin, int depth = 0)
    {
        if (depth > 4) throw new InvalidOperationException("Groups are nested too deeply.");
        if (!string.IsNullOrEmpty(it.Ref))
        {
            var target = cfg.Apps.FirstOrDefault(a => a.Id == it.Ref)
                         ?? throw new InvalidOperationException("The app this action points to was removed.");
            if (target.Kind == "group") { RunGroup(cfg, target, admin, depth + 1); return null; }
            Start(target, admin);
            return Catalog.ProcessName(target);
        }
        var e = new AppEntry { Name = it.Label, Kind = it.Kind, Path = it.Path, Args = it.Args, Admin = it.Admin };
        Start(e, admin);
        return Catalog.ProcessName(e);
    }

    /// <summary>Synchronous group start (used by the CLI; the UI path staggers + places windows itself).</summary>
    public static void RunGroup(Config cfg, AppEntry g, bool admin, int depth = 0)
    {
        if (g.Items.Count == 0) throw new InvalidOperationException("This group has no items yet.");
        if (g.Mode == "all")
            foreach (var it in g.Items) { StartSub(cfg, it, admin, depth); System.Threading.Thread.Sleep(350); }
        else
            StartSub(cfg, g.Items[0], admin, depth);
    }

    /// <summary>Does this entry (or anything a workspace would start) need the GPU?</summary>
    public static bool NeedsGpu(Config cfg, AppEntry e, int depth = 0)
    {
        if (e.GpuHeavy) return true;
        if (e.Kind != "group" || depth > 3) return false;
        foreach (var it in e.Items)
        {
            if (string.IsNullOrEmpty(it.Ref)) continue;
            var t = cfg.Apps.FirstOrDefault(a => a.Id == it.Ref);
            if (t is not null && NeedsGpu(cfg, t, depth + 1)) return true;
        }
        return false;
    }

    /// <summary>id → exact name → name prefix → name contains. Archived entries only match as a last resort.</summary>
    public static AppEntry? FindByQuery(Config cfg, string q)
    {
        q = (q ?? "").Trim();
        if (q.Length == 0) return null;
        IEnumerable<AppEntry> live = cfg.Apps.Where(a => !a.Archived);
        AppEntry? Pick(IEnumerable<AppEntry> src)
        {
            return src.FirstOrDefault(a => a.Id.Equals(q, StringComparison.OrdinalIgnoreCase))
                ?? src.FirstOrDefault(a => a.Name.Equals(q, StringComparison.OrdinalIgnoreCase))
                ?? src.FirstOrDefault(a => a.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase))
                ?? src.FirstOrDefault(a => a.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
        }
        return Pick(live) ?? Pick(cfg.Apps);
    }
}
