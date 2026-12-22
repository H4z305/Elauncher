using System;
using System.IO;

namespace EmilyLauncher.Core;

internal static class Paths
{
    public const string DefaultBrandName = "Elauncher";
    public const string ProductFolderName = "Elauncher";
    public const string AppDataFolderName = "EmilyLauncher";

    public static string DataDir =>
        Environment.GetEnvironmentVariable("EMILY_LAUNCHER_DATA")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppDataFolderName);

    public static string LocalDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProductFolderName);

    public static string LegacyLocalDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppDataFolderName);

    public static string ToolsDir => Path.Combine(AppContext.BaseDirectory, "tools");

    public static string ShortcutsDefault => Path.Combine(LocalDir, "Shortcuts");

    public static string CaptureDefault => Path.Combine(LocalDir, "Notes");

    public static string LogsDir => Path.Combine(DataDir, "logs");

    public static string JobsDir => Path.Combine(LocalDir, "jobs");

    public static string PacksDir => Path.Combine(DataDir, "packs");

    public static string WuShieldDir => Path.Combine(DataDir, "wushield");

    public static string SecretsPath => Path.Combine(DataDir, "secrets.bin");

    public static string OrganizeUndoPath => Path.Combine(DataDir, "organise-undo.json");

    public static string KinlinkHome =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Kinlink");

    public static string ConfigPath => Path.Combine(DataDir, "config.json");

    public static string V1BackupPath => Path.Combine(DataDir, "config.v1-backup.json");

    public static string BackupDir => Path.Combine(DataDir, "backups");

    private static bool HasDataOverride =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EMILY_LAUNCHER_DATA"));

    public static string IconDir =>
        Path.Combine(HasDataOverride ? DataDir : LegacyLocalDir, "icons");

    public static string WebViewDir =>
        Path.Combine(HasDataOverride ? DataDir : LegacyLocalDir, "webview");
}
