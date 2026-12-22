using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace EmilyLauncher;

/// <summary>Places a freshly started app's window on a monitor (workspaces that also arrange the screen).</summary>
internal static class Layout
{
    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int idx);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out Native.RECT r);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out Native.RECT r, int size);

    private const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, SW_MAXIMIZE = 3, SW_RESTORE = 9;
    private const uint GW_OWNER = 4, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;

    /// <summary>Top-level, visible, titled, un-owned windows that belong to the given process name(s)/pids.</summary>
    public static List<(IntPtr H, long Area)> WindowsOf(ISet<string> names, ISet<uint> pids)
    {
        var res = new List<(IntPtr, long)>();
        EnumWindows((h, _) =>
        {
            try
            {
                if (!IsWindowVisible(h) || GetWindow(h, GW_OWNER) != IntPtr.Zero) return true;
                if ((GetWindowLong(h, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) != 0) return true;
                if (GetWindowTextLength(h) == 0) return true;
                GetWindowThreadProcessId(h, out var pid);
                bool match = pids.Contains(pid);
                if (!match && names.Count > 0)
                {
                    try { using var p = Process.GetProcessById((int)pid); match = names.Contains(p.ProcessName); } catch { }
                }
                if (!match) return true;
                GetWindowRect(h, out var r);
                long area = Math.Max(0, (long)(r.Right - r.Left)) * Math.Max(0, (r.Bottom - r.Top));
                if (area > 80 * 60) res.Add((h, area));
            }
            catch { }
            return true;
        }, IntPtr.Zero);
        return res;
    }

    /// <summary>Waits for the app's window (up to ~20 s) and moves it. Returns true if it was placed.</summary>
    public static async Task<bool> Place(string? exeName, Placement pl, uint knownPid = 0, int timeoutMs = 20000)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(exeName)) names.Add(exeName);
        var pids = new HashSet<uint>();
        if (knownPid != 0) pids.Add(knownPid);
        if (names.Count == 0 && pids.Count == 0) return false;

        // don't grab a window that already existed before we launched
        var before = WindowsOf(names, pids).Select(w => w.H).ToHashSet();
        var sw = Stopwatch.StartNew();
        IntPtr target = IntPtr.Zero;
        while (sw.ElapsedMilliseconds < timeoutMs && target == IntPtr.Zero)
        {
            await Task.Delay(400);
            var now = WindowsOf(names, pids);
            var fresh = now.Where(w => !before.Contains(w.H)).OrderByDescending(w => w.Area).ToList();
            if (fresh.Count > 0) target = fresh[0].H;
            else if (before.Count > 0 && sw.ElapsedMilliseconds > 6000)
                target = now.OrderByDescending(w => w.Area).First().H;     // single-instance app: it already had a window
        }
        if (target == IntPtr.Zero) return false;
        await Task.Delay(350);                                              // let the app finish its own sizing
        Apply(target, pl);
        return true;
    }

    public static void Apply(IntPtr h, Placement pl)
    {
        var screens = System.Windows.Forms.Screen.AllScreens
            .OrderByDescending(s => s.Primary).ThenBy(s => s.Bounds.X).ToArray();
        var scr = screens[Math.Clamp(pl.Monitor, 0, screens.Length - 1)];
        var wa = scr.WorkingArea;

        ShowWindow(h, SW_RESTORE);
        int x = wa.X + (int)Math.Round(pl.X * wa.Width);
        int y = wa.Y + (int)Math.Round(pl.Y * wa.Height);
        int w = Math.Max(120, (int)Math.Round(pl.W * wa.Width));
        int hh = Math.Max(90, (int)Math.Round(pl.H * wa.Height));

        // Win10/11 windows have an invisible resize border; compensate so tiles butt up neatly
        int dl = 0, dt = 0, dr = 0, db = 0;
        if (GetWindowRect(h, out var outer) && DwmGetWindowAttribute(h, 9 /*EXTENDED_FRAME_BOUNDS*/, out var vis, Marshal.SizeOf<Native.RECT>()) == 0)
        {
            dl = vis.Left - outer.Left; dt = vis.Top - outer.Top; dr = outer.Right - vis.Right; db = outer.Bottom - vis.Bottom;
        }
        if (pl.Maximize)
        {
            SetWindowPos(h, IntPtr.Zero, wa.X + 40, wa.Y + 40, Math.Min(wa.Width - 80, 900), Math.Min(wa.Height - 80, 600), SWP_NOZORDER | SWP_NOACTIVATE);
            ShowWindow(h, SW_MAXIMIZE);
        }
        else
        {
            SetWindowPos(h, IntPtr.Zero, x - dl, y - dt, w + dl + dr, hh + dt + db, SWP_NOZORDER | SWP_NOACTIVATE);
        }
    }

    public static (bool Ok, string Error) ValidateSavedLayout(SavedLayout? layout)
    {
        if (layout is null) return (false, "Layout is missing.");
        if (string.IsNullOrWhiteSpace(layout.Name)) return (false, "Layout name is required.");
        if (layout.Items is null || layout.Items.Count == 0)
            return (false, "Add at least one app placement to the layout.");

        for (int i = 0; i < layout.Items.Count; i++)
        {
            var item = layout.Items[i];
            if (item is null || string.IsNullOrWhiteSpace(item.Ref))
                return (false, $"Item {i + 1} is missing an app reference.");
            if (item.Placement is null)
                return (false, $"Item '{item.Ref}' is missing placement coordinates.");
            var p = item.Placement;
            if (p.Monitor < 0) return (false, $"Item '{item.Ref}' has an invalid monitor index.");
            if (!p.Maximize)
            {
                if (double.IsNaN(p.X) || double.IsNaN(p.Y) || double.IsNaN(p.W) || double.IsNaN(p.H) ||
                    p.X < 0 || p.X > 1 || p.Y < 0 || p.Y > 1 || p.W <= 0 || p.W > 1 || p.H <= 0 || p.H > 1)
                    return (false, $"Item '{item.Ref}' has out-of-range placement coordinates.");
            }
        }
        return (true, "");
    }

    public static List<SavedLayoutItem> CaptureCurrent(IReadOnlyList<AppEntry> apps)
    {
        var screens = System.Windows.Forms.Screen.AllScreens
            .OrderByDescending(s => s.Primary).ThenBy(s => s.Bounds.X).ToArray();
        var procMap = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in apps)
        {
            if (a.Archived || a.Kind == "group") continue;
            var pn = Catalog.ProcessName(a);
            if (!string.IsNullOrWhiteSpace(pn) && !procMap.ContainsKey(pn))
                procMap[pn] = a;
        }

        var captured = new List<SavedLayoutItem>();
        var seenApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (h, _) in WindowsOf(procMap.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase), new HashSet<uint>()))
        {
            try
            {
                GetWindowThreadProcessId(h, out var pid);
                using var proc = Process.GetProcessById((int)pid);
                if (!procMap.TryGetValue(proc.ProcessName, out var app)) continue;
                if (!seenApps.Add(app.Id)) continue;

                Native.RECT rect;
                if (DwmGetWindowAttribute(h, 9, out rect, Marshal.SizeOf<Native.RECT>()) != 0 && !GetWindowRect(h, out rect))
                    continue;

                int cx = (rect.Left + rect.Right) / 2;
                int cy = (rect.Top + rect.Bottom) / 2;
                int monIdx = 0;
                for (int i = 0; i < screens.Length; i++)
                {
                    if (screens[i].Bounds.Contains(cx, cy)) { monIdx = i; break; }
                }

                var wa = screens[monIdx].WorkingArea;
                if (wa.Width <= 0 || wa.Height <= 0) continue;

                bool max = IsZoomed(h);
                double x = max ? 0 : Math.Round(Math.Clamp((double)(rect.Left - wa.X) / wa.Width, 0, 0.95), 3);
                double y = max ? 0 : Math.Round(Math.Clamp((double)(rect.Top - wa.Y) / wa.Height, 0, 0.95), 3);
                double w = max ? 1 : Math.Round(Math.Clamp((double)(rect.Right - rect.Left) / wa.Width, 0.05, 1), 3);
                double hh = max ? 1 : Math.Round(Math.Clamp((double)(rect.Bottom - rect.Top) / wa.Height, 0.05, 1), 3);

                captured.Add(new SavedLayoutItem
                {
                    Ref = app.Id,
                    Placement = new Placement { Monitor = monIdx, X = x, Y = y, W = w, H = hh, Maximize = max },
                });
            }
            catch { }
        }
        return captured;
    }

    public static async Task<(int Snapped, int Launched, List<string> Missing)> SnapLayoutAsync(
        Config cfg,
        SavedLayout layout,
        Action<AppEntry>? launchEntry = null)
    {
        var (ok, err) = ValidateSavedLayout(layout);
        if (!ok) throw new InvalidOperationException(err);

        int snapped = 0;
        int launched = 0;
        var missing = new List<string>();

        foreach (var item in layout.Items)
        {
            if (item.Placement is null) continue;
            var entry = cfg.Apps.FirstOrDefault(a => a.Id.Equals(item.Ref, StringComparison.OrdinalIgnoreCase) && !a.Archived)
                ?? cfg.Apps.FirstOrDefault(a => a.Name.Equals(item.Ref, StringComparison.OrdinalIgnoreCase) && !a.Archived);

            var procName = entry is not null ? Catalog.ProcessName(entry) : item.Ref;
            if (!string.IsNullOrWhiteSpace(procName))
            {
                var open = WindowsOf(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { procName }, new HashSet<uint>())
                    .OrderByDescending(w => w.Area)
                    .ToList();
                if (open.Count > 0)
                {
                    Apply(open[0].H, item.Placement);
                    snapped++;
                    continue;
                }
            }

            if (entry is not null && entry.Kind != "group" && launchEntry is not null)
            {
                launchEntry(entry);
                launched++;
                if (await Place(procName, item.Placement)) snapped++;
            }
            else
            {
                missing.Add(item.Ref);
            }
        }
        return (snapped, launched, missing);
    }
}
