using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher;

public sealed record SysAction(string Id, string Name, string Note, string Group, bool Confirm);

/// <summary>"Control": the things you'd otherwise dig through Settings for, searchable like any app.</summary>
internal static class SysActions
{
    [DllImport("user32.dll")] private static extern bool LockWorkStation();
    [DllImport("powrprof.dll")] private static extern bool SetSuspendState(bool hibernate, bool force, bool wakeupEventsDisabled);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    private const byte VK_VOLUME_MUTE = 0xAD, VK_VOLUME_DOWN = 0xAE, VK_VOLUME_UP = 0xAF;
    private const byte VK_MEDIA_NEXT = 0xB0, VK_MEDIA_PREV = 0xB1, VK_MEDIA_PLAY = 0xB3;

    private static readonly (string Id, string Name, string Page)[] Pages =
    {
        ("settings-display", "Display settings", "ms-settings:display"),
        ("settings-sound", "Sound settings", "ms-settings:sound"),
        ("settings-bluetooth", "Bluetooth & devices", "ms-settings:bluetooth"),
        ("settings-wifi", "Wi-Fi settings", "ms-settings:network-wifi"),
        ("settings-update", "Windows Update", "ms-settings:windowsupdate"),
        ("settings-apps", "Installed apps", "ms-settings:appsfeatures"),
        ("settings-startup", "Startup apps", "ms-settings:startupapps"),
        ("settings-nightlight", "Night light", "ms-settings:nightlight"),
        ("settings-storage", "Storage", "ms-settings:storagesense"),
        ("settings-defaultapps", "Default apps", "ms-settings:defaultapps"),
        ("settings-power", "Power & battery", "ms-settings:powersleep"),
        ("settings-gaming", "Game Mode", "ms-settings:gaming-gamemode"),
    };

    public static List<SysAction> All()
    {
        var list = new List<SysAction>
        {
            new("lock", "Lock PC", "Win+L", "Session", false),
            new("sleep", "Sleep", "put the PC to sleep", "Session", true),
            new("display-off", "Turn display off", "monitor off, PC keeps running", "Session", false),
            new("restart-pc", "Restart PC", "in 10 seconds — cancel with: shutdown /a", "Session", true),
            new("shutdown-pc", "Shut down PC", "in 10 seconds — cancel with: shutdown /a", "Session", true),
            new("mute", "Mute / unmute", "system volume", "Sound", false),
            new("vol-up", "Volume up", "+2 steps", "Sound", false),
            new("vol-down", "Volume down", "−2 steps", "Sound", false),
            new("media-play", "Play / pause media", "whatever is playing", "Sound", false),
            new("media-next", "Next track", "", "Sound", false),
            new("media-prev", "Previous track", "", "Sound", false),
            new("recycle", "Empty Recycle Bin", "permanently deletes what's in it", "Clean up", true),
            new("restart-explorer", "Restart Explorer", "fixes a frozen taskbar / desktop", "Clean up", true),
            new("taskmgr", "Task Manager", "", "Tools", false),
            new("snip", "Screenshot (snipping)", "Win+Shift+S", "Tools", false),
            new("wifi", "Toggle Wi-Fi", "turns the radio on/off — cuts your connection", "Radios", true),
            new("bluetooth", "Toggle Bluetooth", "turns the radio on/off", "Radios", false),
        };
        foreach (var p in Pages) list.Add(new SysAction(p.Id, p.Name, "opens Windows Settings", "Settings", false));
        foreach (var plan in PowerPlans())
            list.Add(new SysAction("power:" + plan.Guid, "Power plan: " + plan.Name, plan.Active ? "active now" : "switch to this plan", "Power", false));
        return list;
    }

    public sealed record Plan(string Guid, string Name, bool Active);

    public static List<Plan> PowerPlans()
    {
        var res = new List<Plan>();
        try
        {
            var psi = new ProcessStartInfo("powercfg.exe", "/list")
            { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi)!;
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(3000);
            foreach (Match m in Regex.Matches(text, @"GUID:\s*([0-9a-fA-F\-]{36})\s*\((.+?)\)\s*(\*)?"))
                res.Add(new Plan(m.Groups[1].Value, m.Groups[2].Value.Trim(), m.Groups[3].Success));
        }
        catch { }
        return res;
    }

    private static void Key(byte vk, int times = 1)
    {
        for (int i = 0; i < times; i++)
        {
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, 2, UIntPtr.Zero);
        }
    }

    private static void Shell(string target, string? args = null) =>
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, Arguments = args ?? "" })?.Dispose();

    private static void Hidden(string exe, string args)
    {
        var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(psi);
        p?.WaitForExit(5000);
    }

    /// <summary>Runs an action. Radios are async (WinRT), everything else completes inline.</summary>
    public static async Task<(bool Ok, string Message)> Run(string id)
    {
        try
        {
            if (id.StartsWith("power:"))
            {
                var g = id[6..];
                if (!Regex.IsMatch(g, "^[0-9a-fA-F-]{36}$")) return (false, "Bad power plan id.");
                Hidden("powercfg.exe", "/setactive " + g);
                return (true, "Power plan switched.");
            }
            var page = Pages.FirstOrDefault(p => p.Id == id);
            if (page.Id is not null) { Shell(page.Page); return (true, page.Name); }

            switch (id)
            {
                case "lock": LockWorkStation(); return (true, "Locked.");
                case "sleep": return SetSuspendState(false, false, false) ? (true, "Sleeping…") : (false, "Sleep failed (hibernation settings?).");
                case "display-off": SendMessage((IntPtr)0xFFFF, 0x0112, (IntPtr)0xF170, (IntPtr)2); return (true, "Display off.");
                case "restart-pc": PcEdge.ShutdownTool("/r /t 10 /c \"Elauncher: restarting in 10 s (shutdown /a cancels)\"")?.Dispose(); return (true, "Restarting in 10 s — run  shutdown /a  to cancel.");
                case "shutdown-pc": PcEdge.ShutdownTool("/s /t 10 /c \"Elauncher: shutting down in 10 s (shutdown /a cancels)\"")?.Dispose(); return (true, "Shutting down in 10 s — run  shutdown /a  to cancel.");
                case "mute": Key(VK_VOLUME_MUTE); return (true, "Mute toggled.");
                case "vol-up": Key(VK_VOLUME_UP, 2); return (true, "Volume up.");
                case "vol-down": Key(VK_VOLUME_DOWN, 2); return (true, "Volume down.");
                case "media-play": Key(VK_MEDIA_PLAY); return (true, "Play / pause.");
                case "media-next": Key(VK_MEDIA_NEXT); return (true, "Next track.");
                case "media-prev": Key(VK_MEDIA_PREV); return (true, "Previous track.");
                case "recycle":
                {
                    int hr = SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4);   // no confirm / progress / sound
                    return (hr == 0 || hr == unchecked((int)0x8000FFFF) || hr == 1 ? (true, "Recycle Bin emptied.") : (false, "Couldn't empty it (already empty?)."));
                }
                case "restart-explorer":
                    Hidden("taskkill.exe", "/f /im explorer.exe");
                    Shell("explorer.exe");
                    return (true, "Explorer restarted.");
                case "taskmgr": Shell("taskmgr.exe"); return (true, "Task Manager.");
                case "snip": Shell("ms-screenclip:"); return (true, "Snipping…");
                case "wifi": return await Radios.Toggle("WiFi");
                case "bluetooth": return await Radios.Toggle("Bluetooth");
            }
            return (false, "Unknown action.");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }
}

/// <summary>Advanced recovery helpers exposed under Settings → Advanced → Recovery.</summary>
internal static class Recovery
{
    [DllImport("shell32.dll")] private static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public uint cbSize; public IntPtr hWnd; public uint uCallbackMessage; public uint uEdge;
        public int left, top, right, bottom; public IntPtr lParam;
    }

    /// <summary>Bring back the Windows taskbar if another tool hid it.</summary>
    public static (bool Ok, string Message) RestoreTaskbar()
    {
        try
        {
            var a = new APPBARDATA { cbSize = (uint)Marshal.SizeOf<APPBARDATA>(), lParam = IntPtr.Zero };
            SHAppBarMessage(0x0A, ref a);
            var h = FindWindow("Shell_TrayWnd", null);
            if (h != IntPtr.Zero) ShowWindow(h, 5);
            for (var s2 = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_SecondaryTrayWnd", null); s2 != IntPtr.Zero;
                 s2 = FindWindowEx(IntPtr.Zero, s2, "Shell_SecondaryTrayWnd", null))
                ShowWindow(s2, 5);
            return (true, "Taskbar restored.");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }
}

/// <summary>Wi-Fi / Bluetooth radios through the same WinRT API the Settings app uses (no admin needed).</summary>
internal static class Radios
{
    public static async Task<Dictionary<string, string>> States()
    {
        var res = new Dictionary<string, string>();
        try
        {
            foreach (var r in await Windows.Devices.Radios.Radio.GetRadiosAsync())
                res[r.Kind.ToString()] = r.State.ToString();
        }
        catch { }
        return res;
    }

    public static async Task<(bool, string)> Toggle(string kind)
    {
        try
        {
            var access = await Windows.Devices.Radios.Radio.RequestAccessAsync();
            if (access != Windows.Devices.Radios.RadioAccessStatus.Allowed) return (false, "Windows denied radio access.");
            var radios = (await Windows.Devices.Radios.Radio.GetRadiosAsync())
                .Where(r => r.Kind.ToString().Equals(kind, StringComparison.OrdinalIgnoreCase)).ToList();
            if (radios.Count == 0) return (false, kind + " radio not found.");
            bool anyOn = radios.Any(r => r.State == Windows.Devices.Radios.RadioState.On);
            var target = anyOn ? Windows.Devices.Radios.RadioState.Off : Windows.Devices.Radios.RadioState.On;
            foreach (var r in radios) await r.SetStateAsync(target);
            return (true, kind + (target == Windows.Devices.Radios.RadioState.On ? " on." : " off."));
        }
        catch (Exception ex) { return (false, ex.Message); }
    }
}
