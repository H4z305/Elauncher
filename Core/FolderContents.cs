using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;

namespace EmilyLauncher.Core;

/// <summary>
/// What is in a folder: hidden files count too, and a link counts as one file and is not followed.
/// <paramref name="Complete"/> is false when something could not be read or the limit was reached.
/// </summary>
internal sealed record FolderContents(long Bytes, int Files, bool Complete, int LongestPath, IReadOnlyList<string> Names)
{
    public bool IsEmpty => Complete && Files == 0;

    public static FolderContents Of(string folder, int limit = int.MaxValue)
    {
        long bytes = 0;
        int files = 0, longest = folder.Length;
        var names = new List<string>();
        try
        {
            var all = new FileSystemEnumerable<(string Path, long Length, bool IsFile)>(folder,
                (ref FileSystemEntry e) => (e.ToFullPath(), e.IsDirectory ? 0 : e.Length, !e.IsDirectory || IsLink(ref e)),
                new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = 0 })
            {
                ShouldRecursePredicate = (ref FileSystemEntry e) => !IsLink(ref e),
            };
            foreach (var (path, length, isFile) in all)
            {
                longest = Math.Max(longest, path.Length);
                if (!isFile) continue;
                if (files == limit) return new(bytes, files, false, longest, names);
                files++;
                bytes += length;
                if (names.Count < 3) names.Add(Path.GetRelativePath(folder, path));
            }
            return new(bytes, files, true, longest, names);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return new(bytes, files, false, longest, names); }
    }

    private static bool IsLink(ref FileSystemEntry e) => (e.Attributes & FileAttributes.ReparsePoint) != 0;
}
