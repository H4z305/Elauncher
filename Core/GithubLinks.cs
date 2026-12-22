using System;
using System.Runtime.InteropServices;

namespace EmilyLauncher.Core;

/// <summary>
/// Strict allowlist and safe environment summary helpers for public GitHub links and feedback.
/// </summary>
internal static class GithubLinks
{
    public const string RepoUrl = "https://github.com/H4z305/Elauncher";
    public const string IssuesUrl = "https://github.com/H4z305/Elauncher/issues";
    public const string NewIssueUrl = "https://github.com/H4z305/Elauncher/issues/new";
    public const string ReleasesUrl = "https://github.com/H4z305/Elauncher/releases";

    public static bool IsAllowedRepoUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return false;
        if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)) return false;
        if (!uri.IsDefaultPort) return false;
        if (!string.IsNullOrEmpty(uri.UserInfo)) return false;

        var path = uri.AbsolutePath.TrimEnd('/');
        return path.Equals("/H4z305/Elauncher", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/H4z305/Elauncher/", StringComparison.OrdinalIgnoreCase);
    }

    public static string SafeOsSummary()
    {
        var ver = Environment.OSVersion.Version;
        var winName = ver.Major >= 10 && ver.Build >= 22000 ? "Windows 11" : "Windows";
        var arch = RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
        return $"{winName} (Build {ver.Build}) · {arch} · .NET {Environment.Version.Major}.{Environment.Version.Minor}";
    }
}
