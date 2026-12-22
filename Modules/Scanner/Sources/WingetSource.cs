using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace EmilyLauncher.Modules.Scanner.Sources;

internal sealed partial class WingetSource : IProgramSource
{
    public string Id => "winget";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(18);

    [GeneratedRegex(@"^-{10,}\s*$")]
    private static partial Regex SeparatorRegex();

    [GeneratedRegex(@"\S+")]
    private static partial Regex TokenRegex();

    public async Task<IReadOnlyList<ProgramRecord>> ScanAsync(CancellationToken ct)
    {
        var wingetExe = Catalog.OnPath("winget");
        if (string.IsNullOrWhiteSpace(wingetExe)) return Array.Empty<ProgramRecord>();

        var psi = new ProcessStartInfo(wingetExe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add("list");
        psi.ArgumentList.Add("--accept-source-agreements");
        psi.ArgumentList.Add("--disable-interactivity");

        using var process = Process.Start(psi);
        if (process is null) return Array.Empty<ProgramRecord>();

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(Timeout);

        try
        {
            var outTask = process.StandardOutput.ReadToEndAsync(linked.Token);
            var errTask = process.StandardError.ReadToEndAsync(linked.Token);
            await Task.WhenAll(outTask, errTask, process.WaitForExitAsync(linked.Token)).ConfigureAwait(false);
            var raw = await outTask.ConfigureAwait(false);
            return ParseOutput(raw);
        }
        catch
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            return Array.Empty<ProgramRecord>();
        }
    }

    internal static IReadOnlyList<ProgramRecord> ParseOutput(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<ProgramRecord>();

        var lines = raw.Replace("\r\n", "\n").Split('\n')
            .Select(l =>
            {
                int cr = l.LastIndexOf('\r');
                return cr >= 0 ? l[(cr + 1)..] : l;
            })
            .ToList();

        int sepIdx = -1;
        for (int i = 1; i < lines.Count; i++)
        {
            if (SeparatorRegex().IsMatch(lines[i].TrimEnd()))
            {
                sepIdx = i;
                break;
            }
        }
        if (sepIdx <= 0) return Array.Empty<ProgramRecord>();

        var header = lines[sepIdx - 1];
        var cols = DetectColumns(header);
        if (cols.Count < 2) return Array.Empty<ProgramRecord>();

        int nameStart = cols[0].Start;
        int idStart = cols[1].Start;

        var results = new List<ProgramRecord>();
        for (int i = sepIdx + 1; i < lines.Count; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (line.Length <= idStart) continue;
            if (SeparatorRegex().IsMatch(line.TrimEnd())) continue;

            // If wide/combining characters shifted the column boundary slightly, snap to whitespace boundary.
            int effectiveIdStart = idStart;
            if (idStart > 0 && idStart < line.Length && line[idStart - 1] != ' ' && line[idStart] != ' ')
            {
                int spaceAfter = line.IndexOf(' ', idStart);
                int spaceBefore = line.LastIndexOf(' ', idStart);
                int adjusted = spaceAfter > idStart && spaceAfter - idStart <= 6
                    ? SkipSpaces(line, spaceAfter)
                    : (spaceBefore >= 0 && idStart - spaceBefore <= 6 ? SkipSpaces(line, spaceBefore) : idStart);
                if (adjusted != idStart && adjusted < line.Length)
                    effectiveIdStart = adjusted;
            }
            else
            {
                effectiveIdStart = SkipSpaces(line, idStart);
            }

            var name = SliceColumn(line, nameStart, effectiveIdStart);
            var id = ReadToken(line, effectiveIdStart);

            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id)) continue;

            var aumid = ExtractMsixAumid(id);
            results.Add(new ProgramRecord(
                Key: "",
                Name: name,
                Publisher: "",
                Exe: "",
                Args: "",
                Kind: aumid is not null ? "store" : "app",
                Sources: ["winget"],
                WingetId: id,
                Aumid: aumid,
                SuggestedCat: "Apps",
                Tags: []));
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

    private static string SliceColumn(string line, int start, int nextStart)
    {
        if (start >= line.Length) return "";
        int end = nextStart == int.MaxValue ? line.Length : Math.Min(line.Length, nextStart);
        if (end <= start) return "";
        return line[start..end].Trim();
    }

    private static int SkipSpaces(string s, int idx)
    {
        while (idx < s.Length && s[idx] == ' ') idx++;
        return idx;
    }

    private static string ReadToken(string s, int start)
    {
        int i = SkipSpaces(s, start);
        if (i >= s.Length) return "";
        int end = i;
        while (end < s.Length && !char.IsWhiteSpace(s[end])) end++;
        return s[i..end];
    }

    private static string? ExtractMsixAumid(string wingetId)
    {
        // Winget represents Store/MSIX entries as MSIX\<PackageFullName>
        if (!wingetId.StartsWith("MSIX\\", StringComparison.OrdinalIgnoreCase)) return null;
        var rest = wingetId[5..];
        int firstUnderscore = rest.IndexOf('_');
        int lastUnderscore = rest.LastIndexOf('_');
        if (firstUnderscore > 0 && lastUnderscore > firstUnderscore)
        {
            var name = rest[..firstUnderscore];
            var publisherId = rest[(lastUnderscore + 1)..];
            if (publisherId.Length >= 8) return $"{name}_{publisherId}";
        }
        return null;
    }
}
