using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Updater.Sources;

internal sealed partial class PnpmSource : IUpdateSource
{
    public string Id => "pnpm";
    public string DisplayName => "pnpm (global)";
    public bool DefaultEnabled => true;
    public bool Detected => Catalog.OnPath("pnpm") is not null;

    [GeneratedRegex(@"^(?:@[A-Za-z0-9][A-Za-z0-9._\-]*/)?[A-Za-z0-9][A-Za-z0-9._\-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex SafePkgNameRegex();

    internal static bool IsSafePackageName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && SafePkgNameRegex().IsMatch(name);

    public async Task<IReadOnlyList<UpdateItem>> ListAsync(CancellationToken ct)
    {
        var pnpm = Catalog.OnPath("pnpm");
        if (string.IsNullOrWhiteSpace(pnpm)) return Array.Empty<UpdateItem>();

        try
        {
            var (_, stdout, _) = await UpdaterExec.RunCaptureAsync(
                pnpm,
                new[] { "outdated", "-g", "--format", "json" },
                ct).ConfigureAwait(false);
            return ParseOutdatedJson(stdout);
        }
        catch
        {
            return Array.Empty<UpdateItem>();
        }
    }

    internal static IReadOnlyList<UpdateItem> ParseOutdatedJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<UpdateItem>();
        var list = new List<UpdateItem>();
        try
        {
            var trimmed = json.TrimStart();
            if (!trimmed.StartsWith('{') && !trimmed.StartsWith('[')) return list;

            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                    var cur = prop.Value.TryGetProperty("current", out var c) ? c.GetString() ?? "" : "";
                    var latest = prop.Value.TryGetProperty("latest", out var l) ? l.GetString() ?? "" : "";
                    if (string.IsNullOrWhiteSpace(latest) || string.Equals(cur, latest, StringComparison.OrdinalIgnoreCase))
                        continue;

                    list.Add(new UpdateItem(
                        Source: "pnpm",
                        Id: prop.Name,
                        Name: prop.Name,
                        Current: cur,
                        Available: latest,
                        Scope: "user",
                        NeedsAdmin: false,
                        Flags: UpdaterExec.IsMajorJump(cur, latest) ? new[] { "major" } : Array.Empty<string>(),
                        NotesUrl: $"https://www.npmjs.com/package/{prop.Name}"));
                }
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    if (el.ValueKind != JsonValueKind.Object) continue;
                    var name = el.TryGetProperty("packageName", out var pn) ? pn.GetString() ?? ""
                        : el.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    var cur = el.TryGetProperty("current", out var c) ? c.GetString() ?? "" : "";
                    var latest = el.TryGetProperty("latest", out var l) ? l.GetString() ?? "" : "";
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(latest)) continue;

                    list.Add(new UpdateItem(
                        Source: "pnpm",
                        Id: name,
                        Name: name,
                        Current: cur,
                        Available: latest,
                        Scope: "user",
                        NeedsAdmin: false,
                        Flags: UpdaterExec.IsMajorJump(cur, latest) ? new[] { "major" } : Array.Empty<string>(),
                        NotesUrl: $"https://www.npmjs.com/package/{name}"));
                }
            }
        }
        catch { }

        return list;
    }

    public async IAsyncEnumerable<UpdateEvent> ApplyAsync(
        IReadOnlyList<UpdateItem> items,
        bool runElevated,
        ElevationBroker? broker,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var pnpm = Catalog.OnPath("pnpm");
        if (string.IsNullOrWhiteSpace(pnpm))
        {
            yield return new UpdateEvent("error", Id, "", "pnpm not found on PATH.");
            yield break;
        }

        foreach (var it in items)
        {
            ct.ThrowIfCancellationRequested();
            if (!SafePkgNameRegex().IsMatch(it.Id))
            {
                yield return new UpdateEvent("itemDone", Id, it.Id, $"Skipped invalid pnpm package name '{it.Id}'.", Ok: false);
                continue;
            }

            yield return new UpdateEvent("log", Id, it.Id, $"pnpm add -g {it.Id}@latest");
            await foreach (var ev in UpdaterExec.RunStreamingAsync(
                Id,
                it.Id,
                pnpm,
                new[] { "add", "-g", $"{it.Id}@latest" },
                ct).ConfigureAwait(false))
            {
                yield return ev;
            }
        }
    }
}
