using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher;

public sealed record UpdateInfo(string Version, string Url, string Sha256, string Notes);

/// <summary>
/// Update feed = a small JSON file (local path or https:// URL) or GitHub Releases API payload:
///   { "version": "2.2.0", "url": "Elauncher-Setup-2.2.0.exe", "sha256": "…", "notes": "…" }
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

    internal static HttpClient Http = CreateHttpClient();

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

    // ------------------------------------------------------------------ download, keep, install

    private const string Prefix = "Elauncher-Setup-";

    /// <summary>The version is part of a file name, so only numbers get that far.</summary>
    private static string FileFor(UpdateInfo info)
    {
        TryParseVersion(info.Version, out var v);
        return Path.Combine(Paths.UpdatesDir, $"{Prefix}{v.ToString(3)}.exe");
    }

    private static async Task<bool> Matches(string file, string sha256, CancellationToken ct = default)
    {
        await using var s = File.OpenRead(file);
        return Convert.ToHexString(await SHA256.HashDataAsync(s, ct)).Equals(sha256.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The verified installer from an earlier download, or null.</summary>
    public static async Task<string?> Staged(UpdateInfo info)
    {
        var file = FileFor(info);
        try { return info.Sha256.Length > 0 && File.Exists(file) && await Matches(file, info.Sha256) ? file : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Downloads the installer into our own folder and verifies its SHA-256. What arrived before a lost connection is kept,
    /// and the next call goes on from there. Nothing that fails the check stays.
    /// </summary>
    public static async Task<(string? Path, string Error)> Download(UpdateInfo info, Action<int>? percent = null, CancellationToken ct = default)
    {
        if (IsPlainHttp(info.Url)) return (null, NeedsHttps);
        if (info.Sha256.Length == 0) return (null, "The feed has no checksum, so the installer will not run.");
        var file = FileFor(info);
        var part = file + ".part";
        try
        {
            if (await Staged(info) is { } ready) return (ready, "");
            Directory.CreateDirectory(Paths.UpdatesDir);
            CleanUp(keep: file);
            if (IsUrl(info.Url)) await Fetch(info.Url, part, percent, ct);
            else if (File.Exists(info.Url)) File.Copy(info.Url, part, true);
            else return (null, "Installer not found: " + info.Url);

            if (!await Matches(part, info.Sha256, ct))
            {
                File.Delete(part);
                return (null, "The installer's checksum doesn't match the feed, so it was deleted.");
            }
            File.Move(part, file, true);
            percent?.Invoke(100);
            return (file, "");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return (null, ""); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return (null, ex is OperationCanceledException ? "The download stopped answering." : ex.Message);
        }
    }

    private static async Task Fetch(string url, string part, Action<int>? percent, CancellationToken ct)
    {
        long have = File.Exists(part) ? new FileInfo(part).Length : 0;
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (have > 0) request.Headers.Range = new RangeHeaderValue(have, null);
        using var resp = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (resp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable) return;   // all of it is here already; the checksum decides
        resp.EnsureSuccessStatusCode();
        if (resp.StatusCode != HttpStatusCode.PartialContent) have = 0;               // the server starts over, so we do too
        long total = have + (resp.Content.Headers.ContentLength ?? 0);

        await using var target = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read);
        await using var source = await resp.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[128 * 1024];
        int last = -1;
        while (true)
        {
            using var stalled = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stalled.CancelAfter(TimeSpan.FromSeconds(45));
            int n = await source.ReadAsync(buffer, stalled.Token);
            if (n == 0) break;
            await target.WriteAsync(buffer.AsMemory(0, n), ct);
            have += n;
            int now = total > 0 ? (int)Math.Min(99, have * 100 / total) : -1;
            if (now > last) percent?.Invoke(last = now);
        }
        if (resp.Content.Headers.ContentLength is not null && have < total) throw new IOException("The connection was lost. The download will go on from here.");
    }

    /// <summary>Removes our older downloads.</summary>
    private static void CleanUp(string keep = "")
    {
        if (!Directory.Exists(Paths.UpdatesDir)) return;
        foreach (var f in Directory.EnumerateFiles(Paths.UpdatesDir, Prefix + "*"))
            if (keep.Length == 0 || !f.StartsWith(keep, StringComparison.OrdinalIgnoreCase))
                try { File.Delete(f); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string AttemptFile => Path.Combine(Paths.UpdatesDir, "attempt.txt");

    internal static Func<ProcessStartInfo, Process?> Start = Process.Start;

    /// <summary>
    /// Checks the file once more and runs it silently. It closes this app, replaces the files and, unless the user is quitting,
    /// starts the new version. Until the installer replaces the files, the installed version is untouched.
    /// </summary>
    /// <param name="then">"show" opens the window again, "tray" starts hidden, "none" stays closed.</param>
    public static async Task<string> Install(UpdateInfo info, string then)
    {
        if (await Staged(info) is not { } setup) return "The downloaded update is no longer there or was changed. Download it again.";
        try
        {
            // Running out of space halfway is the one thing that could leave a mix of two versions.
            var need = new FileInfo(setup).Length * 5;
            if (Path.GetPathRoot(AppContext.BaseDirectory) is { Length: > 0 } root && new DriveInfo(root).AvailableFreeSpace < need)
                return "There is not enough free space to install the update.";
            // Nobody can swap the file between the check and the start while it is held open.
            using var hold = new FileStream(setup, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!Convert.ToHexString(await SHA256.HashDataAsync(hold)).Equals(info.Sha256.Trim(), StringComparison.OrdinalIgnoreCase)) return "The downloaded update was changed. Download it again.";
            File.WriteAllText(AttemptFile, info.Version);
            var psi = new ProcessStartInfo(setup) { UseShellExecute = false };
            foreach (var a in new[] { "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CLOSEAPPLICATIONS", "/FORCECLOSEAPPLICATIONS", "/ELAUNCHER=" + then }) psi.ArgumentList.Add(a);
            Start(psi)?.Dispose();
            return "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return ex.Message; }
    }

    /// <summary>At start: did the last installation work? Returns the version that was not installed, or "".</summary>
    public static string FailedAttempt()
    {
        try
        {
            if (!File.Exists(AttemptFile)) return "";
            var wanted = File.ReadAllText(AttemptFile).Trim();
            File.Delete(AttemptFile);
            if (TryParseVersion(wanted, out var v) && v > Current) return wanted;
            CleanUp();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("update attempt", ex); }
        return "";
    }
}
