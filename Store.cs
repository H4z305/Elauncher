using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using EmilyLauncher.Core;

namespace EmilyLauncher;

public sealed class AppEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Cat { get; set; } = "Other";
    /// <summary>The category Elauncher picked itself. If Cat says something else, the user chose it and it stays.</summary>
    public string AutoCat { get; set; } = "";
    /// <summary>The service pack this entry came with, or "".</summary>
    public string Pack { get; set; } = "";
    /// <summary>"app" (exe/bat/file), "url", or "folder".</summary>
    public string Kind { get; set; } = "app";
    public string Path { get; set; } = "";
    public string Args { get; set; } = "";
    public string Note { get; set; } = "";
    public string Icon { get; set; } = "";
    public bool Pinned { get; set; }
    public bool Admin { get; set; }
    public string GameId { get; set; } = "";
    public int Port { get; set; }
    public double Order { get; set; }
    public string Mode { get; set; } = "menu";
    public List<SubItem> Items { get; set; } = new();
    public string Batch { get; set; } = "";
    public bool GpuHeavy { get; set; }
    public long Added { get; set; }
    public bool Archived { get; set; }
}

public sealed class Placement
{
    public int Monitor { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; } = 1;
    public double H { get; set; } = 1;
    public bool Maximize { get; set; }
}

public sealed class Profile
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> Pins { get; set; } = new();
    public List<string> HideCats { get; set; } = new();
    public string Start { get; set; } = "";
    public string PowerPlan { get; set; } = "";
    public string DesktopIcons { get; set; } = "";
    public ThemeSettings? Theme { get; set; }
    public string Layout { get; set; } = "";
}

public sealed class SubItem
{
    public string Label { get; set; } = "";
    public string Ref { get; set; } = "";
    public string Kind { get; set; } = "app";
    public string Path { get; set; } = "";
    public string Args { get; set; } = "";
    public bool Admin { get; set; }
    public Placement? Place { get; set; }
}

public sealed class UsageEntry
{
    public int Count { get; set; }
    public long Last { get; set; }
}

public sealed class ModuleSettings
{
    public bool Enabled { get; set; }
    public Dictionary<string, string> Values { get; set; } = new();
}

public sealed class ThemeSettings
{
    public string Preset { get; set; } = "amber-terminal";
    public string AccentHex { get; set; } = "";
    public string Backdrop { get; set; } = "mica";
    public string Density { get; set; } = "cozy";
    public string UiFont { get; set; } = "";
    public string MonoFont { get; set; } = "";
    public const double DefaultScale = 1.25, MinScale = 0.8, MaxScale = 1.75;
    public double Scale { get; set; } = DefaultScale;
    public int Radius { get; set; } = 12;
}

public sealed class RailSettings
{
    public string Style { get; set; } = "flat";
    public int Width { get; set; } = 196;
    public bool ShowCounts { get; set; } = true;
    public bool Compact { get; set; }
    public bool CategoriesCollapsed { get; set; }
    public List<string> CategoryOrder { get; set; } = new();
    public List<string> HiddenCategories { get; set; } = new();
    public List<string> HiddenTabs { get; set; } = new();
}

public sealed class SavedLayoutItem
{
    public string Ref { get; set; } = "";
    public Placement? Placement { get; set; }
}

public sealed class SavedLayout
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<SavedLayoutItem> Items { get; set; } = new();
}

public sealed class AiEndpoint
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "ollama";
    public string Name { get; set; } = "";
    public string Endpoint { get; set; } = "";
    public string Model { get; set; } = "";
}

public sealed class AiSettings
{
    public List<AiEndpoint> Providers { get; set; } = new();
    public string DefaultAsk { get; set; } = "ollama";
    public string DeepAsk { get; set; } = "";
    public string WorkspaceRoot { get; set; } = "";
    public string LastPlanId { get; set; } = "";
}

public sealed class UpdaterSettings
{
    public Dictionary<string, bool> Sources { get; set; } = new();
    public List<string> ExcludedIds { get; set; } = new();
    public List<string> Blocklist { get; set; } = new() { "onedrive", "python" };
    public Dictionary<string, string> Holds { get; set; } = new();
    /// <summary>"source:id" and the one version the user does not want. A newer one is offered again.</summary>
    public Dictionary<string, string> SkippedVersions { get; set; } = new();
    public string Cadence { get; set; } = "weekly";
    public string LastCheckUtc { get; set; } = "";
    public bool PreventAutoRestart { get; set; } = true;
    /// <summary>Asks background apps that an installer started to close. Off unless the user turns it on.</summary>
    public bool PreventAutoLaunch { get; set; }
    /// <summary>Missing in files written before 2.1.1, where the setting was on without the user having chosen it.</summary>
    public int AutoCloseRev { get; set; } = 1;
    /// <summary>True until the user has read, once, why the setting was turned off.</summary>
    public bool AutoCloseNotice { get; set; }
}

public sealed class PackRef
{
    public string Id { get; set; } = "";
    public string Path { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public Dictionary<string, string> Vars { get; set; } = new();
    public List<string> ApprovedActions { get; set; } = new();
}

public sealed class Settings
{
    public string Hotkey { get; set; } = "Ctrl+Alt+L";
    public bool HideOnBlur { get; set; } = false;
    public bool ShowInTaskbar { get; set; } = true;
    public string CloseAction { get; set; } = "tray";
    public bool CloseAfterLaunch { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public string View { get; set; } = "grid";
    public string Accent { get; set; } = "amber";
    public bool Compact { get; set; }
    public bool ShowClock { get; set; } = true;

    public string TidyFolder { get; set; } = "";
    public bool WatchDesktop { get; set; } = true;
    public bool AutoTidy { get; set; }
    public string LastImportBatch { get; set; } = "";

    public string Backdrop { get; set; } = "mica";
    public bool ColorCategories { get; set; } = true;
    public Dictionary<string, string> CatColors { get; set; } = new();

    public string UpdateFeed { get; set; } = "";
    public bool AutoUpdate { get; set; } = true;
    public string LastUpdateCheck { get; set; } = "";

    public string CaptureHotkey { get; set; } = "Ctrl+Alt+N";
    public string CaptureFolder { get; set; } = "";
    public bool FileSearch { get; set; } = true;
    public string AskBackend { get; set; } = "ollama";
    public string LocalModel { get; set; } = "qwen2.5:14b-instruct";
    public string ActiveProfile { get; set; } = "";
    public List<Profile> Profiles { get; set; } = new();
    public int StaleDays { get; set; } = 90;

    // v2 additions
    public bool SetupDone { get; set; }
    public string Language { get; set; } = "en";
    public string OnboardCliPath { get; set; } = "";
    public List<string> ScannerRoots { get; set; } = new();
    public Dictionary<string, ModuleSettings> Modules { get; set; } = new();
    public ThemeSettings Theme { get; set; } = new();
    public RailSettings Rail { get; set; } = new();
    public Dictionary<string, string> Keymap { get; set; } = new();
    public List<SavedLayout> Layouts { get; set; } = new();
    public AiSettings Ai { get; set; } = new();
    public UpdaterSettings Updater { get; set; } = new();
    public List<PackRef> Packs { get; set; } = new();

    public int X { get; set; }
    public int Y { get; set; }
    public int W { get; set; }
    public int H { get; set; }
    /// <summary>"normal", "maximized" or "fullscreen". X, Y, W and H are the size to go back to.</summary>
    public string WindowState { get; set; } = "normal";
}

/// <summary>What an upgrade changed, shown on Home until the user has read it.</summary>
public sealed class UpgradeNotice
{
    public List<RemovedEntry> Removed { get; set; } = new();
    public bool Resized { get; set; }
    public bool Resorted { get; set; }
}

public sealed class RemovedEntry
{
    public int Index { get; set; }
    public AppEntry App { get; set; } = new();
    /// <summary>Ids of the focus profiles that had it pinned.</summary>
    public List<string> Profiles { get; set; } = new();
}

public sealed class Config
{
    public int Version { get; set; } = 2;
    public Settings Settings { get; set; } = new();
    public List<AppEntry> Apps { get; set; } = new();
    public Dictionary<string, UsageEntry> Usage { get; set; } = new();
    public int SeedVersion { get; set; }
    /// <summary>The last upgrade that ran on this file (220 for 2.2.0). 0 in files from before that.</summary>
    public int UpgradeRev { get; set; }
    public UpgradeNotice? Notice { get; set; }
    public List<string> KnownStart { get; set; } = new();
}

public static class Store
{
    public static string Dir => Paths.DataDir;
    public static string LocalDir => Paths.LocalDir;
    public static string ConfigPath => Paths.ConfigPath;
    public static string IconDir => Paths.IconDir;
    public static string WebViewDir => Paths.WebViewDir;
    public static string BackupDir => Paths.BackupDir;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public sealed record PersistenceStatus(bool Unsaved, bool RecoveryRequired, string Error, string? Backup);
    public static PersistenceStatus Status { get; private set; } = new(false, false, "", null);
    private static readonly object SaveLock = new();
    public static void MarkDirty() => Status = Status with { Unsaved = true };

    private static Config ReadCatalog(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("apps", out var apps) || apps.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("This file is not a Launcher catalog.");
        var cfg = Normalize(JsonSerializer.Deserialize<Config>(document.RootElement.GetRawText(), Json)
            ?? throw new InvalidDataException("The catalog is empty."));
        TurnOffOldAutoClose(cfg, document.RootElement);
        return cfg;
    }

    /// <summary>Until 2.1.0 "Close apps opened by installers" was on by default and could close the user's own programs.
    /// Nobody chose that, so it goes off once, with an explanation.</summary>
    private static void TurnOffOldAutoClose(Config cfg, JsonElement root)
    {
        if (!root.TryGetProperty("settings", out var settings) || settings.ValueKind != JsonValueKind.Object ||
            !settings.TryGetProperty("updater", out var updater) || updater.ValueKind != JsonValueKind.Object ||
            updater.TryGetProperty("autoCloseRev", out _) || !cfg.Settings.Updater.PreventAutoLaunch) return;
        cfg.Settings.Updater.PreventAutoLaunch = false;
        cfg.Settings.Updater.AutoCloseNotice = true;
    }

    private static string? LatestBackup()
    {
        IEnumerable<string> daily;
        try { daily = Directory.Exists(BackupDir) ? Directory.GetFiles(BackupDir, "config-*.json").OrderByDescending(x => x) : Array.Empty<string>(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { daily = Array.Empty<string>(); }
        var paths = new[] { ConfigPath + ".previous", Paths.V1BackupPath }.Concat(daily);
        foreach (var path in paths)
        {
            try { if (File.Exists(path)) { ReadCatalog(path); return path; } } catch { }
        }
        return null;
    }

    public static void PreserveOwnerPins(Config incoming, Config current, IReadOnlyDictionary<string, bool> baseline)
    {
        var pins = current.Apps.ToDictionary(a => a.Id, a => a.Pinned);
        foreach (var entry in incoming.Apps)
            if (baseline.TryGetValue(entry.Id, out var before) && entry.Pinned == before && pins.TryGetValue(entry.Id, out var owner))
                entry.Pinned = owner;
    }

    public static Config Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var cfg = ReadCatalog(ConfigPath);
                bool migrated = cfg.Version < 2;
                if (migrated)
                {
                    Migrate(cfg, ConfigPath);
                    Status = new(false, false, "", null);
                    Save(cfg);
                }
                else
                {
                    Status = new(false, false, "", null);
                }
                return cfg;
            }
        }
        catch (Exception ex)
        {
            Log.Error("config load failed — automatic saves blocked pending recovery", ex);
            Status = new(false, true, ex.Message, LatestBackup());
        }
        return new Config();
    }

    public static void Migrate(Config c, string? sourceConfigPath = null)
    {
        if (c.Version >= 2) return;

        if (!string.IsNullOrWhiteSpace(sourceConfigPath) && File.Exists(sourceConfigPath))
        {
            var backupPath = Paths.V1BackupPath;
            Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
            if (!File.Exists(backupPath))
                File.Copy(sourceConfigPath, backupPath, overwrite: false);
        }

        c.Settings ??= new Settings();
        c.Settings.SetupDone = true;
        c.Settings.Ai ??= new AiSettings();

        var backend = (c.Settings.AskBackend ?? "").Trim().ToLowerInvariant();
        if (backend is "codex" or "claude")
        {
            c.Settings.Ai.DefaultAsk = "ollama";
            if (string.IsNullOrWhiteSpace(c.Settings.Ai.DeepAsk))
                c.Settings.Ai.DeepAsk = "emily";
            c.Settings.AskBackend = "emily";
        }
        else
        {
            c.Settings.Ai.DefaultAsk = "ollama";
            c.Settings.AskBackend = "ollama";
        }

        c.Settings.Theme ??= new ThemeSettings();
        c.Settings.Theme.Backdrop = c.Settings.Backdrop;
        c.Settings.Theme.Scale = 1.0;   // the only size version 1 had
        c.Version = 2;
    }

    public static bool Save(Config cfg)
    {
        lock (SaveLock)
        {
            MarkDirty();
            if (Status.RecoveryRequired) return false;
            var tmp = ConfigPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Dir);
                var content = JsonSerializer.Serialize(Normalize(cfg), Json);
                using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var bytes = System.Text.Encoding.UTF8.GetBytes(content);
                    stream.Write(bytes);
                    stream.Flush(true);
                }
                ReadCatalog(tmp);
                if (File.Exists(ConfigPath)) File.Replace(tmp, ConfigPath, ConfigPath + ".previous", true);
                else File.Move(tmp, ConfigPath);
                Status = new(false, false, "", null);
                DailyBackup();
                return true;
            }
            catch (Exception ex)
            {
                Status = Status with { Unsaved = true, Error = ex.Message };
                Log.Error("config save failed", ex);
                return false;
            }
            finally { try { File.Delete(tmp); } catch { } }
        }
    }

    public static Config? Recover(bool useBackup)
    {
        lock (SaveLock)
        {
            if (!Status.RecoveryRequired) return null;
            var oldStatus = Status;
            try
            {
                var backup = LatestBackup();
                var cfg = useBackup ? ReadCatalog(backup ?? throw new IOException("No valid backup is available.")) : new Config();
                if (File.Exists(ConfigPath))
                    File.Copy(ConfigPath, ConfigPath + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N"));
                if (cfg.Version < 2) Migrate(cfg, null);
                Status = new(true, false, "", null);
                if (Save(cfg)) return cfg;
                Status = Status with { RecoveryRequired = true, Backup = backup };
            }
            catch (Exception ex) { Status = oldStatus with { Error = ex.Message }; }
            return null;
        }
    }

    /// <summary>Keeps the file as it was before an upgrade changes it. Never replaced, and not one of the daily backups.</summary>
    public static bool BackupBefore(string version)
    {
        if (!File.Exists(ConfigPath)) return true;
        try
        {
            Directory.CreateDirectory(BackupDir);
            var copy = Path.Combine(BackupDir, $"before-{version}.json");
            if (!File.Exists(copy)) File.Copy(ConfigPath, copy);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("backup before " + version, ex); return false; }
    }

    private static void DailyBackup()
    {
        try
        {
            Directory.CreateDirectory(BackupDir);
            var f = Path.Combine(BackupDir, "config-" + DateTime.Now.ToString("yyyyMMdd") + ".json");
            if (!File.Exists(f)) File.Copy(ConfigPath, f);
            foreach (var old in Directory.GetFiles(BackupDir, "config-*.json").OrderByDescending(x => x).Skip(14))
                File.Delete(old);
        }
        catch { }
    }

    internal static Config Normalize(Config c)
    {
        c.Apps ??= new List<AppEntry>();
        c.Apps.RemoveAll(a => a is null);
        c.Settings ??= new Settings();
        c.Settings.CatColors ??= new Dictionary<string, string>();
        c.Settings.Profiles ??= new List<Profile>();
        c.Settings.Modules ??= new Dictionary<string, ModuleSettings>();
        c.Settings.Theme ??= new ThemeSettings();
        c.Settings.Keymap ??= new Dictionary<string, string>();
        c.Settings.Layouts ??= new List<SavedLayout>();
        c.Settings.Ai ??= new AiSettings();
        c.Settings.Ai.Providers ??= new List<AiEndpoint>();
        c.Settings.Updater ??= new UpdaterSettings();
        c.Settings.Updater.Sources ??= new Dictionary<string, bool>();
        c.Settings.Updater.ExcludedIds ??= new List<string>();
        c.Settings.Updater.Blocklist ??= new List<string> { "onedrive" };
        c.Settings.Updater.Blocklist = c.Settings.Updater.Blocklist
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        c.Settings.Updater.Holds ??= new Dictionary<string, string>();
        c.Settings.Updater.SkippedVersions ??= new Dictionary<string, string>();
        if (c.Settings.Updater.Cadence is not ("manual" or "daily" or "weekly"))
            c.Settings.Updater.Cadence = "weekly";
        c.Settings.Updater.LastCheckUtc ??= "";
        c.Settings.Packs ??= new List<PackRef>();
        c.Settings.OnboardCliPath ??= "";
        c.Settings.ScannerRoots ??= new List<string>();

        if (c.Settings.Language is not ("en" or "ar")) c.Settings.Language = "en";
        if (string.IsNullOrWhiteSpace(c.Settings.AskBackend) || c.Settings.AskBackend == "local")
            c.Settings.AskBackend = "ollama";
        if (c.Settings.StaleDays < 14) c.Settings.StaleDays = 90;
        if (c.Settings.Backdrop is not ("mica" or "acrylic" or "solid")) c.Settings.Backdrop = "mica";
        if (c.Settings.Theme.Preset is not ("amber-terminal" or "graphite" or "paper" or "high-contrast"))
            c.Settings.Theme.Preset = "amber-terminal";
        if (c.Settings.Theme.Backdrop is not ("mica" or "acrylic" or "solid"))
            c.Settings.Theme.Backdrop = c.Settings.Backdrop;
        if (c.Settings.Theme.Density is not ("compact" or "cozy" or "comfortable"))
            c.Settings.Theme.Density = c.Settings.Compact ? "compact" : "cozy";
        c.Settings.Theme.Scale = c.Settings.Theme.Scale > 0
            ? Math.Clamp(c.Settings.Theme.Scale, ThemeSettings.MinScale, ThemeSettings.MaxScale) : ThemeSettings.DefaultScale;
        if (c.Settings.WindowState is not ("maximized" or "fullscreen")) c.Settings.WindowState = "normal";
        c.Settings.Theme.Radius = Math.Clamp(c.Settings.Theme.Radius, 0, 24);
        c.Settings.Theme.AccentHex ??= "";
        c.Settings.Theme.UiFont ??= "";
        c.Settings.Theme.MonoFont ??= "";
        c.Settings.Rail = NormalizeRail(c.Settings.Rail);

        var seenLayouts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        c.Settings.Layouts.RemoveAll(l => l is null);
        foreach (var lay in c.Settings.Layouts)
        {
            lay.Name ??= "";
            lay.Items ??= new List<SavedLayoutItem>();
            lay.Items.RemoveAll(i => i is null || string.IsNullOrWhiteSpace(i.Ref));
            if (string.IsNullOrWhiteSpace(lay.Id)) lay.Id = Slug(lay.Name.Length > 0 ? lay.Name : "layout");
            var baseLid = lay.Id; int ln = 2;
            while (!seenLayouts.Add(lay.Id)) lay.Id = baseLid + "-" + ln++;
            foreach (var item in lay.Items)
            {
                if (item.Placement is null) continue;
                item.Placement.Monitor = Math.Max(0, item.Placement.Monitor);
                item.Placement.X = Math.Clamp(item.Placement.X, 0, 1);
                item.Placement.Y = Math.Clamp(item.Placement.Y, 0, 1);
                item.Placement.W = Math.Clamp(item.Placement.W, 0.05, 1);
                item.Placement.H = Math.Clamp(item.Placement.H, 0.05, 1);
            }
        }
        foreach (var prof in c.Settings.Profiles)
        {
            if (prof is null) continue;
            prof.Pins ??= new List<string>();
            prof.HideCats ??= new List<string>();
            prof.Start ??= "";
            prof.PowerPlan ??= "";
            prof.DesktopIcons ??= "";
            prof.Layout ??= "";
        }

        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        c.Usage ??= new Dictionary<string, UsageEntry>();
        c.KnownStart ??= new List<string>();

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in c.Apps)
        {
            a.Name ??= ""; a.Path ??= ""; a.Args ??= ""; a.Note ??= ""; a.Icon ??= "";
            a.GameId ??= ""; a.Batch ??= ""; a.AutoCat ??= ""; a.Pack ??= ""; a.Items ??= new List<SubItem>();
            if (a.Added <= 0) a.Added = now;
            if (a.Mode is not ("menu" or "all")) a.Mode = "menu";
            if (string.IsNullOrWhiteSpace(a.Cat)) a.Cat = "Other";
            if (a.Kind is not ("app" or "url" or "folder" or "group")) a.Kind = "app";
            if (string.IsNullOrWhiteSpace(a.Id)) a.Id = Slug(a.Name);
            var baseId = a.Id; int n = 2;
            while (!seen.Add(a.Id)) a.Id = baseId + "-" + n++;
        }
        return c;
    }

    internal static RailSettings NormalizeRail(RailSettings? src)
    {
        var r = src ?? new RailSettings();
        return new RailSettings
        {
            Style = r.Style is "flat" or "pills" or "minimal" ? r.Style : "flat",
            Width = r.Width <= 0 ? 196 : Math.Clamp(r.Width, 156, 260),
            ShowCounts = r.ShowCounts,
            Compact = r.Compact,
            CategoriesCollapsed = r.CategoriesCollapsed,
            CategoryOrder = CleanUniqueList(r.CategoryOrder),
            HiddenCategories = CleanUniqueList(r.HiddenCategories),
            HiddenTabs = CleanUniqueList(r.HiddenTabs),
        };
    }

    private static List<string> CleanUniqueList(List<string>? items)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        if (items is null) return result;
        foreach (var raw in items)
        {
            var s = (raw ?? "").Trim();
            if (s.Length > 0 && seen.Add(s)) result.Add(s);
        }
        return result;
    }

    public static string Slug(string s)
    {
        var chars = new List<char>();
        foreach (var ch in s.ToLowerInvariant())
            chars.Add(char.IsLetterOrDigit(ch) ? ch : '-');
        var r = new string(chars.ToArray()).Trim('-');
        while (r.Contains("--")) r = r.Replace("--", "-");
        return r.Length == 0 ? "app" : r;
    }
}
