using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;

namespace EmilyLauncher.Modules.Updater.Sources;

internal sealed partial class NpmSource : IUpdateSource
{
    public string Id => "npm";
    public string DisplayName => "npm (global)";
    public bool DefaultEnabled => true;
    public bool Detected => Catalog.OnPath("npm") is not null;

    [GeneratedRegex(@"^(?:@[A-Za-z0-9][A-Za-z0-9._\-]*/)?[A-Za-z0-9][A-Za-z0-9._\-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeNpmNameRegex();

    internal static bool IsSafePackageName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && SafeNpmNameRegex().IsMatch(name);

    public async Task<IReadOnlyList<UpdateItem>> ListAsync(CancellationToken ct)
    {
        var npm = Catalog.OnPath("npm");
        if (string.IsNullOrWhiteSpace(npm)) return Array.Empty<UpdateItem>();

        try
        {
            // npm outdated returns exit code 1 whenever outdated packages exist.
            var (_, stdout, _) = await UpdaterExec.RunCaptureAsync(
                npm,
                new[] { "outdated", "-g", "--json" },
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
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return list;

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                var cur = prop.Value.TryGetProperty("current", out var c) ? c.GetString() ?? "" : "";
                var latest = prop.Value.TryGetProperty("latest", out var l) ? l.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(latest) || string.Equals(cur, latest, StringComparison.OrdinalIgnoreCase))
                    continue;

                var flags = new List<string>();
                if (UpdaterExec.IsMajorJump(cur, latest)) flags.Add("major");

                list.Add(new UpdateItem(
                    Source: "npm",
                    Id: prop.Name,
                    Name: prop.Name,
                    Current: string.IsNullOrWhiteSpace(cur) ? "missing" : cur,
                    Available: latest,
                    Scope: "user",
                    NeedsAdmin: false,
                    Flags: flags.ToArray(),
                    NotesUrl: $"https://www.npmjs.com/package/{prop.Name}"));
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
        var npm = Catalog.OnPath("npm");
        if (string.IsNullOrWhiteSpace(npm))
        {
            yield return new UpdateEvent("error", Id, "", "npm not found on PATH.");
            yield break;
        }

        foreach (var it in items)
        {
            ct.ThrowIfCancellationRequested();
            if (!SafeNpmNameRegex().IsMatch(it.Id))
            {
                yield return new UpdateEvent("itemDone", Id, it.Id, $"Skipped invalid npm package name '{it.Id}'.", Ok: false);
                continue;
            }

            yield return new UpdateEvent("log", Id, it.Id, $"npm i -g {it.Id}@latest");
            await foreach (var ev in UpdaterExec.RunStreamingAsync(
                Id,
                it.Id,
                npm,
                new[] { "i", "-g", $"{it.Id}@latest" },
                ct).ConfigureAwait(false))
            {
                yield return ev;
            }
        }
    }

    public static async Task<string> LookupReleaseNotesAsync(string pkgName, CancellationToken ct)
    {
        if (!SafeNpmNameRegex().IsMatch(pkgName)) return "";
        var npm = Catalog.OnPath("npm");
        if (string.IsNullOrWhiteSpace(npm)) return "";

        try
        {
            var (_, stdout, _) = await UpdaterExec.RunCaptureAsync(
                npm,
                new[] { "view", pkgName, "repository.url", "--json" },
                ct,
                TimeSpan.FromSeconds(20)).ConfigureAwait(false);

            var clean = stdout.Trim().Trim('"');
            if (clean.StartsWith("git+", StringComparison.OrdinalIgnoreCase))
                clean = clean[4..];
            if (clean.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
                clean = clean[..^4];
            if (clean.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                return clean;
        }
        catch { }
        return $"https://www.npmjs.com/package/{pkgName}";
    }
}
