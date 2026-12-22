using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Updater.Sources;

internal sealed partial class CargoSource : IUpdateSource
{
    public string Id => "cargo";
    public string DisplayName => "Cargo (cargo-update)";
    public bool DefaultEnabled => true;

    public bool Detected => Catalog.OnPath("cargo") is not null && ResolveCargoUpdate() is not null;

    [GeneratedRegex(@"^(?<pkg>[A-Za-z0-9._\-]+)\s+(?<cur>\S+)\s+(?<avail>\S+)\s+Yes\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TableRowRegex();

    private static string? ResolveCargoUpdate()
    {
        var onPath = Catalog.OnPath("cargo-install-update");
        if (onPath is not null) return onPath;
        var homeCargo = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".cargo",
            "bin",
            "cargo-install-update.exe");
        return File.Exists(homeCargo) ? homeCargo : null;
    }

    public async Task<IReadOnlyList<UpdateItem>> ListAsync(CancellationToken ct)
    {
        var exe = ResolveCargoUpdate();
        if (string.IsNullOrWhiteSpace(exe)) return Array.Empty<UpdateItem>();

        try
        {
            var (_, stdout, _) = await UpdaterExec.RunCaptureAsync(
                exe,
                new[] { "install-update", "-l" },
                ct).ConfigureAwait(false);
            return ParseListOutput(stdout);
        }
        catch
        {
            return Array.Empty<UpdateItem>();
        }
    }

    internal static IReadOnlyList<UpdateItem> ParseListOutput(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<UpdateItem>();
        var list = new List<UpdateItem>();

        foreach (var rawLine in raw.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line)) continue;
            var m = TableRowRegex().Match(line);
            if (!m.Success) continue;

            var pkg = m.Groups["pkg"].Value.Trim();
            var cur = m.Groups["cur"].Value.Trim();
            var avail = m.Groups["avail"].Value.Trim();

            list.Add(new UpdateItem(
                Source: "cargo",
                Id: pkg,
                Name: pkg,
                Current: cur,
                Available: avail,
                Scope: "user",
                NeedsAdmin: false,
                Flags: UpdaterExec.IsMajorJump(cur, avail) ? new[] { "major" } : Array.Empty<string>(),
                NotesUrl: $"https://crates.io/crates/{Uri.EscapeDataString(pkg)}"));
        }

        return list;
    }

    public async IAsyncEnumerable<UpdateEvent> ApplyAsync(
        IReadOnlyList<UpdateItem> items,
        bool runElevated,
        ElevationBroker? broker,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var exe = ResolveCargoUpdate();
        if (string.IsNullOrWhiteSpace(exe))
        {
            yield return new UpdateEvent("error", Id, "", "cargo-install-update is not installed.");
            yield break;
        }

        foreach (var it in items)
        {
            ct.ThrowIfCancellationRequested();
            if (!Elevated.IsValidId(it.Id))
            {
                yield return new UpdateEvent("itemDone", Id, it.Id, $"Skipped invalid crate ID '{it.Id}'.", Ok: false);
                continue;
            }

            yield return new UpdateEvent("log", Id, it.Id, $"cargo install-update {it.Id}");
            await foreach (var ev in UpdaterExec.RunStreamingAsync(
                Id,
                it.Id,
                exe,
                new[] { "install-update", it.Id },
                ct).ConfigureAwait(false))
            {
                yield return ev;
            }
        }
    }
}
