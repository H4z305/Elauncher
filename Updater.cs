using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

namespace EmilyLauncher;

public sealed record UpdateInfo(string Version, string Url, string Sha256, string Notes);

/// <summary>
/// Update feed = a small JSON file (local path or https:// URL) or GitHub Releases API payload:
///   { "version": "2.1.1", "url": "Elauncher-Setup-2.1.1.exe", "sha256": "…", "notes": "…" }
/// "url" may be relative to the feed. The installer is verified against sha256 before it ever runs.
/// </summary>
internal static class Updater
{
    public const string GitHubRepo = "H4z305/Elauncher";

    public static string GitHubLatestFeedUrl =>
        $"https://github.com/{GitHubRepo}/releases/latest/download/latest.json";

    public static string GitHubLatestApiUrl =>
        $"https://api.github.com/repos/{GitHubRepo}/releases/latest";

    public static string LocalFeedPath =>
        Path.Combine(AppContext.BaseDirectory, "..", "releases", "latest.json");

#if DEBUG
    public static string DefaultFeed => File.Exists(LocalFeedPath) ? LocalFeedPath : GitHubLatestFeedUrl;
#else
    // Next to an installed copy, any program of the user could put a file there.
    public static string DefaultFeed => GitHubLatestFeedUrl;
#endif

    public static Version Current =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        var ver = (Assembly.GetExecutingAssembly().GetName().Version ?? new Version(2, 0, 2)).ToString(3);
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"Elauncher/{ver}");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return c;
    }

    /// <summary>Where the feed lives: user setting, else ELAUNCHER_FEED, else (debug builds only) local releases/latest.json, else GitHub Releases.</summary>
    public static string ResolveFeed(string configured)
    {
        if (!string.IsNullOrWhiteSpace(configured)) return Environment.ExpandEnvironmentVariables(configured.Trim());
        var envFeed = Environment.GetEnvironmentVariable("ELAUNCHER_FEED")
            ?? Environment.GetEnvironmentVariable("EMILY_LAUNCHER_FEED");
        if (!string.IsNullOrWhiteSpace(envFeed)) return Environment.ExpandEnvironmentVariables(envFeed.Trim());
        return DefaultFeed;
    }

    private static bool IsUrl(string s) =>
        s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    /// <summary>Over plain http, anyone on the way could change the address, the hash and the installer together.</summary>
    internal const string NeedsHttps = "Updates are only loaded over https.";
    private static bool IsPlainHttp(string s) => s.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    public static bool TryParseVersion(string s, out Version v)
    {
        // "1.2.1", "v1.2.1", "1.2.1-beta" → 1.2.1
        s = (s ?? "").Trim().TrimStart('v', 'V');
        var cut = s.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut > 0) s = s[..cut];
        if (Version.TryParse(s, out var parsed) && parsed is not null)
        {
            // Assembly versions are 4-part; normalise so 1.2.1 == 1.2.1.0
            v = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0), Math.Max(parsed.Revision, 0));
            return true;
        }
        v = new Version(0, 0, 0, 0);
        return false;
    }

    internal static (UpdateInfo? Info, string Error) ParseFeedJson(string json, string feedBase)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        string S(JsonElement obj, string k) => obj.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        // Standard latest.json schema
        var version = S(r, "version");
        var url = S(r, "url");
        var sha = S(r, "sha256");
        var notes = S(r, "notes");

        // Fallback: GitHub Releases API JSON schema
        if ((version.Length == 0 || url.Length == 0) &&
            r.TryGetProperty("tag_name", out var tagEl) && tagEl.ValueKind == JsonValueKind.String)
        {
            version = (tagEl.GetString() ?? "").Trim().TrimStart('v', 'V');
            notes = S(r, "body");
            if (r.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    var name = S(asset, "name");
                    if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    url = S(asset, "browser_download_url");
                    var digest = S(asset, "digest");
                    if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                        sha = digest["sha256:".Length..].Trim();
                    break;
                }
            }
        }

        if (version.Length == 0 || url.Length == 0) return (null, "Feed is missing version/url.");
        if (!TryParseVersion(version, out _)) return (null, "Feed version isn't valid: " + version);

        if (!IsUrl(url) && !Path.IsPathRooted(url))
        {
            url = IsUrl(feedBase)
                ? new Uri(new Uri(feedBase), url).ToString()
                : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(feedBase)) ?? "", url));
        }
        if (IsPlainHttp(url)) return (null, NeedsHttps);
        return (new UpdateInfo(version, url, sha, notes), "");
    }

    /// <summary>Returns the feed's release (whether or not it's newer) or null with an error message.</summary>
    public static async Task<(UpdateInfo? Info, string Error)> Fetch(string feed)
    {
        if (IsPlainHttp(feed)) return (null, NeedsHttps);
        try
        {
            string json;
            if (IsUrl(feed))
            {
                try
                {
                    json = await Http.GetStringAsync(feed);
                }
                catch when (string.Equals(feed, GitHubLatestFeedUrl, StringComparison.OrdinalIgnoreCase))
                {
                    // Fallback to GitHub Releases API in case latest.json wasn't attached directly
                    json = await Http.GetStringAsync(GitHubLatestApiUrl);
                }
            }
            else if (File.Exists(feed)) json = await File.ReadAllTextAsync(feed);
            else return (null, "Update feed not found: " + feed);

            return ParseFeedJson(json, feed);
        }
        catch (Exception ex) { return (null, ex.Message); }
    }

    public static bool IsNewer(UpdateInfo info) =>
        TryParseVersion(info.Version, out var v) && v > Current;

    /// <summary>Copies/downloads the installer to a temp file and verifies its SHA-256.</summary>
    public static async Task<(string? Path, string Error)> Download(UpdateInfo info)
    {
        if (IsPlainHttp(info.Url)) return (null, NeedsHttps);
        try
        {
            var tmp = Path.Combine(Path.GetTempPath(), "Elauncher-Setup-" + info.Version + ".exe");
            if (IsUrl(info.Url))
            {
                using var resp = await Http.GetAsync(info.Url, HttpCompletionOption.ResponseHeadersRead);
                resp.EnsureSuccessStatusCode();
                await using var fs = File.Create(tmp);
                await resp.Content.CopyToAsync(fs);
            }
            else
            {
                if (!File.Exists(info.Url)) return (null, "Installer not found: " + info.Url);
                File.Copy(info.Url, tmp, true);
            }

            if (info.Sha256.Length > 0)
            {
                await using var s = File.OpenRead(tmp);
                var got = Convert.ToHexString(await SHA256.HashDataAsync(s));
                if (!string.Equals(got, info.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(tmp); } catch { }
                    return (null, "The installer's checksum doesn't match the feed — not running it.");
                }
            }
            else return (null, "The feed has no checksum, so I won't run the installer.");
            return (tmp, "");
        }
        catch (Exception ex) { return (null, ex.Message); }
    }

    /// <summary>Runs the installer silently; it closes this app, replaces the files and relaunches it in the tray.</summary>
    public static void RunSilent(string setupPath)
    {
        var psi = new ProcessStartInfo(setupPath)
        {
            UseShellExecute = true,
            Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /FORCECLOSEAPPLICATIONS",
        };
        Process.Start(psi)?.Dispose();
    }
}
