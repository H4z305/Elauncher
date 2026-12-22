using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Updater.Sources;

internal sealed partial class WingetSource : IUpdateSource
{
    public string Id => "winget";
    public string DisplayName => "WinGet";
    public bool DefaultEnabled => true;
    public bool Detected => Catalog.OnPath("winget") is not null;

    [GeneratedRegex(@"^-{10,}\s*$")]
    private static partial Regex SeparatorRegex();

    [GeneratedRegex(@"\S+")]
    private static partial Regex TokenRegex();

    [GeneratedRegex(@"^\d+\s+upgrades?\s+available\.?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SummaryLineRegex();

    public async Task<IReadOnlyList<UpdateItem>> ListAsync(CancellationToken ct)
    {
        var winget = Catalog.OnPath("winget");
        if (string.IsNullOrWhiteSpace(winget)) return Array.Empty<UpdateItem>();

        try
        {
            var (_, stdout, _) = await UpdaterExec.RunCaptureAsync(
                winget,
                new[] { "upgrade", "--include-unknown", "--accept-source-agreements", "--disable-interactivity" },
                ct).ConfigureAwait(false);
            return ParseUpgradeOutput(stdout);
        }
        catch
        {
            return Array.Empty<UpdateItem>();
        }
    }

    internal static IReadOnlyList<UpdateItem> ParseUpgradeOutput(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<UpdateItem>();

        var lines = raw.Replace("\r\n", "\n").Split('\n')
            .Select(l =>
            {
                int cr = l.LastIndexOf('\r');
                return cr >= 0 ? l[(cr + 1)..] : l;
            })
            .ToList();

        var results = new List<UpdateItem>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int i = 0;
        while (i < lines.Count)
        {
            if (i == 0 || !SeparatorRegex().IsMatch(lines[i].TrimEnd()))
            {
                i++;
                continue;
            }

            var header = lines[i - 1];
            var cols = DetectColumns(header);
            if (cols.Count < 4)
            {
                i++;
                continue;
            }

            int nameStart = cols[0].Start;
            int idStart = cols[1].Start;
            int verStart = cols[2].Start;
            int availStart = cols[3].Start;
            int srcStart = cols.Count >= 5 ? cols[4].Start : int.MaxValue;

            i++;
            for (; i < lines.Count; i++)
            {
                var line = lines[i];
                var trimmed = line.Trim();
                if (string.IsNullOrWhiteSpace(trimmed)) continue;
                if (SeparatorRegex().IsMatch(line.TrimEnd()))
                {
                    // Rewind by 1 so outer loop handles the next header+separator block.
                    i--;
                    break;
                }
                if (SummaryLineRegex().IsMatch(trimmed)) continue;
                if (line.Length <= idStart) continue;
                if (i + 1 < lines.Count && SeparatorRegex().IsMatch(lines[i + 1].TrimEnd()))
                {
                    // This line is the header for the next table section.
                    break;
                }

                int effId = SnapColumnStart(line, idStart);
                int effVer = SnapColumnStart(line, verStart);
                int effAvail = SnapColumnStart(line, availStart);
                int effSrc = srcStart == int.MaxValue ? int.MaxValue : SnapColumnStart(line, srcStart);

                var name = SliceColumn(line, nameStart, effId);
                var id = SliceColumn(line, effId, effVer);
                var current = SliceColumn(line, effVer, effAvail);
                var available = SliceColumn(line, effAvail, effSrc);

                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(available))
                    continue;
                if (id.Contains(' ') || !seenIds.Add(id))
                    continue;

                var flags = new List<string>();
                if (UpdaterExec.IsMajorJump(current, available)) flags.Add("major");
                if (UpdaterExec.IsLikelyReboot(id, name)) flags.Add("reboot-likely");

                results.Add(new UpdateItem(
                    Source: "winget",
                    Id: id,
                    Name: name,
                    Current: string.IsNullOrWhiteSpace(current) ? "unknown" : current,
                    Available: available,
                    Scope: "unknown",
                    NeedsAdmin: false,
                    Flags: flags.ToArray(),
                    NotesUrl: ""));
            }
        }

        return results;
    }

    internal static List<(string Header, int Start)> DetectColumns(string headerLine)
    {
        var cols = new List<(string Header, int Start)>();
        foreach (Match m in TokenRegex().Matches(headerLine))
        {
            if (cols.Count == 0 || m.Index - (cols[^1].Start + cols[^1].Header.Length) >= 2)
                cols.Add((m.Value, m.Index));
            else
                cols[^1] = (cols[^1].Header + " " + m.Value, cols[^1].Start);
        }
        return cols;
    }

    private static int SnapColumnStart(string line, int colStart)
    {
        if (colStart >= line.Length) return line.Length;
        if (colStart > 0 && line[colStart - 1] != ' ' && line[colStart] != ' ')
        {
            int spaceAfter = line.IndexOf(' ', colStart);
            int spaceBefore = line.LastIndexOf(' ', colStart);
            int adjusted = spaceAfter > colStart && spaceAfter - colStart <= 6
                ? SkipSpaces(line, spaceAfter)
                : (spaceBefore >= 0 && colStart - spaceBefore <= 6 ? SkipSpaces(line, spaceBefore) : colStart);
            if (adjusted < line.Length) return adjusted;
        }
        return SkipSpaces(line, colStart);
    }

    private static int SkipSpaces(string s, int idx)
    {
        while (idx < s.Length && s[idx] == ' ') idx++;
        return idx;
    }

    private static string SliceColumn(string line, int start, int nextStart)
    {
        if (start >= line.Length) return "";
        int end = nextStart == int.MaxValue ? line.Length : Math.Min(line.Length, nextStart);
        if (end <= start) return "";
        return line[start..end].Trim();
    }

    public async IAsyncEnumerable<UpdateEvent> ApplyAsync(
        IReadOnlyList<UpdateItem> items,
        bool runElevated,
        ElevationBroker? broker,
        [EnumeratorCancellation] CancellationToken ct)
    {
        if (items.Count == 0) yield break;

        if (runElevated && broker is not null)
        {
            var validIds = items.Select(i => i.Id).Where(Elevated.IsValidId).ToList();
            if (validIds.Count == 0)
            {
                yield return new UpdateEvent("error", Id, "", "No valid winget package IDs to elevate.");
                yield break;
            }

            var lines = new List<string>();
            var res = await broker.RunAsync(
                new[] { "pkg-update", "--source", "winget", "--ids", string.Join(",", validIds) },
                line => lines.Add(line),
                ct).ConfigureAwait(false);

            foreach (var l in lines)
                yield return new UpdateEvent("log", Id, "", l);

            foreach (var it in items)
                yield return new UpdateEvent("itemDone", Id, it.Id, res.Message, Ok: res.Ok);
            yield break;
        }

        var winget = Catalog.OnPath("winget");
        if (string.IsNullOrWhiteSpace(winget))
        {
            yield return new UpdateEvent("error", Id, "", "winget not found on PATH.");
            yield break;
        }

        foreach (var it in items)
        {
            ct.ThrowIfCancellationRequested();
            if (!Elevated.IsValidId(it.Id))
            {
                yield return new UpdateEvent("itemDone", Id, it.Id, $"Skipped invalid ID '{it.Id}'.", Ok: false);
                continue;
            }

            yield return new UpdateEvent("log", Id, it.Id, $"Upgrading {it.Name} ({it.Id})...");
            await foreach (var ev in UpdaterExec.RunStreamingAsync(
                Id,
                it.Id,
                winget,
                new[] { "upgrade", "--id", it.Id, "-e", "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity" },
                ct).ConfigureAwait(false))
            {
                yield return ev;
            }
        }
    }

    public static async Task<string> LookupReleaseNotesAsync(string id, CancellationToken ct)
    {
        if (!Elevated.IsValidId(id)) return "";
        var winget = Catalog.OnPath("winget");
        if (string.IsNullOrWhiteSpace(winget)) return "";

        try
        {
            var (_, stdout, _) = await UpdaterExec.RunCaptureAsync(
                winget,
                new[] { "show", "--id", id, "-e", "--accept-source-agreements", "--disable-interactivity" },
                ct,
                TimeSpan.FromSeconds(25)).ConfigureAwait(false);

            string? fallback = null;
            foreach (var raw in stdout.Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("Release Notes Url:", StringComparison.OrdinalIgnoreCase))
                    return line["Release Notes Url:".Length..].Trim();
                if (fallback is null && line.StartsWith("Homepage:", StringComparison.OrdinalIgnoreCase))
                    fallback = line["Homepage:".Length..].Trim();
                if (fallback is null && line.StartsWith("Publisher Url:", StringComparison.OrdinalIgnoreCase))
                    fallback = line["Publisher Url:".Length..].Trim();
            }
            return fallback ?? "";
        }
        catch
        {
            return "";
        }
    }
}
