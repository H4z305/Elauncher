using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using EmilyLauncher.Core;
using Microsoft.Win32;

namespace EmilyLauncher;

/// <param name="Exe">The game's program file, if the store names it or the folder holds only one candidate.</param>
public sealed record GameInfo(string Source, string Id, string Name, string Launch, string Exe, string Cover, string Dir = "");

/// <summary>Finds the games that are actually installed (Steam, Epic and GOG) so the shelf is a pick-list, not a typing job.</summary>
internal static class Games
{
    private static readonly string[] NotGames =
    {
        "steamworks common redistributables", "steam linux runtime", "proton", "steamvr performance test",
        "wallpaper engine", "soundpad", "steam controller", "dedicated server",
    };

    public static string? SteamRoot()
    {
        try
        {
            var p = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (!string.IsNullOrWhiteSpace(p)) return Path.GetFullPath(p.Replace('/', '\\'));
        }
        catch { }
        var d = @"C:\Program Files (x86)\Steam";
        return Directory.Exists(d) ? d : null;
    }

    private static IEnumerable<string> SteamLibraries(string root)
    {
        yield return root;
        var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdf)) yield break;
        string text;
        try { text = File.ReadAllText(vdf); } catch { yield break; }
        foreach (Match m in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\""))
        {
            var p = m.Groups[1].Value.Replace("\\\\", "\\");
            if (!string.Equals(Path.GetFullPath(p), root, StringComparison.OrdinalIgnoreCase)) yield return p;
        }
    }

    /// <summary>Poster art from Steam's own cache (new per-app layout and the old flat one). Returns a source file or null.</summary>
    public static string? SteamCoverSource(string appId)
    {
        var root = SteamRoot();
        if (root is null) return null;
        var lc = Path.Combine(root, "appcache", "librarycache");
        try
        {
            var dir = Path.Combine(lc, appId);
            if (Directory.Exists(dir))
            {
                foreach (var name in new[] { "library_600x900.jpg", "library_capsule.jpg", "header.jpg", "library_header.jpg" })
                {
                    var f = Path.Combine(dir, name);
                    if (File.Exists(f)) return f;
                    var hit = Directory.EnumerateFiles(dir, name, SearchOption.AllDirectories).FirstOrDefault();
                    if (hit is not null) return hit;
                }
            }
            foreach (var flat in new[] { appId + "_library_600x900.jpg", appId + "_header.jpg" })
            {
                var f = Path.Combine(lc, flat);
                if (File.Exists(f)) return f;
            }
        }
        catch { }
        return null;
    }

    /// <summary>Copies the poster into our served icon cache and returns its file name.</summary>
    public static string? CacheCover(string appId)
    {
        var src = SteamCoverSource(appId);
        if (src is null) return null;
        try
        {
            Directory.CreateDirectory(Store.IconDir);
            var name = "steam-" + appId + ".jpg";
            var dst = Path.Combine(Store.IconDir, name);
            if (!File.Exists(dst) || new FileInfo(dst).Length != new FileInfo(src).Length)
                File.Copy(src, dst, true);
            return name;
        }
        catch { return null; }
    }

    public static List<GameInfo> Installed()
    {
        var list = new List<GameInfo>();
        var root = SteamRoot();
        if (root is not null)
        {
            foreach (var lib in SteamLibraries(root).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var apps = Path.Combine(lib, "steamapps");
                if (!Directory.Exists(apps)) continue;
                foreach (var acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
                {
                    try
                    {
                        var t = File.ReadAllText(acf);
                        var id = Regex.Match(t, "\"appid\"\\s+\"(\\d+)\"").Groups[1].Value;
                        var name = Regex.Match(t, "\"name\"\\s+\"([^\"]+)\"").Groups[1].Value;
                        if (id.Length == 0 || name.Length == 0) continue;
                        var low = name.ToLowerInvariant();
                        if (NotGames.Any(low.Contains)) continue;
                        var folder = Regex.Match(t, "\"installdir\"\\s+\"([^\"]+)\"").Groups[1].Value;
                        var dir = folder.Length > 0 ? Path.Combine(apps, "common", folder) : "";
                        list.Add(new GameInfo("steam", id, name, "steam://rungameid/" + id, MainExe(dir, name), CacheCover(id) ?? "", dir));
                    }
                    catch { }
                }
            }
        }

        var epic = @"C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests";
        if (Directory.Exists(epic))
        {
            foreach (var f in Directory.EnumerateFiles(epic, "*.item"))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(f));
                    var r = doc.RootElement;
                    string S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                    var name = S("DisplayName"); var app = S("AppName");
                    var ns = S("CatalogNamespace"); var item = S("CatalogItemId");
                    if (name.Length == 0 || app.Length == 0) continue;
                    var exe = Path.Combine(S("InstallLocation"), S("LaunchExecutable"));
                    var uri = $"com.epicgames.launcher://apps/{ns}%3A{item}%3A{app}?action=launch&silent=true";
                    list.Add(new GameInfo("epic", app, name, uri, File.Exists(exe) ? Path.GetFullPath(exe) : "", "", S("InstallLocation")));
                }
                catch { }
            }
        }

        try
        {
            using var gog = PcEdge.Hive("HKLM").OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
            foreach (var id in gog?.GetSubKeyNames() ?? [])
            {
                using var k = gog!.OpenSubKey(id);
                var exe = k?.GetValue("exe") as string ?? "";
                var name = k?.GetValue("gameName") as string ?? "";
                if (name.Length > 0 && File.Exists(exe) && string.IsNullOrEmpty(k!.GetValue("dependsOn") as string))
                    list.Add(new GameInfo("gog", id, name, Path.GetFullPath(exe), Path.GetFullPath(exe), "", k.GetValue("path") as string ?? Path.GetDirectoryName(exe)!));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }

        lock (FoldersLock) (_games, _gamesAt) = (list, DateTime.UtcNow);
        return list.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // ------------------------------------------------------------------ whose file is this?

    private static readonly object FoldersLock = new();
    private static List<GameInfo> _games = new();
    private static DateTime _gamesAt = DateTime.MinValue;

    /// <summary>What the stores say is installed. Read again after a minute.</summary>
    internal static Func<List<GameInfo>> Known = () =>
    {
        lock (FoldersLock) if (DateTime.UtcNow - _gamesAt < TimeSpan.FromMinutes(1)) return _games;
        return Installed();
    };

    public static bool IsGame(string uri) =>
        Regex.IsMatch(uri, @"^(steam://run|com\.epicgames\.launcher://apps/)", RegexOptions.IgnoreCase);

    /// <summary>True when the file lies in the folder of a game that Steam, Epic or GOG installed.</summary>
    public static bool Owns(string file) => Known().Any(g => g.Dir.Length > 3 && file.StartsWith(g.Dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));

    /// <summary>The program file behind steam:// or com.epicgames.launcher://, else the game's folder, else "".</summary>
    public static string FileOf(string uri)
    {
        var id = Regex.Match(uri, @"^steam://(?:rungameid|run)/(\d+)", RegexOptions.IgnoreCase).Groups[1].Value;
        var g = Known().FirstOrDefault(g => id.Length > 0 ? g.Source == "steam" && g.Id == id : g.Launch.Equals(uri, StringComparison.OrdinalIgnoreCase));
        return g is null ? "" : g.Exe.Length > 0 ? g.Exe : Directory.Exists(g.Dir) ? g.Dir : "";
    }

    private static readonly string[] NotTheGame = { "unins", "setup", "install", "crash", "redist", "dotnet", "easyanticheat", "battleye", "helper", "launcher", "config", "settings", "server", "benchmark", "touchup", "report" };

    /// <summary>Steam does not say which file is the game. Only a clear answer counts: one candidate, or one with the game's name.</summary>
    private static string MainExe(string dir, string name)
    {
        try
        {
            if (!Directory.Exists(dir)) return "";
            var exes = Directory.EnumerateFiles(dir, "*.exe").Where(f => !NotTheGame.Any(n => Path.GetFileName(f).Contains(n, StringComparison.OrdinalIgnoreCase))).Take(20).ToList();
            var same = exes.Where(f => Modules.Scanner.ProgramScanner.NormalizeName(Path.GetFileNameWithoutExtension(f)) == Modules.Scanner.ProgramScanner.NormalizeName(name)).ToList();
            return same.Count == 1 ? same[0] : exes.Count == 1 ? exes[0] : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    // ------------------------------------------------------------------ playtime + what's running

    public sealed record PlayStat(int Minutes, long LastPlayed);

    /// <summary>Playtime (minutes) and last-played (unix seconds) per Steam app, merged across every account on this PC.</summary>
    public static Dictionary<string, PlayStat> Stats()
    {
        var res = new Dictionary<string, PlayStat>();
        var root = SteamRoot();
        if (root is null) return res;
        var ud = Path.Combine(root, "userdata");
        if (!Directory.Exists(ud)) return res;

        foreach (var acct in Directory.EnumerateDirectories(ud))
        {
            var f = Path.Combine(acct, "config", "localconfig.vdf");
            if (!File.Exists(f)) continue;
            try
            {
                string text;
                using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs)) text = sr.ReadToEnd();
                foreach (var (id, minutes, last) in ParseApps(text))
                {
                    res.TryGetValue(id, out var cur);
                    res[id] = new PlayStat((cur?.Minutes ?? 0) + minutes, Math.Max(cur?.LastPlayed ?? 0, last));
                }
            }
            catch { }
        }
        return res;
    }

    /// <summary>Minimal VDF walk: finds "Apps" { "&lt;id&gt;" { "LastPlayed" "…" "Playtime" "…" } }.</summary>
    private static IEnumerable<(string Id, int Minutes, long Last)> ParseApps(string text)
    {
        // tokenise into quoted strings and braces
        var toks = new List<string>();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '"')
            {
                var sb = new System.Text.StringBuilder();
                for (i++; i < text.Length && text[i] != '"'; i++)
                {
                    if (text[i] == '\\' && i + 1 < text.Length) i++;
                    sb.Append(text[i]);
                }
                toks.Add("s:" + sb);
            }
            else if (c == '{') toks.Add("{");
            else if (c == '}') toks.Add("}");
        }

        int depth = 0, appsDepth = -1;
        for (int i = 0; i < toks.Count; i++)
        {
            var t = toks[i];
            if (t == "{") { depth++; continue; }
            if (t == "}") { if (depth == appsDepth) appsDepth = -1; depth--; continue; }
            if (appsDepth < 0)
            {
                if (t.Equals("s:Apps", StringComparison.OrdinalIgnoreCase) && i + 1 < toks.Count && toks[i + 1] == "{")
                    appsDepth = depth + 1;
                continue;
            }
            // inside "Apps": key followed by a block = one app
            if (depth == appsDepth && t.StartsWith("s:") && i + 1 < toks.Count && toks[i + 1] == "{")
            {
                var id = t[2..];
                int j = i + 2, d = 1; int minutes = 0; long last = 0;
                while (j < toks.Count && d > 0)
                {
                    var u = toks[j];
                    if (u == "{") d++;
                    else if (u == "}") d--;
                    else if (d == 1 && u.StartsWith("s:") && j + 1 < toks.Count && toks[j + 1].StartsWith("s:"))
                    {
                        var key = u[2..]; var val = toks[j + 1][2..];
                        if (key.Equals("Playtime", StringComparison.OrdinalIgnoreCase)) int.TryParse(val, out minutes);
                        else if (key.Equals("LastPlayed", StringComparison.OrdinalIgnoreCase)) long.TryParse(val, out last);
                    }
                    j++;
                }
                if (id.All(char.IsDigit) && (minutes > 0 || last > 0)) yield return (id, minutes, last);
                i = j - 1;
            }
        }
    }

    /// <summary>The Steam app id of the game running right now, or null (Steam writes it to the registry).</summary>
    public static string? RunningAppId()
    {
        try
        {
            var v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "RunningAppID", 0);
            if (v is int i && i > 0) return i.ToString();
        }
        catch { }
        return null;
    }
}
