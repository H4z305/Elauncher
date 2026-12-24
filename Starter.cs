using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmilyLauncher.Core;

namespace EmilyLauncher;

/// <summary>What a new catalog starts with: only what every PC has. Everything else comes from a scan of this PC.</summary>
internal static class Starter
{
    public static List<AppEntry> Entries()
    {
        var list = new List<AppEntry>();
        foreach (var (name, note, path) in new[]
                 { ("Downloads", "downloads", PcEdge.Downloads()), ("Documents", "documents", PcEdge.Folder(Environment.SpecialFolder.MyDocuments)) })
            if (path.Length > 0 && Directory.Exists(path))
                list.Add(new AppEntry { Id = name.ToLowerInvariant(), Name = name, Cat = "Folders", Kind = "folder", Path = path, Note = note, Pinned = true });
        return list;
    }

    /// <summary>Windows can move these folders to another drive or into OneDrive; the entry follows.</summary>
    public static bool FollowMovedFolders(Config c)
    {
        bool moved = false;
        foreach (var now in Entries())
            foreach (var e in c.Apps.Where(a => a.Kind == "folder" && a.Name == now.Name && a.Note == now.Note && a.Path != now.Path && !Catalog.Exists(a) && !Catalog.IsOffline(a)))
            {
                e.Path = now.Path;
                moved = true;
            }
        return moved;
    }
}
