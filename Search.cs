using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace EmilyLauncher;

public sealed record FileHit(string Name, string Dir, long Size, string Modified, bool IsFolder);
public sealed record RecentItem(string Label, string Path, string Kind, string Exe, string Args);

/// <summary>File search through Everything's `es.exe` + "recent files/projects" per app (jump-list-style).</summary>
internal static class FileSearch
{
    private static string? Es()
    {
        var c = Path.Combine(Core.Paths.ToolsDir, "es.exe");
        return File.Exists(c) ? c : Catalog.OnPath("es");
    }

    private static DateTime _tryStart = DateTime.MinValue;

    /// <summary>On this PC Everything runs as a service (session 0); the search client needs its tray instance in this session.</summary>
    private static void EnsureClient()
    {
        if ((DateTime.UtcNow - _tryStart).TotalSeconds < 20) return;
        _tryStart = DateTime.UtcNow;
        try
        {
            int me = Process.GetCurrentProcess().SessionId;
            if (Process.GetProcessesByName("Everything").Any(p => p.SessionId == me)) return;
            foreach (var exe in new[] { @"C:\Program Files\Everything\Everything.exe", @"C:\Program Files (x86)\Everything\Everything.exe" })
                if (File.Exists(exe))
                {
                    Process.Start(new ProcessStartInfo(exe, "-startup") { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
                    System.Threading.Thread.Sleep(2500);
                    return;
                }
        }
        catch { }
    }

    public static async Task<(List<FileHit> Hits, string Error)> Search(string query, int max = 25)
    {
        var es = Es();
        if (es is null) return (new(), "es.exe is missing.");
        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                         .Select(t => t.TrimStart('-')).Where(t => t.Length > 0).ToList();
        if (terms.Count == 0) return (new(), "");

        for (int attempt = 0; attempt < 2; attempt++)
        {
            var psi = new ProcessStartInfo(es)
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8 };
            foreach (var a in new[] { "-n", max.ToString(), "-sort", "date-modified-descending", "-csv", "-name", "-path-column", "-size", "-date-modified" }) psi.ArgumentList.Add(a);
            foreach (var t in terms) psi.ArgumentList.Add(t);

            try
            {
                using var p = Process.Start(psi)!;
                var outTask = p.StandardOutput.ReadToEndAsync();
                var errTask = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(4000)) { try { p.Kill(); } catch { } return (new(), "Search timed out."); }
                var text = await outTask; var err = await errTask;
                if (p.ExitCode == 8 || err.Contains("IPC", StringComparison.OrdinalIgnoreCase))
                {
                    if (attempt == 0) { await Task.Run(EnsureClient); continue; }
                    return (new(), "Everything isn't running.");
                }
                return (Parse(text), "");
            }
            catch (Exception ex) { return (new(), ex.Message); }
        }
        return (new(), "Everything isn't running.");
    }

    private static List<FileHit> Parse(string csv)
    {
        var hits = new List<FileHit>();
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        foreach (var line in lines.Skip(1))
        {
            var f = SplitCsv(line.TrimEnd('\r'));
            if (f.Count < 2) continue;
            long size = f.Count > 2 && long.TryParse(f[2], out var s) ? s : -1;
            hits.Add(new FileHit(f[0], f[1], size < 0 ? 0 : size, f.Count > 3 ? f[3] : "", size < 0));
        }
        return hits;
    }

    private static List<string> SplitCsv(string line)
    {
        var res = new List<string>(); var sb = new StringBuilder(); bool q = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (q) { if (c == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else q = false; } else sb.Append(c); }
            else if (c == '"') q = true;
            else if (c == ',') { res.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        res.Add(sb.ToString());
        return res;
    }
}

internal static class Recents
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(int flags, int str, string assoc, string? extra, System.Text.StringBuilder? outBuf, ref int len);

    private static readonly Dictionary<string, string> AssocCache = new(StringComparer.OrdinalIgnoreCase);

    private static string HandlerFor(string ext)
    {
        if (AssocCache.TryGetValue(ext, out var c)) return c;
        string r = "";
        try
        {
            int len = 0;
            AssocQueryString(0x40 /*ASSOCF_NOTRUNCATE*/ | 0x20 /*INIT_IGNOREUNKNOWN*/, 2 /*ASSOCSTR_EXECUTABLE*/, ext, null, null, ref len);
            if (len > 0)
            {
                var sb = new StringBuilder(len);
                if (AssocQueryString(0x40 | 0x20, 2, ext, null, sb, ref len) == 0) r = sb.ToString();
            }
        }
        catch { }
        AssocCache[ext] = r;
        return r;
    }

    /// <summary>Recent files/projects for the program an entry launches.</summary>
    public static List<RecentItem> For(AppEntry e, int max = 12)
    {
        var res = new List<RecentItem>();
        try
        {
            var exePath = Catalog.Expand(e.Path);
            if (exePath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) exePath = Catalog.Expand(Catalog.ResolveShortcut(exePath).Target);
            var exeName = Path.GetFileName(exePath).ToLowerInvariant();

            if (exeName == "code.exe") res.AddRange(VsCode(exePath));
            else if (exeName == "obsidian.exe") res.AddRange(Obsidian(exePath));
            if (res.Count < max) res.AddRange(WindowsRecent(exePath).Where(r => !res.Any(x => x.Path.Equals(r.Path, StringComparison.OrdinalIgnoreCase))));
        }
        catch { }
        return res.Take(max).ToList();
    }

    private static string FromUri(string uri)
    {
        try { return new Uri(uri).LocalPath; } catch { return uri; }
    }

    private static IEnumerable<RecentItem> VsCode(string exe)
    {
        var db = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Code", "User", "globalStorage", "state.vscdb");
        if (!File.Exists(db)) yield break;
        var items = new List<RecentItem>();
        try
        {
            // copy first: VS Code keeps the file open
            var tmp = Path.Combine(Path.GetTempPath(), "el-vscdb-" + Guid.NewGuid().ToString("N")[..6] + ".db");
            File.Copy(db, tmp, true);
            try
            {
                using var con = new SqliteConnection($"Data Source={tmp};Mode=ReadOnly;Pooling=False");
                con.Open();
                using var cmd = con.CreateCommand();
                cmd.CommandText = "SELECT value FROM ItemTable WHERE key = 'history.recentlyOpenedPathsList'";
                var raw = cmd.ExecuteScalar();
                var json = raw is byte[] b ? Encoding.UTF8.GetString(b) : raw?.ToString() ?? "";
                if (json.Length > 0)
                {
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("entries", out var entries))
                        foreach (var en in entries.EnumerateArray())
                        {
                            string? p = null; string kind = "folder";
                            if (en.TryGetProperty("folderUri", out var fu)) p = FromUri(fu.GetString() ?? "");
                            else if (en.TryGetProperty("fileUri", out var fi)) { p = FromUri(fi.GetString() ?? ""); kind = "file"; }
                            else if (en.TryGetProperty("workspace", out var ws) && ws.TryGetProperty("configPath", out var cp)) { p = FromUri(cp.GetString() ?? ""); kind = "file"; }
                            if (string.IsNullOrEmpty(p) || !(File.Exists(p) || Directory.Exists(p))) continue;
                            var label = Path.GetFileName(p.TrimEnd('\\'));
                            items.Add(new RecentItem(label.Length > 0 ? label : p, p, kind, exe, "\"" + p + "\""));
                        }
                }
            }
            finally { try { File.Delete(tmp); } catch { } }
        }
        catch { }
        if (items.Count == 0)
        {
            // fallback: the last window's folder from Code's own storage.json
            try
            {
                var sj = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Code", "User", "globalStorage", "storage.json");
                if (File.Exists(sj))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(sj));
                    if (doc.RootElement.TryGetProperty("backupWorkspaces", out var bw) && bw.TryGetProperty("folders", out var fl))
                        foreach (var f in fl.EnumerateArray())
                            if (f.TryGetProperty("folderUri", out var fu))
                            {
                                var p = FromUri(fu.GetString() ?? "");
                                if (Directory.Exists(p)) items.Add(new RecentItem(Path.GetFileName(p.TrimEnd('\\')), p, "folder", exe, "\"" + p + "\""));
                            }
                }
            }
            catch { }
        }
        foreach (var i in items) yield return i;
    }

    private static IEnumerable<RecentItem> Obsidian(string exe)
    {
        var f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obsidian", "obsidian.json");
        if (!File.Exists(f)) yield break;
        var items = new List<(long Ts, RecentItem Item)>();
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(f));
            if (doc.RootElement.TryGetProperty("vaults", out var vaults))
                foreach (var v in vaults.EnumerateObject())
                {
                    if (!v.Value.TryGetProperty("path", out var pp)) continue;
                    var p = pp.GetString() ?? "";
                    if (!Directory.Exists(p)) continue;
                    long ts = v.Value.TryGetProperty("ts", out var t) && t.TryGetInt64(out var tv) ? tv : 0;
                    items.Add((ts, new RecentItem("Vault: " + Path.GetFileName(p), p, "uri", "", "obsidian://open?path=" + Uri.EscapeDataString(p))));
                }
        }
        catch { }
        foreach (var (_, item) in items.OrderByDescending(x => x.Ts)) yield return item;
    }

    private static IEnumerable<RecentItem> WindowsRecent(string exePath)
    {
        var dir = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
        if (!Directory.Exists(dir) || exePath.Length == 0) yield break;
        var exeFull = exePath;
        var exeFile = Path.GetFileName(exePath);
        var found = new List<RecentItem>();

        IEnumerable<FileInfo> lnks;
        try { lnks = new DirectoryInfo(dir).GetFiles("*.lnk").OrderByDescending(f => f.LastWriteTime).Take(250).ToList(); }
        catch { yield break; }

        foreach (var l in lnks)
        {
            var (target, _) = Catalog.ResolveShortcut(l.FullName);
            if (string.IsNullOrEmpty(target)) continue;
            string ext = Path.GetExtension(target);
            if (ext.Length == 0 || !File.Exists(target)) continue;
            var handler = HandlerFor(ext);
            if (handler.Length == 0) continue;
            if (!(handler.Equals(exeFull, StringComparison.OrdinalIgnoreCase) ||
                  Path.GetFileName(handler).Equals(exeFile, StringComparison.OrdinalIgnoreCase))) continue;
            found.Add(new RecentItem(Path.GetFileName(target), target, "file", "", ""));
            if (found.Count >= 12) break;
        }
        foreach (var f in found) yield return f;
    }
}
