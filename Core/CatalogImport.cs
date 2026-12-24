using System.Collections.Generic;

namespace EmilyLauncher.Core;

/// <summary>
/// A catalog file from somebody else brings apps and looks, never trust. Everything that decides where updates come from,
/// what may run without asking, or where the user's keys are sent stays as it is on this PC.
/// </summary>
internal static class CatalogImport
{
    public static Config ForThisPc(Config imported, Config current)
    {
        var s = Store.Normalize(imported).Settings;
        var mine = current.Settings;
        KeepTrust(s, mine);
        s.Ai = mine.Ai;
        s.AskBackend = mine.AskBackend;
        s.StartWithWindows = mine.StartWithWindows;
        s.SetupDone = mine.SetupDone;
        // folders of another PC
        s.TidyFolder = mine.TidyFolder;
        s.CaptureFolder = mine.CaptureFolder;
        s.ScannerRoots = mine.ScannerRoots;
        s.Updater ??= new UpdaterSettings();
        s.Updater.PreventAutoLaunch = mine.Updater.PreventAutoLaunch;
        s.Updater.AutoCloseNotice = mine.Updater.AutoCloseNotice;
        // A file from an older version is brought up to date first, so that its starter list does not arrive as missing programs.
        Upgrade.Run(imported, new HashSet<string>());
        imported.Notice = null;
        return imported;
    }

    /// <summary>Settings the page only shows. It changes them through their own messages, never by saving the whole configuration.</summary>
    public static void KeepTrust(Settings incoming, Settings current)
    {
        incoming.UpdateFeed = current.UpdateFeed;
        incoming.Packs = current.Packs;
        incoming.Modules = current.Modules;
        incoming.OnboardCliPath = current.OnboardCliPath;
        incoming.Ai ??= new AiSettings();
        incoming.Ai.Providers = current.Ai?.Providers ?? new();
    }
}
