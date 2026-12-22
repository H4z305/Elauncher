using System;
using System.Collections.Generic;
using System.Linq;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Scanner;
using EmilyLauncher.Modules.Updater;
using Xunit;

namespace EmilyLauncher.Tests;

public sealed class RestartGuardTests
{
    [Fact]
    public void GuardLifecycle_BlocksDuringUpdateAndPostWindow_ReleasesOnUserApprove()
    {
        var guard = new RestartGuardState();
        var t0 = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

        Assert.False(guard.ShouldBlockOsShutdown(t0));

        guard.BeginUpdateBatch(preventAutoRestart: true, nowUtc: t0);
        Assert.True(guard.ShouldBlockOsShutdown(t0));

        var blockedSnap = guard.RecordBlockedAttempt("EAappInstaller.exe", t0.AddSeconds(10));
        Assert.Equal(1, blockedSnap.BlockedCount);
        Assert.True(guard.ShouldBlockOsShutdown(t0.AddSeconds(10)));

        var endSnap = guard.EndUpdateBatch(holdAfterUpdate: true, nowUtc: t0.AddSeconds(30));
        Assert.False(endSnap.IsUpdating);
        Assert.True(endSnap.PromptOpen);
        Assert.True(endSnap.ShieldActive);
        Assert.True(guard.ShouldBlockOsShutdown(t0.AddSeconds(31)));

        var laterSnap = guard.ChooseLater(nowUtc: t0.AddSeconds(40), postShieldDuration: TimeSpan.FromMinutes(2));
        Assert.False(laterSnap.PromptOpen);
        Assert.True(guard.ShouldBlockOsShutdown(t0.AddSeconds(100)));
        Assert.False(guard.ShouldBlockOsShutdown(t0.AddMinutes(3)));

        // Re-arm and verify user's explicit restart approval immediately unblocks Windows shutdown.
        guard.EndUpdateBatch(holdAfterUpdate: true, nowUtc: t0.AddMinutes(5));
        Assert.True(guard.ShouldBlockOsShutdown(t0.AddMinutes(5)));
        var approved = guard.MarkRestartApproved(nowUtc: t0.AddMinutes(5), delaySeconds: 10);
        Assert.True(approved.RestartScheduled);
        Assert.False(guard.ShouldBlockOsShutdown(t0.AddMinutes(5).AddSeconds(1)));

        var cancelled = guard.CancelScheduledRestart(t0.AddMinutes(5).AddSeconds(2));
        Assert.False(cancelled.RestartScheduled);
    }

    [Fact]
    public void GuardLifecycle_DisabledDoesNotBlock()
    {
        var guard = new RestartGuardState();
        var t0 = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

        guard.BeginUpdateBatch(preventAutoRestart: false, nowUtc: t0);
        Assert.False(guard.ShouldBlockOsShutdown(t0));

        guard.EndUpdateBatch(holdAfterUpdate: true, nowUtc: t0.AddSeconds(5));
        Assert.False(guard.ShouldBlockOsShutdown(t0.AddSeconds(6)));
    }

    [Fact]
    public void UpdaterExec_DetectsRebootProneInstallersAndElevatedExitCodes()
    {
        Assert.True(UpdaterExec.IsLikelyReboot("ElectronicArts.EADesktop", "EA app"));
        Assert.True(UpdaterExec.IsLikelyReboot("Nvidia.PhysX", "NVIDIA PhysX"));

        var lines = new[]
        {
            "[REBOOT_REQUIRED:ElectronicArts.EADesktop:1641] ElectronicArts.EADesktop requested a restart.",
            "[ITEM:ElectronicArts.EADesktop:1641]",
            "[ITEM:7zip.7zip:0]",
            "[ITEM:Foo.Bar:5]",
        };
        var batchRes = new ElevationResult(false, false, 1, "One package failed.", "job1");

        var ea = UpdaterExec.ParseElevatedItemOutcome(lines, "ElectronicArts.EADesktop", batchRes);
        Assert.True(ea.Ok);
        Assert.True(ea.RebootRequired);

        var sevenZip = UpdaterExec.ParseElevatedItemOutcome(lines, "7zip.7zip", batchRes);
        Assert.True(sevenZip.Ok);
        Assert.False(sevenZip.RebootRequired);

        var failed = UpdaterExec.ParseElevatedItemOutcome(lines, "Foo.Bar", batchRes);
        Assert.False(failed.Ok);
        Assert.False(failed.RebootRequired);
    }

    [Fact]
    public void Blocklist_DefaultsToOneDriveAndPython_AndFlagsDevRuntimes()
    {
        var cfg = new Config();
        Assert.Contains("onedrive", cfg.Settings.Updater.Blocklist, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("python", cfg.Settings.Updater.Blocklist, StringComparer.OrdinalIgnoreCase);

        var items = new[]
        {
            new UpdateItem("winget", "Microsoft.OneDrive", "Microsoft OneDrive", "26.1", "26.2", "machine", false, Array.Empty<string>(), ""),
            new UpdateItem("choco", "onedrive", "onedrive", "26.1", "26.2", "machine", true, Array.Empty<string>(), ""),
            new UpdateItem("winget", "Git.Git", "Git", "2.54", "2.56", "machine", false, Array.Empty<string>(), ""),
            new UpdateItem("uv", "uv-tool", "uv-tool", "0.1", "0.2", "user", false, Array.Empty<string>(), ""),
            new UpdateItem("winget", "Python.Python.3.10", "Python 3.10.6 (64-bit)", "3.10.6", "3.10.11", "machine", false, Array.Empty<string>(), ""),
            new UpdateItem("winget", "OpenJS.NodeJS.24", "Node.js", "24.14", "24.22", "machine", true, Array.Empty<string>(), ""),
        };

        var flagged = SetupUpdater.ApplySettingsFlags(items, cfg);
        Assert.True(flagged[0].Blocklisted && flagged[0].Excluded);
        Assert.True(flagged[1].Blocklisted && flagged[1].Excluded);
        Assert.False(flagged[2].Blocklisted || flagged[2].Excluded);
        Assert.False(flagged[3].Blocklisted || flagged[3].Excluded);
        Assert.True(flagged[4].Blocklisted && flagged[4].Excluded);
        Assert.Contains("dev-runtime", flagged[4].Flags);
        Assert.Contains("dev-runtime", flagged[5].Flags);

        // Short 2-char token rule should only match token boundaries ("uv"), not substrings.
        Assert.True(SetupUpdater.MatchesBlockRule(items[3], "uv"));
        Assert.False(SetupUpdater.MatchesBlockRule(items[2], "it"));
    }

    [Fact]
    public void ParseProgressLine_ParsesWinGetBytesPercentagesAndStages()
    {
        Assert.Null(UpdaterExec.ParseProgressLine("   \x1b[36m-\x1b[0m  "));
        Assert.Null(UpdaterExec.ParseProgressLine("   ███████████░░░░░░  "));

        var byteProg = UpdaterExec.ParseProgressLine("   ████████████░░░░░░  12.5 MB / 50.0 MB");
        Assert.NotNull(byteProg);
        Assert.Equal(25, byteProg!.Percent);
        Assert.Equal("downloading", byteProg.Stage);
        Assert.True(byteProg.IsTransientBar);

        var gbProg = UpdaterExec.ParseProgressLine("512 MB / 1.0 GB");
        Assert.NotNull(gbProg);
        Assert.Equal(50, gbProg!.Percent);

        var pctProg = UpdaterExec.ParseProgressLine("Downloading 68 %");
        Assert.NotNull(pctProg);
        Assert.Equal(68, pctProg!.Percent);

        var instStage = UpdaterExec.ParseProgressLine("Starting package install...");
        Assert.NotNull(instStage);
        Assert.Equal("installing", instStage!.Stage);
        Assert.False(instStage.IsTransientBar);

        Assert.Contains("Interactive", UpdaterExec.FormatFailureHint("winget", "Blizzard.BattleNet", -1978335189));
        Assert.Contains("Retry Admin", UpdaterExec.FormatFailureHint("choco", "Everything", 5));
    }

    [Fact]
    public void CleanUninstaller_ParsesCommandsAndProtectsSystemPaths()
    {
        var (exe1, args1) = CleanUninstaller.ParseCommandLine("\"C:\\Program Files\\Sample App\\uninstall.exe\" /S /norestart");
        Assert.Equal("C:\\Program Files\\Sample App\\uninstall.exe", exe1);
        Assert.Equal("/S /norestart", args1);

        var (exe2, args2) = CleanUninstaller.ParseCommandLine("C:\\Program Files\\Demo\\unins000.exe /SILENT");
        Assert.Equal("C:\\Program Files\\Demo\\unins000.exe", exe2);
        Assert.Equal("/SILENT", args2);

        Assert.True(CleanUninstaller.IsProtectedPath(@"C:\"));
        Assert.True(CleanUninstaller.IsProtectedPath(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)));
        Assert.True(CleanUninstaller.IsProtectedPath(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)));
        Assert.True(CleanUninstaller.IsProtectedPath(Environment.GetFolderPath(Environment.SpecialFolder.Windows)));
        Assert.False(CleanUninstaller.IsProtectedPath(@"C:\Program Files\SampleVendor\SampleApp"));
    }

    [Fact]
    public void Blocklist_MicrosoftRuleBlocksMicrosoftAppsButKeepsWindowsDefenderUpdates()
    {
        var wsl = new UpdateItem("winget", "Microsoft.WSL", "Windows Subsystem for Linux", "2.6", "3.0", "machine", false, Array.Empty<string>(), "");
        var edge = new UpdateItem("winget", "Microsoft.Edge", "Microsoft Edge", "130", "131", "machine", true, Array.Empty<string>(), "");
        var defender = new UpdateItem("windows-update", "KB2267602", "Security Intelligence Update for Microsoft Defender Antivirus", "pending", "KB2267602", "machine", false, Array.Empty<string>(), "");

        Assert.True(SetupUpdater.MatchesBlockRule(wsl, "microsoft"));
        Assert.True(SetupUpdater.MatchesBlockRule(edge, "microsoft"));
        Assert.False(SetupUpdater.MatchesBlockRule(defender, "microsoft"));
        Assert.True(SetupUpdater.MatchesBlockRule(defender, "KB2267602"));
    }

    [Fact]
    public void PreventAutoLaunch_DefaultTrue_ProtectsCriticalAndHostProcesses()
    {
        var cfg = new Config();
        Assert.True(cfg.Settings.Updater.PreventAutoLaunch);

        // Protected: Session 0 services, system paths, launcher itself, terminals, Orca, browsers
        Assert.False(SetupUpdater.ShouldCloseAutoLaunchedProcess("Plex Tuner Service", @"C:\Program Files\Plex\Plex Media Server\Plex Tuner Service.exe", 0));
        Assert.False(SetupUpdater.ShouldCloseAutoLaunchedProcess("Elauncher", @"C:\Apps\Elauncher.exe", 1));
        Assert.False(SetupUpdater.ShouldCloseAutoLaunchedProcess("Orca", @"C:\Users\u\AppData\Local\Programs\orca\Orca.exe", 1));
        Assert.False(SetupUpdater.ShouldCloseAutoLaunchedProcess("brave", @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe", 1));
        Assert.False(SetupUpdater.ShouldCloseAutoLaunchedProcess("svchost", @"C:\Windows\System32\svchost.exe", 1));

        // Closes updater-spawned session UI / tray helpers
        Assert.True(SetupUpdater.ShouldCloseAutoLaunchedProcess("PowerToys.QuickAccess", @"C:\Users\u\AppData\Local\PowerToys\WinUI3Apps\PowerToys.QuickAccess.exe", 1));
        Assert.True(SetupUpdater.ShouldCloseAutoLaunchedProcess("PDFMonitor", @"C:\Program Files\PDFgear\PDFMonitor.exe", 1));
        Assert.True(SetupUpdater.ShouldCloseAutoLaunchedProcess("Plex Media Server", @"C:\Program Files\Plex\Plex Media Server\Plex Media Server.exe", 1));
        Assert.True(SetupUpdater.ShouldCloseAutoLaunchedProcess("Tautulli", "", 1));
    }
}
