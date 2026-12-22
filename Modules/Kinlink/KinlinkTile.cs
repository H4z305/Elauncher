using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace EmilyLauncher.Modules.Kinlink;

public sealed record KinlinkPendingItem(string Kind, string Screen);

/// <summary>
/// `kl tile` v1. Everything here comes from another process, so each field is typed, bounded and
/// allowlisted; unknown fields are ignored and any other version is refused.
/// </summary>
public sealed record KinlinkTile(
    bool Sharing,
    string Availability,
    string Back,
    int PendingCount,
    IReadOnlyList<KinlinkPendingItem> PendingItems,
    IReadOnlyList<string> FriendsOnline,
    int FriendsTotal,
    int ProjectsActive,
    int BatonMine,
    string Update)
{
    public const int MaxChars = 64 * 1024;
    private const int MaxItems = 5;
    private const int MaxFriends = 8;
    private const int MaxAlias = 40;
    private const int MaxCount = 9999;

    public static readonly IReadOnlySet<string> Screens = new HashSet<string>(StringComparer.Ordinal)
    {
        "home", "friends", "decisions", "majlis", "projects", "workers", "shelf", "workspace", "settings", "circle", "pairing", "feedback",
    };

    private static readonly HashSet<string> Kinds = new(StringComparer.Ordinal)
    {
        "approval", "message", "pairing", "project", "feedback",
    };

    public static KinlinkTile? Parse(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > MaxChars) return null;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object || Number(r, "v") != 1) return null;

            var pending = Child(r, "pending");
            var basic = new KinlinkTile(false, ReadAvailability(r), "", Number(pending, "count"), [], [], 0, 0, 0, "");

            // With sharing off, nothing beyond status and count is read, whatever else the output holds.
            if (!r.TryGetProperty("sharing", out var sharing) || sharing.ValueKind != JsonValueKind.True) return basic;

            var friends = Items(r, "friendsOnline")
                .Select(f => PlainText(Text(f, "alias"), MaxAlias))
                .Where(a => a.Length > 0)
                .Take(MaxFriends)
                .ToList();
            var items = Items(pending, "items")
                .Where(i => i.ValueKind == JsonValueKind.Object)
                .Take(MaxItems)
                .Select(i => new KinlinkPendingItem(
                    Kinds.Contains(Text(i, "kind")) ? Text(i, "kind") : "other",
                    Screens.Contains(Text(i, "screen")) ? Text(i, "screen") : ""))
                .ToList();
            var projects = Child(r, "projects");

            return basic with
            {
                Sharing = true,
                Back = ReadBack(r),
                PendingCount = Math.Max(basic.PendingCount, items.Count),
                PendingItems = items,
                FriendsOnline = friends,
                FriendsTotal = Math.Max(Number(r, "friendsTotal"), friends.Count),
                ProjectsActive = Number(projects, "active"),
                BatonMine = Number(projects, "batonMine"),
                Update = ReadVersion(Text(r, "update")),
            };
        }
        catch (JsonException) { return null; }
    }

    internal static string ReadAvailability(JsonElement r) =>
        Text(r, "availability") is "available" or "busy" or "away" ? Text(r, "availability") : "unknown";

    /// <summary>"Back at" is a clock time (HH:MM) or nothing.</summary>
    internal static string ReadBack(JsonElement r) =>
        TimeOnly.TryParseExact(Text(r, "back"), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time.ToString("HH:mm", CultureInfo.InvariantCulture)
            : "";

    internal static int Number(JsonElement r, string name) =>
        r.ValueKind == JsonValueKind.Object && r.TryGetProperty(name, out var v) &&
        v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)
            ? Math.Clamp(n, 0, MaxCount)
            : 0;

    private static string Text(JsonElement r, string name)
    {
        if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String)
            return "";
        try { return v.GetString() ?? ""; }
        catch (InvalidOperationException) { return ""; } // an unpaired surrogate escape
    }

    private static JsonElement Child(JsonElement r, string name) =>
        r.ValueKind == JsonValueKind.Object && r.TryGetProperty(name, out var v) ? v : default;

    private static IEnumerable<JsonElement> Items(JsonElement r, string name) =>
        Child(r, name) is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray() : [];

    private static string ReadVersion(string v) =>
        v.Length is > 0 and <= 24 && char.IsAsciiDigit(v[0]) && v.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '+') ? v : "";

    /// <summary>One line without control, invisible or direction-changing characters.</summary>
    private static string PlainText(string raw, int max)
    {
        var sb = new StringBuilder();
        int used = 0;
        foreach (var rune in raw.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) continue;
            if (used++ == max) { sb.Append('…'); break; }
            sb.Append(rune.ToString());
        }
        return sb.ToString().Trim();
    }
}
