using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace EmilyLauncher.Modules.Updater;

/// <summary>
/// "Close background apps that installers start" (off by default). Follows the installer's own processes from the moment
/// they start, and afterwards asks those that are still running without any window to close. An app whose origin is not
/// certain, or that has a window, stays open. Nothing is ever ended by force.
/// </summary>
internal sealed partial class InstallerApps : IDisposable
{
    private sealed record Node(int Pid, int Parent, DateTime Start, bool IsTool, bool StartsForUser = false)
    {
        public DateTime? GoneAt { get; set; }
    }

    private readonly List<Node> _nodes = new();
    private readonly object _lock = new();
    private readonly Timer _timer;

    public InstallerApps() => _timer = new Timer(_ => Look(), null, 250, 250);

    public void Dispose() => _timer.Dispose();

    /// <summary>A package manager that Elauncher itself has just started.</summary>
    public void AddTool(Process tool)
    {
        try { lock (_lock) _nodes.Add(new Node(tool.Id, 0, tool.StartTime.ToUniversalTime(), true)); }
        catch (Exception ex) when (IsProcessGone(ex)) { }   // ended already: nothing can be traced to it, so nothing is closed
        Look();
    }

    /// <summary>The rule. Started by the installer, without a window, and not a program that is always spared.</summary>
    public static bool MayClose(string name, string exe, int session, bool startedByInstaller, bool hasWindow) =>
        startedByInstaller && !hasWindow && !InstallerNames().IsMatch(name) && SetupUpdater.ShouldCloseAutoLaunchedProcess(name, exe, session);

    [GeneratedRegex("setup|install|update|unins|msi", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InstallerNames();   // may still be at work

    /// <summary>Asks them to close and waits a moment. Returns the names of those that did.</summary>
    public List<string> AskToClose()
    {
        Look();
        List<Node> alive;
        lock (_lock) alive = _nodes.Where(n => n.GoneAt is null).ToList();

        var windows = Windows();
        // A program with a window also protects the one that started it.
        var busy = alive.Where(n => windows.Any(w => w.Pid == n.Pid && w.InUse)).Select(n => n.Pid).ToHashSet();
        for (bool more = true; more;)
            more = alive.Where(n => busy.Contains(n.Pid)).ToList().Any(n => alive.Any(p => p.Pid == n.Parent) && busy.Add(n.Parent));

        var asked = new List<Process>();
        foreach (var n in alive.Where(n => !n.IsTool))
        {
            try
            {
                var p = Process.GetProcessById(n.Pid);
                string exe = "";
                try { exe = p.MainModule?.FileName ?? ""; } catch (Exception ex) when (IsProcessGone(ex)) { }
                if (p.StartTime.ToUniversalTime() == n.Start && MayClose(p.ProcessName, exe, p.SessionId, true, busy.Contains(n.Pid)))
                {
                    var own = windows.Where(w => w.Pid == n.Pid && w.CanAsk).ToList();
                    foreach (var w in own) PostMessage(w.Handle, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    if (own.Count > 0) { asked.Add(p); continue; }
                }
                p.Dispose();
            }
            catch (Exception ex) when (IsProcessGone(ex)) { }
        }

        var closed = new List<string>();
        var until = Environment.TickCount64 + 2000;
        foreach (var p in asked)
        {
            using (p)
            {
                var name = p.ProcessName;
                if (p.WaitForExit((int)Math.Max(0, until - Environment.TickCount64))) closed.Add(name);
            }
        }
        return closed;
    }

    private static bool IsProcessGone(Exception ex) => ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException;

    /// <summary>Programs people start others from. What comes out of one was most likely started by the user, even if an installer opened it.</summary>
    private static readonly HashSet<string> Starters = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "startmenuexperiencehost", "searchhost", "shellexperiencehost", "msedge", "chrome", "firefox", "brave", "opera", "vivaldi", "iexplore",
        "windowsterminal", "wt", "openconsole", "code", "cursor", "windsurf", "orca", "discord", "steam", "epicgameslauncher",
    };

    /// <summary>Adds every new process whose parent is already known. Windows reuses process numbers, so the start times must fit too.</summary>
    private void Look()
    {
        lock (_lock)
        {
            if (_nodes.Count == 0) return;
            var now = DateTime.UtcNow;
            var running = Running();
            foreach (var n in _nodes)
                if (n.GoneAt is null && (!running.ContainsKey(n.Pid) || StartOf(n.Pid) != n.Start)) n.GoneAt = now;

            for (bool more = true; more;)
            {
                more = false;
                foreach (var (pid, (parent, name)) in running)
                {
                    var parents = _nodes.Where(n => n.Pid == parent && !n.StartsForUser).ToList();
                    if (parents.Count == 0 || StartOf(pid) is not { } start || _nodes.Any(n => n.Pid == pid && n.Start == start)) continue;
                    if (!parents.Any(p => start >= p.Start && (p.GoneAt is null || start <= p.GoneAt))) continue;
                    _nodes.Add(new Node(pid, parent, start, false, Starters.Contains(name)));
                    more = true;
                }
            }
        }
    }

    private static DateTime? StartOf(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.StartTime.ToUniversalTime(); }
        catch (Exception ex) when (IsProcessGone(ex)) { return null; }
    }

    private static Dictionary<int, (int Parent, string Name)> Running()
    {
        var map = new Dictionary<int, (int, string)>();
        var snap = CreateToolhelp32Snapshot(2, 0);
        if (snap == new IntPtr(-1)) return map;
        try
        {
            var e = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32>() };
            for (bool ok = Process32First(snap, ref e); ok; ok = Process32Next(snap, ref e)) 
                map[(int)e.th32ProcessID] = ((int)e.th32ParentProcessID, System.IO.Path.GetFileNameWithoutExtension(e.szExeFile));
        }
        finally { CloseHandle(snap); }
        return map;
    }

    // ---- windows

    private sealed record Window(IntPtr Handle, int Pid, bool InUse, bool CanAsk);

    private static List<Window> Windows()
    {
        var list = new List<Window>();
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out uint pid);
            var cls = new StringBuilder(256);
            GetClassName(h, cls, cls.Capacity);
            var name = cls.ToString();
            // minimised windows count as visible for Windows, and so they do here
            bool inUse = IsWindowVisible(h) || name is "ConsoleWindowClass" or "PseudoConsoleWindow";
            bool helper = name is "IME" or "MSCTFIME UI" or "OleMainThreadWndClass" ||
                name.StartsWith(".NET-BroadcastEventWindow", StringComparison.Ordinal) || name.StartsWith("GDI+", StringComparison.Ordinal);
            list.Add(new Window(h, (int)pid, inUse, !inUse && !helper && GetWindow(h, 4) == IntPtr.Zero));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private const uint WM_CLOSE = 0x0010;
    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32
    {
        public uint dwSize, cntUsage, th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID, cntThreads, th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")] private static extern bool Process32First(IntPtr snap, ref PROCESSENTRY32 e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")] private static extern bool Process32Next(IntPtr snap, ref PROCESSENTRY32 e);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
}
