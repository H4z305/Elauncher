using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace EmilyLauncher.Modules.Scanner.Sources;

internal sealed class StartMenuSource : IProgramSource
{
    public string Id => "startmenu";

    public Task<IReadOnlyList<ProgramRecord>> ScanAsync(CancellationToken ct)
    {
        return Task.Run<IReadOnlyList<ProgramRecord>>(() =>
        {
            var index = Catalog.IndexStartMenu();
            var cutoffUtc = DateTime.UtcNow.AddDays(-30);
            var list = new List<ProgramRecord>(index.Count);

            foreach (var item in index)
            {
                ct.ThrowIfCancellationRequested();
                bool recent = false;
                try
                {
                    if (!string.IsNullOrEmpty(item.Lnk) && File.Exists(item.Lnk))
                    {
                        var fi = new FileInfo(item.Lnk);
                        if (fi.LastAccessTimeUtc >= cutoffUtc && fi.LastAccessTimeUtc > fi.CreationTimeUtc.AddMinutes(5))
                            recent = true;
                    }
                }
                catch { }

                var aumid = ProgramScanner.ExtractAumid(item.Target, item.Args);
                var kind = !string.IsNullOrEmpty(aumid) ? "store" : "app";
                list.Add(new ProgramRecord(
                    Key: "",
                    Name: item.Name,
                    Publisher: "",
                    Exe: item.Target,
                    Args: item.Args,
                    Kind: kind,
                    Sources: [Id],
                    WingetId: null,
                    Aumid: aumid,
                    SuggestedCat: "Apps",
                    Tags: [],
                    InCatalog: false,
                    RecentStartMenu: recent));
            }

            return list;
        }, ct);
    }
}
