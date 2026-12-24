using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Rect = EmilyLauncher.Native.RECT;

namespace EmilyLauncher;

// Size, place, maximized and full screen. All numbers here are real pixels.
public partial class MainWindow
{
    /// <summary>What the page needs at 100%, in units that Windows and our own size setting then enlarge.</summary>
    private const double DefaultW = 1060, DefaultH = 700, CompactW = 400, CompactH = 640;

    /// <summary>Full screen is a maximized window that also covers the taskbar.</summary>
    private bool _fullScreen, _maximizedBefore, _placing, _grown;

    private double Zoom => _cfg.Settings.Theme?.Scale ?? ThemeSettings.DefaultScale;
    private double Dpi => Math.Max(96, Native.GetDpiForWindow(_hwnd)) / 96.0;

    /// <summary>The whole page grows with the size setting, not only its text. The setting itself lives in our own file.</summary>
    private void ApplyZoom()
    {
        if (Math.Abs(Browser.ZoomFactor - Zoom) > 0.001) Browser.ZoomFactor = Zoom;
    }

    /// <summary>A new window: large enough for the page, and always with some desktop around it.</summary>
    internal static (int W, int H) FirstSize(int workW, int workH, double dpi, double zoom, bool compact) => compact
        ? (Math.Min((int)(CompactW * dpi * zoom), workW), Math.Min((int)(CompactH * dpi * zoom), workH))
        : (Math.Min((int)(DefaultW * dpi * zoom), (int)(workW * 0.92)), Math.Min((int)(DefaultH * dpi * zoom), (int)(workH * 0.92)));

    /// <summary>True while the window sits in its off-screen preload spot. Judged by the real pixel rect:
    /// Windows clamps far-negative positions (≈ -32768 px), which WPF reports scaled by DPI.</summary>
    private bool IsParked()
    {
        return Native.GetWindowRect(_hwnd, out var r) && (r.Left <= -20000 || r.Top <= -20000);
    }

    private void PositionWindow()
    {
        var s = _cfg.Settings;
        double scale = Dpi;
        var cur = System.Windows.Forms.Cursor.Position;
        var wa = System.Windows.Forms.Screen.FromPoint(cur).WorkingArea;

        var (w, h) = FirstSize(wa.Width, wa.Height, scale, Zoom, s.Compact);
        if (!s.Compact) { if (s.W > 0) w = s.W; if (s.H > 0) h = s.H; }

        // Only trust a remembered rectangle that is a sane size and mostly on a real screen.
        // (A minimized-then-restored window can leave a tiny rect parked at the screen's bottom edge.)
        bool sane = s.Compact || s.W >= (int)(560 * scale) && s.H >= (int)(360 * scale);
        var home = System.Windows.Forms.Screen.AllScreens.FirstOrDefault(sc =>
        {
            var vis = System.Drawing.Rectangle.Intersect(sc.WorkingArea, new System.Drawing.Rectangle(s.X, s.Y, Math.Max(1, w), Math.Max(1, h)));
            return (long)vis.Width * vis.Height >= 0.6 * Math.Min(w, sc.WorkingArea.Width) * Math.Min(h, sc.WorkingArea.Height);
        });
        bool saved = s.W > 0 && sane && home is not null;
        if (saved) wa = home!.WorkingArea;
        else if (!sane && s.W > 0) (w, h) = FirstSize(wa.Width, wa.Height, scale, Zoom, s.Compact);
        w = Math.Min(w, wa.Width); h = Math.Min(h, wa.Height);

        int x, y;
        if (saved)
        {
            x = s.X; y = s.Y;
            if (_grown)   // the upgrade made it larger, so its far edge may be off the screen now
            {
                x = Math.Max(wa.Left, Math.Min(x, wa.Right - w));
                y = Math.Max(wa.Top, Math.Min(y, wa.Bottom - h));
                _grown = false;
            }
        }
        else
        {
            x = wa.Left + (wa.Width - w) / 2;
            y = Math.Max(wa.Top, wa.Top + (wa.Height - h) / 2 - (int)(wa.Height * 0.03));
        }
        Native.SetWindowPos(_hwnd, IntPtr.Zero, x, y, w, h, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    /// <summary>Remembers the size to go back to. A maximized window only tells on which screen it is.</summary>
    private void CaptureGeometry()
    {
        if (_hwnd == IntPtr.Zero || !IsVisible || IsParked() || WindowState == WindowState.Minimized) return;
        if (!Native.GetWindowRect(_hwnd, out var r)) return;
        var s = _cfg.Settings;
        if (WindowState == WindowState.Maximized)
        {
            var here = System.Windows.Forms.Screen.FromHandle(_hwnd);
            var (w, h) = s.W > 0 ? (s.W, s.H) : FirstSize(here.WorkingArea.Width, here.WorkingArea.Height, Dpi, Zoom, s.Compact);
            if (!System.Windows.Forms.Screen.FromRectangle(new System.Drawing.Rectangle(s.X, s.Y, w, h)).Equals(here))
            {
                s.X = here.WorkingArea.Left + Math.Max(0, (here.WorkingArea.Width - w) / 2);
                s.Y = here.WorkingArea.Top + Math.Max(0, (here.WorkingArea.Height - h) / 2);
            }
            return;
        }
        if (!s.Compact && ((r.Right - r.Left) < 560 * Dpi || (r.Bottom - r.Top) < 360 * Dpi)) return;
        s.X = r.Left; s.Y = r.Top;
        if (!s.Compact) { s.W = r.Right - r.Left; s.H = r.Bottom - r.Top; }
    }

    private void ApplyCompact(bool compact)
    {
        if (WindowState == WindowState.Maximized) SetWindowMode("normal");
        if (!Native.GetWindowRect(_hwnd, out var r)) return;
        if (!_cfg.Settings.Compact && compact) { _cfg.Settings.W = r.Right - r.Left; _cfg.Settings.H = r.Bottom - r.Top; }
        var wa = System.Windows.Forms.Screen.FromHandle(_hwnd).WorkingArea;
        var (w, h) = FirstSize(wa.Width, wa.Height, Dpi, Zoom, compact);
        if (!compact) { if (_cfg.Settings.W > 0) w = _cfg.Settings.W; if (_cfg.Settings.H > 0) h = _cfg.Settings.H; }
        Native.SetWindowPos(_hwnd, IntPtr.Zero, r.Left, r.Top, w, h, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    // ------------------------------------------------------------------ maximized and full screen

    private string WindowMode => WindowState == WindowState.Minimized ? _cfg.Settings.WindowState
        : WindowState != WindowState.Maximized ? "normal" : _fullScreen ? "fullscreen" : "maximized";

    /// <param name="mode">normal, maximized or fullscreen; "toggle-max" and "toggle-full" switch and go back.</param>
    private void SetWindowMode(string mode)
    {
        if (WindowState == WindowState.Minimized) return;
        var now = WindowMode;
        mode = mode switch
        {
            "toggle-max" => now == "maximized" ? "normal" : "maximized",
            "toggle-full" => now != "fullscreen" ? "fullscreen" : _maximizedBefore ? "maximized" : "normal",
            "leave-full" => now != "fullscreen" ? now : _maximizedBefore ? "maximized" : "normal",
            _ => mode,
        };
        if (mode == now) return;
        CaptureGeometry();
        if (mode == "fullscreen") _maximizedBefore = now == "maximized";
        _placing = true;
        try
        {
            _fullScreen = mode == "fullscreen";
            WindowState = mode == "normal" ? WindowState.Normal : WindowState.Maximized;
        }
        finally { _placing = false; }
        ModeChanged();
    }

    /// <summary>Also after Win+Up, Snap, a double-click or dragging a maximized window away: Windows does those by itself.</summary>
    private void ModeChanged()
    {
        if (_placing || WindowState == WindowState.Minimized) return;
        if (WindowState == WindowState.Normal) _fullScreen = false;
        else FillScreen();
        // The thin edge is for resizing. Without it the page reaches the edge of the screen, where the mouse stops by itself.
        if (Browser.Parent is System.Windows.Controls.Grid edge) edge.Margin = new Thickness(WindowState == WindowState.Normal ? 5 : 0);
        if (_preloading || _cfg.Settings.WindowState == WindowMode) return;
        _cfg.Settings.WindowState = WindowMode;
        Post("windowMode", new { mode = WindowMode });
        ScheduleSave();
    }

    /// <summary>Windows measures a window without a title bar for the main screen, so put it exactly where it belongs on this one.</summary>
    private void FillScreen()
    {
        var want = Bounds(_fullScreen);
        if (Native.GetWindowRect(_hwnd, out var r) && r.Equals(want)) return;
        Native.SetWindowPos(_hwnd, IntPtr.Zero, want.Left, want.Top, want.Right - want.Left, want.Bottom - want.Top, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    private Rect Bounds(bool whole)
    {
        var screen = System.Windows.Forms.Screen.FromHandle(_hwnd);
        var b = whole ? screen.Bounds : screen.WorkingArea;
        // A taskbar that hides itself needs a free line at the edge to come back.
        int gap = !whole && b == screen.Bounds && Native.TaskbarHidesItself() ? 1 : 0;
        return new Rect { Left = b.Left, Top = b.Top, Right = b.Right, Bottom = b.Bottom - gap };
    }

    private const int WM_GETMINMAXINFO = 0x24, WM_DISPLAYCHANGE = 0x7E, WM_SETTINGCHANGE = 0x1A;

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MINMAXINFO { public POINT Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }

    private bool OnPlacementMessage(int msg, IntPtr lParam)
    {
        if (msg == WM_GETMINMAXINFO && !_preloading)
        {
            var screen = System.Windows.Forms.Screen.FromHandle(_hwnd).Bounds;
            var b = Bounds(_fullScreen);
            var info = Marshal.PtrToStructure<MINMAXINFO>(lParam);
            info.MaxPosition = new POINT { X = b.Left - screen.Left, Y = b.Top - screen.Top };
            info.MaxSize = new POINT { X = b.Right - b.Left, Y = b.Bottom - b.Top };
            info.MaxTrackSize = new POINT { X = Math.Max(info.MaxTrackSize.X, info.MaxSize.X), Y = Math.Max(info.MaxTrackSize.Y, info.MaxSize.Y) };
            info.MinTrackSize = new POINT { X = (int)(MinWidth * Dpi), Y = (int)(MinHeight * Dpi) };
            Marshal.StructureToPtr(info, lParam, false);
            return true;
        }
        // The taskbar moved, or another screen or resolution: fill the new space.
        if (msg is WM_DISPLAYCHANGE or WM_SETTINGCHANGE && WindowState == WindowState.Maximized && IsVisible)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (WindowState == WindowState.Maximized) FillScreen(); }));
        return false;
    }

    private void DragWindow()
    {
        if (_fullScreen) return;
        ReleaseCapture();
        var p = System.Windows.Forms.Cursor.Position;
        SendMessage(_hwnd, 0xA1, (IntPtr)2, (IntPtr)(((p.Y & 0xFFFF) << 16) | (p.X & 0xFFFF)));
    }
}
