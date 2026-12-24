using System;
using System.IO;

namespace EmilyLauncher.Core;

internal static class Paths
{
    public const string DefaultBrandName = "Elauncher";
    public const string ProductFolderName = "Elauncher";
    public const string AppDataFolderName = "Elauncher";

    public static string DataDir =>
        Environment.GetEnvironmentVariable("ELAUNCHER_DATA")
        ?? Environment.GetEnvironmentVariable("EMILY_LAUNCHER_DATA")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppDataFolderName);

    public static string LocalDir =>
        Path.Combine(PcEdge.Folder(Environment.SpecialFolder.LocalApplicationData), ProductFolderName);

    public static string ToolsDir => Path.Combine(AppContext.BaseDirectory, "tools");

    public static string ShortcutsDefault => Path.Combine(LocalDir, "Shortcuts");

    public static string CaptureDefault => Path.Combine(LocalDir, "Notes");

    public static string LogsDir => Path.Combine(DataDir, "logs");

    public static string JobsDir => Path.Combine(LocalDir, "jobs");

    /// <summary>A downloaded Elauncher update waits here until it is installed.</summary>
    public static string UpdatesDir => Path.Combine(HasDataOverride ? DataDir : LocalDir, "updates");

    public static string PacksDir => Path.Combine(DataDir, "packs");

    public static string WuShieldDir => Path.Combine(DataDir, "wushield");

    public static string SecretsPath => Path.Combine(DataDir, "secrets.bin");

    public static string OrganizeUndoPath => Path.Combine(DataDir, "organise-undo.json");

    public static string KinlinkHome =>
        KinlinkHomeIn(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Kinlink"));

    /// <summary>
    /// The profile Kinlink's window uses: its root once an identity lives there, else "desktop-profile".
    /// The first run creates the identity, so ask every time. The file is never read.
    /// </summary>
    internal static string KinlinkHomeIn(string root) =>
        File.Exists(Path.Combine(root, "identity.key")) ? root : Path.Combine(root, "desktop-profile");

    /// <summary>Kinlink's per-user installer puts kl.exe here, beside kinlink.exe.</summary>
    public static string KinlinkCli => Path.Combine(
        PcEdge.Folder(Environment.SpecialFolder.LocalApplicationData), "Programs", "Kinlink", "kl.exe");

    public static string ConfigPath => Path.Combine(DataDir, "config.json");

    public static string V1BackupPath => Path.Combine(DataDir, "config.v1-backup.json");

    public static string BackupDir => Path.Combine(DataDir, "backups");

    private static bool HasDataOverride =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ELAUNCHER_DATA")) ||
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EMILY_LAUNCHER_DATA"));

    public static string IconDir =>
        Path.Combine(HasDataOverride ? DataDir : LocalDir, "icons");

    public static string WebViewDir =>
        Path.Combine(HasDataOverride ? DataDir : LocalDir, "webview");
}
