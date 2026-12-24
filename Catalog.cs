using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using EmilyLauncher.Core;

namespace EmilyLauncher;

public sealed record StartItem(string Name, string Target, string Args, string Lnk);

/// <summary>Everything the host knows about the machine: path checks, Start Menu index, icon cache.</summary>
internal static class Catalog
{
    private static readonly string[] UntrackedExes =
        { "chrome", "msedge", "explorer", "cmd", "powershell", "pwsh", "wt", "conhost", "notepad", "code" };

    public static string Expand(string s) => Environment.ExpandEnvironmentVariables(s ?? "");

    /// <summary>The entry is on a drive or network place that is not connected right now, so nobody can say that it is gone.</summary>
    public static bool IsOffline(AppEntry e)
    {
        var p = Expand(e.Path).Trim().Trim('"');
        if (e.Kind is "group" or "url" || !Path.IsPathFullyQualified(p)) return false;
        return Path.GetPathRoot(p) is { Length: > 0 } root && !PcEdge.DriveThere(root);
    }

    /// <summary>Does this entry point at something that can actually be launched?</summary>
    public static bool Exists(AppEntry e)
    {
        if (e.Kind == "group") return true;
        var p = Expand(e.Path).Trim();
        if (p.Length == 0) return false;
        if (e.Kind == "url") return true;
        if (p.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) return true;
        if (e.Kind == "folder") return Directory.Exists(p);
        if (PcEdge.PathThere(p)) return true;
        // bare command names (cmd.exe, notepad.exe, wt.exe) resolve through PATH
        if (!p.Contains('\\') && !p.Contains('/')) return OnPath(p) is not null;
        return false;
    }

    public static IReadOnlyList<string> GetEffectivePathDirs(
        string? processPath = null,
        string? userPath = null,
        string? machinePath = null,
        string? userProfile = null,
        string? appData = null,
        string? localAppData = null)
    {
        var dirs = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddChunk(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var expanded = Expand(part.Trim('"')).Trim();
                if (expanded.Length == 0) continue;
                try
                {
                    var full = Path.GetFullPath(expanded);
                    if (seen.Add(full)) dirs.Add(full);
                }
                catch
                {
                    if (seen.Add(expanded)) dirs.Add(expanded);
                }
            }
        }

        // Read process PATH plus full User/Machine registry PATH (Windows Explorer truncates >4 KB PATH
        // and lags behind post-logon edits) and standard user CLI install directories.
        AddChunk(processPath ?? Environment.GetEnvironmentVariable("PATH"));
        AddChunk(userPath ?? SafeGetEnvVar("PATH", EnvironmentVariableTarget.User));
        AddChunk(machinePath ?? SafeGetEnvVar("PATH", EnvironmentVariableTarget.Machine));

        var home = userProfile ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roaming = appData ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = localAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var extra in new[]
        {
            string.IsNullOrWhiteSpace(home) ? "" : Path.Combine(home, ".local", "bin"),
            string.IsNullOrWhiteSpace(roaming) ? "" : Path.Combine(roaming, "npm"),
            string.IsNullOrWhiteSpace(local) ? "" : Path.Combine(local, "pnpm"),
            string.IsNullOrWhiteSpace(home) ? "" : Path.Combine(home, ".cargo", "bin"),
            string.IsNullOrWhiteSpace(local) ? "" : Path.Combine(local, "Programs", "Ollama"),
            string.IsNullOrWhiteSpace(local) ? "" : Path.Combine(local, "Microsoft", "WinGet", "Links"),
            string.IsNullOrWhiteSpace(local) ? "" : Path.Combine(local, "Programs", "orca", "resources", "bin"),
            string.IsNullOrWhiteSpace(local) ? "" : Path.Combine(local, "agy", "bin"),
        })
        {
            if (string.IsNullOrWhiteSpace(extra)) continue;
            try
            {
                var full = Path.GetFullPath(extra);
                if (Directory.Exists(full) && seen.Add(full)) dirs.Add(full);
            }
            catch { }
        }

        return dirs;
    }

    private static string? SafeGetEnvVar(string name, EnvironmentVariableTarget target)
    {
        try { return Environment.GetEnvironmentVariable(name, target); }
        catch { return null; }
    }

    public static string? OnPath(string file, IEnumerable<string>? dirsOverride = null)
    {
        var dirs = dirsOverride ?? GetEffectivePathDirs();
        var exts = Path.HasExtension(file)
            ? new[] { "" }
            : new[] { ".exe", ".cmd", ".bat", ".com", "" };
        foreach (var d in dirs)
            foreach (var x in exts)
            {
                try
                {
                    var f = Path.Combine(d.Trim('"'), file + x);
                    if (File.Exists(f)) return f;
                }
                catch { }
            }
        return null;
    }

    /// <summary>Process name to watch for the "running" dot, or null when it can't be tracked reliably.</summary>
    public static string? ProcessName(AppEntry e)
    {
        if (e.Kind == "url" && e.Icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return Path.GetFileNameWithoutExtension(Expand(e.Icon)).ToLowerInvariant();   // Epic: the entry's icon source is the game exe
        if (e.Kind != "app") return null;
        var p = Expand(e.Path);
        if (p.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) return null;
        if (p.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) p = Expand(ResolveShortcut(p).Target);
        if (!p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        var n = Path.GetFileNameWithoutExtension(p).ToLowerInvariant();
        return UntrackedExes.Contains(n) ? null : n;
    }

    // ------------------------------------------------------------------ Start Menu

    public static List<StartItem> IndexStartMenu()
    {
        var roots = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
        };
        var skip = new[] { "uninstall", "readme", "release notes", "documentation", "license", "website", "help", "manual", "changelog" };
        var items = new List<StartItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return items;
        dynamic? shell = null;
        try { shell = Activator.CreateInstance(shellType); } catch { }
        if (shell is null) return items;

        foreach (var root in roots.Where(Directory.Exists))
        {
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories).ToList(); }
            catch { continue; }

            foreach (var lnk in files)
            {
                var name = Path.GetFileNameWithoutExtension(lnk);
                if (skip.Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase))) continue;
                try
                {
                    dynamic sc = shell.CreateShortcut(lnk);
                    string target = MsiTarget(lnk, sc.TargetPath ?? "");
                    string args = sc.Arguments ?? "";
                    if (string.IsNullOrWhiteSpace(target) || !File.Exists(target)) continue;
                    var ext = Path.GetExtension(target).ToLowerInvariant();
                    if (ext is not (".exe" or ".bat" or ".cmd")) continue;
                    if (Path.GetFileName(target).StartsWith("unins", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!seen.Add(target + "|" + args)) continue;
                    items.Add(new StartItem(name, target, args, lnk));
                }
                catch { /* unreadable shortcut — ignore */ }
            }
        }
        return items.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string Norm(string s) =>
        new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    /// <summary>Find where an app moved to by matching its name or exe file name against the Start Menu.</summary>
    public static StartItem? Repair(AppEntry e, List<StartItem> index)
    {
        var name = Norm(e.Name);
        var exe = Norm(Path.GetFileNameWithoutExtension(Expand(e.Path)));
        return index.FirstOrDefault(i => Norm(i.Name) == name)
            ?? (exe.Length > 2 ? index.FirstOrDefault(i => Norm(Path.GetFileNameWithoutExtension(i.Target)) == exe) : null);
    }

    // ------------------------------------------------------------------ icons

    /// <summary>What to ask the shell for when drawing this entry's icon.</summary>
    private static string? IconSource(AppEntry e)
    {
        if (!string.IsNullOrWhiteSpace(e.Icon)) return Expand(e.Icon);
        if (e.Kind == "url") return null;                       // letter tile looks better than a generic globe
        var p = Expand(e.Path);
        if (p.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) return p;
        // explorer.exe shell:AppsFolder\<AUMID>  →  the packaged app's own icon
        var a = Expand(e.Args).Trim().Trim('"');
        if (a.StartsWith("shell:AppsFolder", StringComparison.OrdinalIgnoreCase)) return a;
        // cmd.exe /k cd ... launchers all share cmd's icon; a letter tile is clearer
        if (Path.GetFileName(p).Equals("cmd.exe", StringComparison.OrdinalIgnoreCase)) return null;
        if (p.Length == 0) return null;
        if (!p.Contains('\\')) p = OnPath(p) ?? p;
        return p;
    }

    private static readonly object IconLock = new();

    /// <summary>Make sure a cached PNG exists for each entry. Returns id → file name (only for ones that have an icon).</summary>
    public static Task<Dictionary<string, string>> EnsureIcons(IEnumerable<AppEntry> entries)
    {
        var list = entries.ToList();
        var tcs = new TaskCompletionSource<Dictionary<string, string>>();
        var t = new Thread(() =>
        {
            var map = new Dictionary<string, string>();
            // Two refreshes can overlap (startup + the first config save); serialise them so they
            // never write the same file at once.
            lock (IconLock)
            {
                try { Directory.CreateDirectory(Store.IconDir); } catch { }
                foreach (var e in list)
                {
                    try
                    {
                        var src = IconSource(e);
                        if (src is null) continue;
                        var file = Hash(src) + ".png";
                        var full = Path.Combine(Store.IconDir, file);
                        if (!File.Exists(full))
                        {
                            var png = Native.ShellIconPng(src);
                            if (png is null || png.Length < 200) continue;
                            var tmp = full + "." + Environment.CurrentManagedThreadId + ".tmp";
                            File.WriteAllBytes(tmp, png);
                            File.Move(tmp, full, true);
                        }
                        map[e.Id] = file;
                    }
                    catch (Exception ex) { Log.Error("icon for " + e.Name, ex); }   // one bad icon must not stop the rest
                }
            }
            tcs.SetResult(map);
        });
        t.SetApartmentState(ApartmentState.STA);   // the shell wants an STA
        t.IsBackground = true;
        t.Start();
        return tcs.Task;
    }

    private static string Hash(string s)
    {
        var b = SHA1.HashData(Encoding.UTF8.GetBytes(s.ToLowerInvariant()));
        return Convert.ToHexString(b, 0, 8).ToLowerInvariant();
    }

    // ------------------------------------------------------------------ switching to a running app

    public static bool FocusRunning(AppEntry e)
    {
        var n = ProcessName(e);
        if (n is null) return false;
        foreach (var p in Process.GetProcessesByName(n))
        {
            try
            {
                var h = p.MainWindowHandle;
                if (h == IntPtr.Zero) continue;
                if (Native.IsIconic(h)) Native.ShowWindow(h, Native.SW_RESTORE);
                if (Native.SetForegroundWindow(h)) return true;
            }
            catch { }
            finally { p.Dispose(); }
        }
        return false;
    }

    // ------------------------------------------------------------------ shortcuts

    private static readonly Dictionary<string, (DateTime Written, (string Target, string Args) Leads)> LnkCache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Target + arguments of a .lnk (cached until the file changes; empty strings when it can't be read).</summary>
    public static (string Target, string Args) ResolveShortcut(string lnk)
    {
        lock (LnkCache)
        {
            var written = File.GetLastWriteTimeUtc(lnk);
            if (LnkCache.TryGetValue(lnk, out var c) && c.Written == written) return c.Leads;
            (string, string) r = ("", "");
            try
            {
                var t = Type.GetTypeFromProgID("WScript.Shell");
                if (t is not null)
                {
                    dynamic shell = Activator.CreateInstance(t)!;
                    dynamic sc = shell.CreateShortcut(lnk);
                    r = (MsiTarget(lnk, (string)(sc.TargetPath ?? "")), (string)(sc.Arguments ?? ""));
                }
            }
            catch { }
            LnkCache[lnk] = (written, r);
            return r;
        }
    }

    [DllImport("msi.dll", CharSet = CharSet.Unicode)] private static extern int MsiGetShortcutTarget(string lnk, StringBuilder product, StringBuilder feature, StringBuilder component);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] private static extern int MsiGetComponentPath(string product, string component, StringBuilder path, ref int size);

    /// <summary>Shortcuts made by an .msi point at an icon in Windows\Installer; Windows Installer knows the program behind it.</summary>
    private static string MsiTarget(string lnk, string target)
    {
        if (target.Length > 0 && !target.Contains(@"\Installer\{", StringComparison.OrdinalIgnoreCase)) return target;
        StringBuilder product = new(39), feature = new(39), component = new(39), path = new(1024);
        int size = path.Capacity;
        if (MsiGetShortcutTarget(lnk, product, feature, component) != 0) return target;
        return MsiGetComponentPath(product.ToString(), component.ToString(), path, ref size) is 3 or 4 && File.Exists(path.ToString()) ? path.ToString() : target;
    }

    /// <summary>The "Run as administrator" checkbox on a shortcut (SLDF_RUNAS_USER in the .lnk header).</summary>
    public static bool LnkRunsAsAdmin(string lnk)
    {
        try
        {
            var b = File.ReadAllBytes(lnk);
            return b.Length > 24 && (BitConverter.ToUInt32(b, 0x14) & 0x2000) != 0;
        }
        catch { return false; }
    }

    // ------------------------------------------------------------------ services (ports)

    public static async Task<HashSet<int>> OpenPorts(IEnumerable<int> ports)
    {
        var open = new HashSet<int>();
        var tasks = ports.Distinct().Where(p => p > 0).Select(async p =>
        {
            try
            {
                using var c = new TcpClient();
                var t = c.ConnectAsync("127.0.0.1", p);
                if (await Task.WhenAny(t, Task.Delay(200)) == t && c.Connected) lock (open) open.Add(p);
            }
            catch { }
        });
        await Task.WhenAll(tasks);
        return open;
    }

    private static readonly string[] Untouchable =
        { "system", "idle", "svchost", "lsass", "csrss", "wininit", "winlogon", "services", "smss", "explorer", "dwm", "elauncher" };

    /// <summary>PID + name of whatever is LISTENING on the port (via netstat).</summary>
    public static (int Pid, string Name)? ListenerOn(int port)
    {
        try
        {
            var psi = new ProcessStartInfo("netstat.exe", "-ano -p tcp")
            { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi)!;
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(3000);
            foreach (Match m in Regex.Matches(text, @"^\s*TCP\s+\S+:(\d+)\s+\S+\s+LISTENING\s+(\d+)", RegexOptions.Multiline))
            {
                if (int.Parse(m.Groups[1].Value) != port) continue;
                int pid = int.Parse(m.Groups[2].Value);
                try { return (pid, Process.GetProcessById(pid).ProcessName); } catch { return (pid, "?"); }
            }
        }
        catch { }
        return null;
    }

    /// <summary>Stops the service listening on a port (the whole process tree). Refuses system processes.</summary>
    public static (bool Ok, string Message) StopPort(int port)
    {
        var l = ListenerOn(port);
        if (l is null) return (false, $"Nothing is listening on :{port}.");
        var (pid, name) = l.Value;
        if (pid <= 4 || Untouchable.Contains(name.ToLowerInvariant()))
            return (false, $"{name} is a protected process — not stopping it.");
        try
        {
            var psi = new ProcessStartInfo("taskkill.exe", $"/PID {pid} /T /F")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using var k = Process.Start(psi)!;
            k.WaitForExit(5000);
            return k.ExitCode == 0 ? (true, $"Stopped {name} (:{port})") : (false, $"Couldn't stop {name} (exit {k.ExitCode}).");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }
}
