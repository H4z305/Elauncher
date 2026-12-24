using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EmilyLauncher.Modules.Scanner.Sources;

/// <summary>
/// Scans user-specified development roots only (depth <= 2, <= 500 entries, project markers only).
/// Never scans home root, Documents, Desktop, Downloads, hidden directories, or git internals.
/// </summary>
internal sealed class ReposSource : IProgramSource
{
    public string Id => "repos";

    public const int MaxDepth = 2;
    public const int MaxEntries = 500;

    private static readonly string[] ProjectMarkers =
    {
        "Cargo.toml", "package.json", "pyproject.toml", "go.mod", "AGENTS.md", "CLAUDE.md",
    };

    private static readonly HashSet<string> ExcludedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "documents", "my documents", "pictures", "desktop", "downloads", "videos", "music", "photos",
        "appdata", "library", "mail", "history", "cache", "node_modules", "target", "vendor",
        "credentials", "keys", "private", "notes", "secrets", "user data", "profiles",
        "onedrive", "icloud drive", "google drive", "dropbox", ".git", "bin", "obj",
    };

    private readonly Func<IReadOnlyList<string>> _getRoots;

    public ReposSource(Func<IReadOnlyList<string>> getRoots)
    {
        _getRoots = getRoots;
    }

    public Task<IReadOnlyList<ProgramRecord>> ScanAsync(CancellationToken ct)
    {
        return Task.Run<IReadOnlyList<ProgramRecord>>(() =>
        {
            var roots = _getRoots();
            if (roots.Count == 0) return Array.Empty<ProgramRecord>();

            var list = new List<ProgramRecord>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var rawRoot in roots)
            {
                ct.ThrowIfCancellationRequested();
                if (!IsAllowedRoot(rawRoot, out var fullRoot)) continue;
                ScanRoot(fullRoot, list, seen, ct);
            }

            return list;
        }, ct);
    }

    internal static bool IsAllowedRoot(string rawPath, out string fullPath)
    {
        fullPath = "";
        if (string.IsNullOrWhiteSpace(rawPath)) return false;

        try
        {
            var expanded = Catalog.Expand(rawPath).Trim().Trim('"');
            if (!Path.IsPathRooted(expanded)) return false;
            fullPath = Path.GetFullPath(expanded).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.IsNullOrEmpty(fullPath) || !Directory.Exists(fullPath)) return false;

            var di = new DirectoryInfo(fullPath);
            if ((di.Attributes & (FileAttributes.Hidden | FileAttributes.ReparsePoint)) != 0)
                return false;

            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(fullPath, userProfile, StringComparison.OrdinalIgnoreCase))
                return false;

            var rootDrive = Path.GetPathRoot(fullPath)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(fullPath, rootDrive, StringComparison.OrdinalIgnoreCase))
                return false;

            var tempRoot = Path.GetFullPath(Path.GetTempPath())
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var checkRel = fullPath.StartsWith(tempRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                ? fullPath[(tempRoot.Length + 1)..]
                : fullPath;

            foreach (var part in checkRel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            {
                if (string.IsNullOrEmpty(part)) continue;
                if (part.StartsWith('.') || ExcludedNames.Contains(part))
                    return false;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void ScanRoot(string root, List<ProgramRecord> list, HashSet<string> seen, CancellationToken ct)
    {
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((root, 0));
        int visited = 0;

        while (queue.Count > 0 && visited < MaxEntries)
        {
            ct.ThrowIfCancellationRequested();
            var (dir, depth) = queue.Dequeue();
            visited++;

            var marker = FindProjectMarker(dir);
            if (marker is not null && seen.Add(dir))
            {
                var name = Path.GetFileName(dir);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    list.Add(new ProgramRecord(
                        Key: $"repo:{dir.ToLowerInvariant()}",
                        Name: name,
                        Publisher: "",
                        Exe: dir,
                        Args: "",
                        Kind: "repo",
                        Sources: ["repos"],
                        WingetId: null,
                        Aumid: null,
                        SuggestedCat: "",
                        Tags: ["repo", marker],
                        File: dir));
                }
            }

            if (depth >= MaxDepth) continue;

            IEnumerable<string> subdirs;
            try { subdirs = Directory.EnumerateDirectories(dir); }
            catch { continue; }

            foreach (var sub in subdirs)
            {
                if (visited >= MaxEntries) break;
                var name = Path.GetFileName(sub);
                if (string.IsNullOrEmpty(name) || name.StartsWith('.') || ExcludedNames.Contains(name))
                    continue;

                try
                {
                    var attrs = File.GetAttributes(sub);
                    if ((attrs & (FileAttributes.Hidden | FileAttributes.ReparsePoint)) != 0)
                        continue;
                }
                catch { continue; }

                queue.Enqueue((sub, depth + 1));
            }
        }
    }

    private static string? FindProjectMarker(string dir)
    {
        try
        {
            foreach (var marker in ProjectMarkers)
            {
                if (File.Exists(Path.Combine(dir, marker)))
                    return marker;
            }
            if (Directory.Exists(Path.Combine(dir, ".git")))
                return ".git";
            if (Directory.EnumerateFiles(dir, "*.sln", SearchOption.TopDirectoryOnly).Any() ||
                Directory.EnumerateFiles(dir, "*.csproj", SearchOption.TopDirectoryOnly).Any())
                return "dotnet";
        }
        catch { }
        return null;
    }
}
