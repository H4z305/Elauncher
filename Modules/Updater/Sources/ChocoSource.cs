using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Updater.Sources;

internal sealed class ChocoSource : IUpdateSource
{
    public string Id => "choco";
    public string DisplayName => "Chocolatey";
    public bool DefaultEnabled => true;
    public bool Detected => Catalog.OnPath("choco") is not null;

    public async Task<IReadOnlyList<UpdateItem>> ListAsync(CancellationToken ct)
    {
        var choco = Catalog.OnPath("choco");
        if (string.IsNullOrWhiteSpace(choco)) return Array.Empty<UpdateItem>();

        try
        {
            var (_, stdout, _) = await UpdaterExec.RunCaptureAsync(
                choco,
                new[] { "outdated", "-r" },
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
            if (string.IsNullOrWhiteSpace(line) || !line.Contains('|')) continue;
            var parts = line.Split('|');
            if (parts.Length < 4) continue;

            var id = parts[0].Trim();
            var current = parts[1].Trim();
            var available = parts[2].Trim();
            var pinned = parts[3].Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(id) || pinned) continue;

            var flags = new List<string>();
            if (UpdaterExec.IsMajorJump(current, available)) flags.Add("major");
            if (UpdaterExec.IsLikelyReboot(id, id)) flags.Add("reboot-likely");

            list.Add(new UpdateItem(
                Source: "choco",
                Id: id,
                Name: id,
                Current: current,
                Available: available,
                Scope: "machine",
                NeedsAdmin: true,
                Flags: flags.ToArray(),
                NotesUrl: $"https://community.chocolatey.org/packages/{Uri.EscapeDataString(id)}"));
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
        if (broker is null)
        {
            yield return new UpdateEvent("error", Id, "", "Chocolatey upgrades require the elevation broker.");
            yield break;
        }

        var validIds = items.Select(i => i.Id).Where(Elevated.IsValidId).ToList();
        if (validIds.Count == 0)
        {
            yield return new UpdateEvent("error", Id, "", "No valid Chocolatey package IDs.");
            yield break;
        }

        var lines = new List<string>();
        var res = await broker.RunAsync(
            new[] { "pkg-update", "--source", "choco", "--ids", string.Join(",", validIds) },
            line => lines.Add(line),
            ct).ConfigureAwait(false);

        foreach (var l in lines)
            yield return new UpdateEvent("log", Id, "", l);

        foreach (var it in items)
            yield return new UpdateEvent("itemDone", Id, it.Id, res.Message, Ok: res.Ok);
    }
}
