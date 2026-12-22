using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Updater.Sources;

internal sealed class PipSource : IUpdateSource
{
    public string Id => "pip";
    public string DisplayName => "pip (global, off by default)";
    public bool DefaultEnabled => false;
    public bool Detected => ResolvePip() is not null;

    private static string? ResolvePip() => Catalog.OnPath("pip") ?? Catalog.OnPath("pip3");

    public async Task<IReadOnlyList<UpdateItem>> ListAsync(CancellationToken ct)
    {
        var pip = ResolvePip();
        if (string.IsNullOrWhiteSpace(pip)) return Array.Empty<UpdateItem>();

        try
        {
            var (code, stdout, _) = await UpdaterExec.RunCaptureAsync(
                pip,
                new[] { "list", "--outdated", "--format=json" },
                ct).ConfigureAwait(false);
            if (code != 0) return Array.Empty<UpdateItem>();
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
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;

            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                var name = el.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                var cur = el.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
                var avail = el.TryGetProperty("latest_version", out var lv) ? lv.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(avail)) continue;

                list.Add(new UpdateItem(
                    Source: "pip",
                    Id: name,
                    Name: name,
                    Current: cur,
                    Available: avail,
                    Scope: "user",
                    NeedsAdmin: false,
                    Flags: UpdaterExec.IsMajorJump(cur, avail) ? new[] { "major" } : Array.Empty<string>(),
                    NotesUrl: $"https://pypi.org/project/{Uri.EscapeDataString(name)}/"));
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
        var pip = ResolvePip();
        if (string.IsNullOrWhiteSpace(pip))
        {
            yield return new UpdateEvent("error", Id, "", "pip not found on PATH.");
            yield break;
        }

        foreach (var it in items)
        {
            ct.ThrowIfCancellationRequested();
            if (!Elevated.IsValidId(it.Id))
            {
                yield return new UpdateEvent("itemDone", Id, it.Id, $"Skipped invalid pip package ID '{it.Id}'.", Ok: false);
                continue;
            }

            yield return new UpdateEvent("log", Id, it.Id, $"pip install --upgrade {it.Id}");
            await foreach (var ev in UpdaterExec.RunStreamingAsync(
                Id,
                it.Id,
                pip,
                new[] { "install", "--upgrade", it.Id },
                ct).ConfigureAwait(false))
            {
                yield return ev;
            }
        }
    }
}
