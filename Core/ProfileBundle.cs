using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace EmilyLauncher.Core;

public sealed class ProfileGeneralSettings
{
    public string Language { get; set; } = "en";
    public bool HideOnBlur { get; set; } = false;
    public bool ShowInTaskbar { get; set; } = true;
    public string CloseAction { get; set; } = "tray";
    public bool CloseAfterLaunch { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public string View { get; set; } = "grid";
    public string Accent { get; set; } = "amber";
    public bool Compact { get; set; }
    public bool ShowClock { get; set; } = true;
    public string Backdrop { get; set; } = "mica";
    public bool WatchDesktop { get; set; } = true;
    public bool AutoTidy { get; set; }
    public bool ColorCategories { get; set; } = true;
    public Dictionary<string, string> CatColors { get; set; } = new();
    public bool AutoUpdate { get; set; } = true;
    public string UpdaterCadence { get; set; } = "weekly";
    public bool FileSearch { get; set; } = true;
    public string AskBackend { get; set; } = "ollama";
    public string LocalModel { get; set; } = "qwen2.5:14b-instruct";
    public string DeepAsk { get; set; } = "";
    public int StaleDays { get; set; } = 90;
    public string Hotkey { get; set; } = "Ctrl+Alt+L";
    public string CaptureHotkey { get; set; } = "Ctrl+Alt+N";
    public string ActiveProfile { get; set; } = "";
}

public sealed class ProfilePackage
{
    public const string SupportedSchema = "elauncher.profile/1";

    public string Schema { get; set; } = SupportedSchema;
    public string ExportedAt { get; set; } = "";
    public ProfileGeneralSettings General { get; set; } = new();
    public ThemeSettings Theme { get; set; } = new();
    public RailSettings Rail { get; set; } = new();
    public Dictionary<string, string> Keymap { get; set; } = new();
    public List<SavedLayout> Layouts { get; set; } = new();
    public List<Profile> Profiles { get; set; } = new();
}

/// <summary>
/// Exports and imports *.elprofile.json (settings, theme, keymap, saved layouts, focus profiles ONLY).
/// Never includes catalog paths, tidy/capture folders, pack paths, AI workspace roots, or DPAPI secrets.
/// </summary>
internal static class ProfileBundle
{
    public static ProfilePackage BuildPackage(Config cfg)
    {
        var s = cfg.Settings ?? new Settings();
        var theme = CloneTheme(s.Theme);
        return new ProfilePackage
        {
            Schema = ProfilePackage.SupportedSchema,
            ExportedAt = DateTimeOffset.UtcNow.ToString("O"),
            General = new ProfileGeneralSettings
            {
                Language = s.Language is "ar" ? "ar" : "en",
                HideOnBlur = s.HideOnBlur,
                ShowInTaskbar = s.ShowInTaskbar,
                CloseAction = s.CloseAction is "tray" or "minimize" or "ask" or "quit" ? s.CloseAction : "tray",
                CloseAfterLaunch = s.CloseAfterLaunch,
                StartWithWindows = s.StartWithWindows,
                View = s.View is "list" ? "list" : "grid",
                Accent = s.Accent ?? "amber",
                Compact = s.Compact,
                ShowClock = s.ShowClock,
                Backdrop = s.Backdrop is "mica" or "acrylic" or "solid" ? s.Backdrop : "mica",
                WatchDesktop = s.WatchDesktop,
                AutoTidy = s.AutoTidy,
                ColorCategories = s.ColorCategories,
                CatColors = new Dictionary<string, string>(s.CatColors ?? new(), StringComparer.OrdinalIgnoreCase),
                AutoUpdate = s.AutoUpdate,
                UpdaterCadence = s.Updater?.Cadence ?? "weekly",
                FileSearch = s.FileSearch,
                AskBackend = s.AskBackend ?? "ollama",
                LocalModel = s.LocalModel ?? "qwen2.5:14b-instruct",
                DeepAsk = s.Ai?.DeepAsk ?? "",
                StaleDays = Math.Max(14, s.StaleDays),
                Hotkey = s.Hotkey ?? "Ctrl+Alt+L",
                CaptureHotkey = s.CaptureHotkey ?? "Ctrl+Alt+N",
                ActiveProfile = s.ActiveProfile ?? "",
            },
            Theme = theme,
            Rail = Store.NormalizeRail(s.Rail),
            Keymap = new Dictionary<string, string>(s.Keymap ?? new(), StringComparer.OrdinalIgnoreCase),
            Layouts = (s.Layouts ?? []).Select(CloneLayout).Where(l => !string.IsNullOrWhiteSpace(l.Id) || !string.IsNullOrWhiteSpace(l.Name)).ToList(),
            Profiles = (s.Profiles ?? []).Select(CloneProfile).ToList(),
        };
    }

    public static string ExportJson(Config cfg) =>
        JsonSerializer.Serialize(BuildPackage(cfg), Store.Json);

    public static ProfilePackage Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("This file is not an Elauncher profile.");
        if (!root.TryGetProperty("schema", out var schEl) ||
            schEl.ValueKind != JsonValueKind.String ||
            !string.Equals(schEl.GetString(), ProfilePackage.SupportedSchema, StringComparison.Ordinal))
            throw new InvalidDataException("Unsupported profile schema (expected elauncher.profile/1).");

        var pkg = JsonSerializer.Deserialize<ProfilePackage>(root.GetRawText(), Store.Json)
            ?? throw new InvalidDataException("The profile file is empty.");
        pkg.General ??= new ProfileGeneralSettings();
        pkg.Theme ??= new ThemeSettings();
        pkg.Rail = Store.NormalizeRail(pkg.Rail);
        pkg.Keymap ??= new Dictionary<string, string>();
        pkg.Layouts ??= new List<SavedLayout>();
        pkg.Profiles ??= new List<Profile>();
        return pkg;
    }

    public static void ApplyTo(Config target, ProfilePackage pkg)
    {
        target.Settings ??= new Settings();
        var s = target.Settings;
        var g = pkg.General ?? new ProfileGeneralSettings();

        s.Language = g.Language is "ar" ? "ar" : "en";
        s.HideOnBlur = g.HideOnBlur;
        s.ShowInTaskbar = g.ShowInTaskbar;
        s.CloseAction = g.CloseAction is "tray" or "minimize" or "ask" or "quit" ? g.CloseAction : "tray";
        s.CloseAfterLaunch = g.CloseAfterLaunch;
        s.StartWithWindows = g.StartWithWindows;
        s.View = g.View is "list" ? "list" : "grid";
        s.Accent = string.IsNullOrWhiteSpace(g.Accent) ? "amber" : g.Accent;
        s.Compact = g.Compact;
        s.ShowClock = g.ShowClock;
        s.Backdrop = g.Backdrop is "mica" or "acrylic" or "solid" ? g.Backdrop : "mica";
        s.WatchDesktop = g.WatchDesktop;
        s.AutoTidy = g.AutoTidy;
        s.ColorCategories = g.ColorCategories;
        s.CatColors = new Dictionary<string, string>(g.CatColors ?? new(), StringComparer.OrdinalIgnoreCase);
        s.AutoUpdate = g.AutoUpdate;
        s.Updater ??= new UpdaterSettings();
        s.Updater.Cadence = g.UpdaterCadence is "daily" or "weekly" or "manual" ? g.UpdaterCadence : "weekly";
        s.FileSearch = g.FileSearch;
        s.AskBackend = string.IsNullOrWhiteSpace(g.AskBackend) ? "ollama" : g.AskBackend;
        s.LocalModel = string.IsNullOrWhiteSpace(g.LocalModel) ? "qwen2.5:14b-instruct" : g.LocalModel;
        s.Ai ??= new AiSettings();
        s.Ai.DefaultAsk = s.AskBackend;
        s.Ai.DeepAsk = g.DeepAsk ?? "";
        s.StaleDays = Math.Max(14, g.StaleDays);
        if (!string.IsNullOrWhiteSpace(g.Hotkey)) s.Hotkey = g.Hotkey;
        if (!string.IsNullOrWhiteSpace(g.CaptureHotkey)) s.CaptureHotkey = g.CaptureHotkey;
        s.ActiveProfile = g.ActiveProfile ?? "";

        s.Theme = CloneTheme(pkg.Theme);
        s.Rail = Store.NormalizeRail(pkg.Rail);
        if (s.Theme.Backdrop is not ("mica" or "acrylic" or "solid"))
            s.Theme.Backdrop = s.Backdrop;
        else
            s.Backdrop = s.Theme.Backdrop;

        s.Keymap = new Dictionary<string, string>(pkg.Keymap ?? new(), StringComparer.OrdinalIgnoreCase);
        s.Layouts = (pkg.Layouts ?? []).Select(CloneLayout).ToList();
        s.Profiles = (pkg.Profiles ?? []).Select(CloneProfile).ToList();
    }

    public static void ImportJson(Config target, string json) =>
        ApplyTo(target, Parse(json));

    private static ThemeSettings CloneTheme(ThemeSettings? src)
    {
        src ??= new ThemeSettings();
        return new ThemeSettings
        {
            Preset = src.Preset is "amber-terminal" or "graphite" or "paper" or "high-contrast" ? src.Preset : "amber-terminal",
            AccentHex = SanitizeHex(src.AccentHex),
            Backdrop = src.Backdrop is "mica" or "acrylic" or "solid" ? src.Backdrop : "mica",
            Density = src.Density is "compact" or "cozy" or "comfortable" ? src.Density : "cozy",
            UiFont = src.UiFont ?? "",
            MonoFont = src.MonoFont ?? "",
            Scale = src.Scale > 0 ? Math.Clamp(src.Scale, ThemeSettings.MinScale, ThemeSettings.MaxScale) : ThemeSettings.DefaultScale,
            Radius = Math.Clamp(src.Radius, 0, 24),
        };
    }

    private static SavedLayout CloneLayout(SavedLayout src) => new()
    {
        Id = string.IsNullOrWhiteSpace(src.Id) ? Store.Slug(src.Name ?? "layout") : src.Id,
        Name = src.Name ?? "",
        Items = (src.Items ?? [])
            .Where(i => i is not null && !string.IsNullOrWhiteSpace(i.Ref))
            .Select(i => new SavedLayoutItem
            {
                Ref = SanitizeRef(i.Ref),
                Placement = i.Placement is null ? null : new Placement
                {
                    Monitor = Math.Max(0, i.Placement.Monitor),
                    X = Math.Clamp(i.Placement.X, 0, 1),
                    Y = Math.Clamp(i.Placement.Y, 0, 1),
                    W = Math.Clamp(i.Placement.W, 0.05, 1),
                    H = Math.Clamp(i.Placement.H, 0.05, 1),
                    Maximize = i.Placement.Maximize,
                },
            })
            .ToList(),
    };

    private static Profile CloneProfile(Profile src) => new()
    {
        Id = string.IsNullOrWhiteSpace(src.Id) ? Store.Slug(src.Name ?? "profile") : src.Id,
        Name = src.Name ?? "",
        Pins = (src.Pins ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).ToList(),
        HideCats = (src.HideCats ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).ToList(),
        Start = src.Start ?? "",
        PowerPlan = src.PowerPlan ?? "",
        DesktopIcons = src.DesktopIcons ?? "",
        Theme = src.Theme is null ? null : CloneTheme(src.Theme),
        Layout = src.Layout ?? "",
    };

    private static string SanitizeHex(string? hex)
    {
        var h = (hex ?? "").Trim();
        if (h.Length == 0) return "";
        if (!h.StartsWith('#')) h = "#" + h;
        if (h.Length != 7) return "";
        for (int i = 1; i < 7; i++)
            if (!Uri.IsHexDigit(h[i])) return "";
        return h.ToLowerInvariant();
    }

    private static string SanitizeRef(string rawRef)
    {
        // SavedLayout references are app IDs (slugs), never filesystem paths.
        var r = (rawRef ?? "").Trim();
        if (r.Contains('\\') || r.Contains('/') || r.Contains(':'))
            return Store.Slug(Path.GetFileNameWithoutExtension(r));
        return r;
    }
}
