using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Updater.Sources;

internal sealed partial class ScoopSource : IUpdateSource
{
    public string Id => "scoop";
    public string DisplayName => "Scoop";
    public bool DefaultEnabled => true;
    public bool Detected => Catalog.OnPath("scoop") is not null;

    [GeneratedRegex(@"^-{3,}")]
    private static partial Regex SeparatorRegex();

    [GeneratedRegex(@"^(?<name>\S+)\s+(?<cur>\S+)\s+(?<avail>\S+)")]
    private static partial Regex RowRegex();

    public async Task<IReadOnlyList<UpdateItem>> ListAsync(CancellationToken ct)
    {
        var scoop = Catalog.OnPath("scoop");
        if (string.IsNullOrWhiteSpace(scoop)) return Array.Empty<UpdateItem>();

        try
        {
            var (_, stdout, _) = await UpdaterExec.RunCaptureAsync(
                scoop,
                new[] { "status" },
                ct).ConfigureAwait(false);
            return ParseStatus(stdout);
        }
        catch
        {
            return Array.Empty<UpdateItem>();
        }
    }

    internal static IReadOnlyList<UpdateItem> ParseStatus(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<UpdateItem>();
        var list = new List<UpdateItem>();
        bool pastSep = false;

        foreach (var rawLine in raw.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (SeparatorRegex().IsMatch(line))
            {
                pastSep = true;
                continue;
            }
            if (!pastSep) continue;

            var m = RowRegex().Match(line);
            if (!m.Success) continue;

            var name = m.Groups["name"].Value.Trim();
            var cur = m.Groups["cur"].Value.Trim();
            var avail = m.Groups["avail"].Value.Trim();
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(avail) || cur == avail) continue;

            list.Add(new UpdateItem(
                Source: "scoop",
                Id: name,
                Name: name,
                Current: cur,
                Available: avail,
                Scope: "user",
                NeedsAdmin: false,
                Flags: UpdaterExec.IsMajorJump(cur, avail) ? new[] { "major" } : Array.Empty<string>(),
                NotesUrl: ""));
        }

        return list;
    }

    public async IAsyncEnumerable<UpdateEvent> ApplyAsync(
        IReadOnlyList<UpdateItem> items,
        bool runElevated,
        ElevationBroker? broker,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var scoop = Catalog.OnPath("scoop");
        if (string.IsNullOrWhiteSpace(scoop))
        {
            yield return new UpdateEvent("error", Id, "", "scoop is not installed on this PC.");
            yield break;
        }

        foreach (var it in items)
        {
            ct.ThrowIfCancellationRequested();
            if (!Elevated.IsValidId(it.Id))
            {
                yield return new UpdateEvent("itemDone", Id, it.Id, $"Skipped invalid scoop app '{it.Id}'.", Ok: false);
                continue;
            }

            yield return new UpdateEvent("log", Id, it.Id, $"scoop update {it.Id}");
            await foreach (var ev in UpdaterExec.RunStreamingAsync(
                Id,
                it.Id,
                scoop,
                new[] { "update", it.Id },
                ct).ConfigureAwait(false))
            {
                yield return ev;
            }
        }
    }
}
