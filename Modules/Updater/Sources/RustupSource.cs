using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Updater.Sources;

internal sealed partial class RustupSource : IUpdateSource
{
    public string Id => "rustup";
    public string DisplayName => "rustup";
    public bool DefaultEnabled => true;
    public bool Detected => Catalog.OnPath("rustup") is not null;

    [GeneratedRegex(@"^(?<name>\S+)\s+-\s+Update available\s*:\s*(?<cur>\S+)(?:\s+\([^)]+\))?\s*->\s*(?<avail>\S+)(?:\s+\([^)]+\))?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UpdateLineRegex();

    public async Task<IReadOnlyList<UpdateItem>> ListAsync(CancellationToken ct)
    {
        var rustup = Catalog.OnPath("rustup");
        if (string.IsNullOrWhiteSpace(rustup)) return Array.Empty<UpdateItem>();

        try
        {
            var (_, stdout, _) = await UpdaterExec.RunCaptureAsync(
                rustup,
                new[] { "check" },
                ct).ConfigureAwait(false);
            return ParseCheckOutput(stdout);
        }
        catch
        {
            return Array.Empty<UpdateItem>();
        }
    }

    internal static IReadOnlyList<UpdateItem> ParseCheckOutput(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<UpdateItem>();
        var list = new List<UpdateItem>();

        foreach (var rawLine in raw.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line)) continue;
            var m = UpdateLineRegex().Match(line);
            if (!m.Success) continue;

            var name = m.Groups["name"].Value.Trim();
            var cur = m.Groups["cur"].Value.Trim();
            var avail = m.Groups["avail"].Value.Trim();

            list.Add(new UpdateItem(
                Source: "rustup",
                Id: name,
                Name: name,
                Current: cur,
                Available: avail,
                Scope: "user",
                NeedsAdmin: false,
                Flags: UpdaterExec.IsMajorJump(cur, avail) ? new[] { "major" } : Array.Empty<string>(),
                NotesUrl: "https://releases.rs/"));
        }

        return list;
    }

    public async IAsyncEnumerable<UpdateEvent> ApplyAsync(
        IReadOnlyList<UpdateItem> items,
        bool runElevated,
        ElevationBroker? broker,
        [EnumeratorCancellation] CancellationToken ct)
    {
        if (items.Count == 0) yield break;
        var rustup = Catalog.OnPath("rustup");
        if (string.IsNullOrWhiteSpace(rustup))
        {
            yield return new UpdateEvent("error", Id, "", "rustup not found on PATH.");
            yield break;
        }

        foreach (var it in items)
            yield return new UpdateEvent("itemStart", Id, it.Id, $"Updating toolchain {it.Id}...", Percent: 10, Stage: "downloading");

        bool ok = false;
        string summary = "rustup update finished.";
        yield return new UpdateEvent("log", Id, "", "rustup update");
        await foreach (var ev in UpdaterExec.RunStreamingAsync(Id, "rustup", rustup, new[] { "update" }, ct).ConfigureAwait(false))
        {
            if (ev.Type == "itemDone")
            {
                ok = ev.Ok == true;
                summary = ev.Line;
            }
            else if (ev.Type == "itemProgress")
            {
                foreach (var it in items)
                    yield return ev with { Id = it.Id };
            }
            else if (ev.Type != "itemStart")
            {
                yield return ev;
            }
        }

        foreach (var it in items)
            yield return new UpdateEvent("itemDone", Id, it.Id, summary, Ok: ok, Percent: ok ? 100 : null, Stage: ok ? "done" : "failed");
    }
}
