using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Updater.Sources;

internal sealed partial class UvSource : IUpdateSource
{
    public string Id => "uv";
    public string DisplayName => "uv tools";
    public bool DefaultEnabled => true;
    public bool Detected => Catalog.OnPath("uv") is not null;

    // Verified on host via `uv tool list --help` & `uv tool list --outdated`:
    //   aliens-eye v2.7.0 [latest: 2.13.1]
    //   - aliens_eye
    [GeneratedRegex(@"^(?<name>[A-Za-z0-9._\-]+)\s+v?(?<cur>\S+)\s+\[latest:\s*v?(?<avail>[^\]]+)\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OutdatedLineRegex();

    public async Task<IReadOnlyList<UpdateItem>> ListAsync(CancellationToken ct)
    {
        var uv = Catalog.OnPath("uv");
        if (string.IsNullOrWhiteSpace(uv)) return Array.Empty<UpdateItem>();

        try
        {
            var (_, stdout, _) = await UpdaterExec.RunCaptureAsync(
                uv,
                new[] { "tool", "list", "--outdated" },
                ct).ConfigureAwait(false);
            return ParseOutdated(stdout);
        }
        catch
        {
            return Array.Empty<UpdateItem>();
        }
    }

    internal static IReadOnlyList<UpdateItem> ParseOutdated(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<UpdateItem>();
        var list = new List<UpdateItem>();

        foreach (var rawLine in raw.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('-')) continue;

            var m = OutdatedLineRegex().Match(line);
            if (!m.Success) continue;

            var name = m.Groups["name"].Value.Trim();
            var cur = m.Groups["cur"].Value.Trim();
            var avail = m.Groups["avail"].Value.Trim();

            list.Add(new UpdateItem(
                Source: "uv",
                Id: name,
                Name: name,
                Current: cur,
                Available: avail,
                Scope: "user",
                NeedsAdmin: false,
                Flags: UpdaterExec.IsMajorJump(cur, avail) ? new[] { "major" } : Array.Empty<string>(),
                NotesUrl: $"https://pypi.org/project/{Uri.EscapeDataString(name)}/"));
        }

        return list;
    }

    public async IAsyncEnumerable<UpdateEvent> ApplyAsync(
        IReadOnlyList<UpdateItem> items,
        bool runElevated,
        ElevationBroker? broker,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var uv = Catalog.OnPath("uv");
        if (string.IsNullOrWhiteSpace(uv))
        {
            yield return new UpdateEvent("error", Id, "", "uv not found on PATH.");
            yield break;
        }

        foreach (var it in items)
        {
            ct.ThrowIfCancellationRequested();
            if (!Elevated.IsValidId(it.Id))
            {
                yield return new UpdateEvent("itemDone", Id, it.Id, $"Skipped invalid uv tool ID '{it.Id}'.", Ok: false);
                continue;
            }

            yield return new UpdateEvent("log", Id, it.Id, $"uv tool upgrade {it.Id}");
            await foreach (var ev in UpdaterExec.RunStreamingAsync(
                Id,
                it.Id,
                uv,
                new[] { "tool", "upgrade", it.Id },
                ct).ConfigureAwait(false))
            {
                yield return ev;
            }
        }
    }
}
