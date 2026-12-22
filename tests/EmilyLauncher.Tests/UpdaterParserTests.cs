using System.Linq;
using EmilyLauncher.Modules.Updater.Sources;
using Xunit;

namespace EmilyLauncher.Tests;

public sealed class UpdaterParserTests
{
    [Fact]
    public void WingetUpgrade_ParsesStandardAndLocalizedFixtures_SkipsSummaryLine()
    {
        const string fixture =
            "   - \r   \\ \rName                                    Id                                Version               Available             Source\n" +
            "-------------------------------------------------------------------------------------------------------------------------------------\n" +
            "7-Zip 25.01 (x64)                       7zip.7zip                         25.01                 26.06                 winget\n" +
            "AnyDesk                                 AnyDesk.AnyDesk                   ad 9.7.3              9.8.6                 winget\n" +
            "Python Launcher                         Python.Launcher                   < 3.14.7              3.15.3                winget\n" +
            "Roblox Player                           Roblox.Roblox                     Unknown               0.747                 winget\n" +
            "Microsoft Visual C++ v14 Redistributable Microsoft.VCRedist.2015+.x64     14.51.36247.0         14.52.37029.0         winget\n" +
            "82 upgrades available.\n";

        var items = WingetSource.ParseUpgradeOutput(fixture);

        Assert.Equal(5, items.Count);
        var sevenZip = items.First(i => i.Id == "7zip.7zip");
        Assert.Equal("25.01", sevenZip.Current);
        Assert.Equal("26.06", sevenZip.Available);
        Assert.Contains("major", sevenZip.Flags);

        var anyDesk = items.First(i => i.Id == "AnyDesk.AnyDesk");
        Assert.Equal("ad 9.7.3", anyDesk.Current);
        Assert.Equal("9.8.6", anyDesk.Available);

        var pyLaunch = items.First(i => i.Id == "Python.Launcher");
        Assert.Equal("< 3.14.7", pyLaunch.Current);
        Assert.Equal("3.15.3", pyLaunch.Available);

        var vc = items.First(i => i.Id == "Microsoft.VCRedist.2015+.x64");
        Assert.Contains("reboot-likely", vc.Flags);
    }

    [Fact]
    public void ChocoOutdated_ParsesPipeDelimitedAndSkipsPinned()
    {
        const string fixture =
            "7zip|25.1.0|26.6.0|false\n" +
            "Everything|1.4.11030|1.4.11032|false\n" +
            "pinnedpkg|1.0.0|2.0.0|true\n";

        var items = ChocoSource.ParseOutdated(fixture);

        Assert.Equal(2, items.Count);
        Assert.All(items, i => Assert.True(i.NeedsAdmin));
        Assert.Equal("7zip", items[0].Id);
        Assert.Equal("25.1.0", items[0].Current);
        Assert.Equal("26.6.0", items[0].Available);
        Assert.Contains("major", items[0].Flags);
        Assert.DoesNotContain(items, i => i.Id == "pinnedpkg");
    }

    [Fact]
    public void NpmOutdated_ParsesGlobalJson()
    {
        const string fixture = """
        {
          "@google/gemini-cli": {
            "current": "0.67.0",
            "wanted": "0.74.1",
            "latest": "0.74.1",
            "dependent": "global"
          },
          "pnpm": {
            "current": "11.7.0",
            "wanted": "12.30.1",
            "latest": "12.30.1",
            "dependent": "global"
          }
        }
        """;

        var items = NpmSource.ParseOutdatedJson(fixture);

        Assert.Equal(2, items.Count);
        var pnpm = items.First(i => i.Id == "pnpm");
        Assert.Equal("11.7.0", pnpm.Current);
        Assert.Equal("12.30.1", pnpm.Available);
        Assert.Contains("major", pnpm.Flags);
    }

    [Fact]
    public void RustupCheck_ParsesAvailableUpdatesOnly()
    {
        const string fixture =
            "stable-x86_64-pc-windows-msvc - Update available : 1.99.0 (abc) -> 1.100.1 (def)\n" +
            "nightly-x86_64-pc-windows-msvc - up to date : 1.102.0-nightly\n" +
            "rustup - Update available : 1.29.0 -> 1.29.4\n";

        var items = RustupSource.ParseCheckOutput(fixture);

        Assert.Equal(2, items.Count);
        Assert.Equal("stable-x86_64-pc-windows-msvc", items[0].Id);
        Assert.Equal("1.99.0", items[0].Current);
        Assert.Equal("1.100.1", items[0].Available);
        Assert.Equal("rustup", items[1].Id);
    }

    [Fact]
    public void UvOutdated_ParsesHostFormat()
    {
        const string fixture =
            "aliens-eye v2.7.0 [latest: 2.13.1]\n" +
            "- aliens_eye\n" +
            "huggingface-hub v1.5.0 [latest: 2.8.0]\n" +
            "- hf\n" +
            "- tiny-agents\n";

        var items = UvSource.ParseOutdated(fixture);

        Assert.Equal(2, items.Count);
        Assert.Equal("aliens-eye", items[0].Id);
        Assert.Equal("2.7.0", items[0].Current);
        Assert.Equal("2.13.1", items[0].Available);
        Assert.Equal("huggingface-hub", items[1].Id);
        Assert.Contains("major", items[1].Flags);
    }

    [Fact]
    public void PnpmPipScoopCargo_ParseCleanly()
    {
        Assert.Empty(PnpmSource.ParseOutdatedJson("[ERROR] The configured global bin directory is not in PATH"));
        Assert.Single(PipSource.ParseOutdatedJson("[{\"name\":\"ruff\",\"version\":\"0.8.0\",\"latest_version\":\"0.9.1\"}]"));
        Assert.Single(CargoSource.ParseListOutput("Package       Installed   Latest   Needs update\nripgrep       v14.1.0     v14.1.1  Yes\nfd-find       v10.2.0     v10.2.0  No\n"));
        Assert.Single(ScoopSource.ParseStatus("Name     Installed Version Latest Version Missing Dependencies Info\n----     ----------------- -------------- -------------------- ----\ngit      2.46.0            2.47.0\n"));
    }

    [Fact]
    public void Updater_ParseFeedJson_SupportsStandardAndGitHubReleasesSchemas()
    {
        const string stdJson = """
        {
          "version": "2.0.2",
          "url": "Elauncher-Setup-2.0.2.exe",
          "sha256": "ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789",
          "notes": "Release notes"
        }
        """;
        var (stdInfo, stdErr) = Updater.ParseFeedJson(stdJson, "https://github.com/H4z305/Elauncher/releases/latest/download/latest.json");
        Assert.Equal("", stdErr);
        Assert.NotNull(stdInfo);
        Assert.Equal("2.0.2", stdInfo!.Version);
        Assert.Equal("https://github.com/H4z305/Elauncher/releases/latest/download/Elauncher-Setup-2.0.2.exe", stdInfo.Url);

        const string ghApiJson = """
        {
          "tag_name": "v2.0.3",
          "body": "GitHub API changelog",
          "assets": [
            {
              "name": "latest.json",
              "browser_download_url": "https://github.com/H4z305/Elauncher/releases/download/v2.0.3/latest.json"
            },
            {
              "name": "Elauncher-Setup-2.0.3.exe",
              "browser_download_url": "https://github.com/H4z305/Elauncher/releases/download/v2.0.3/Elauncher-Setup-2.0.3.exe",
              "digest": "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"
            }
          ]
        }
        """;
        var (ghInfo, ghErr) = Updater.ParseFeedJson(ghApiJson, Updater.GitHubLatestApiUrl);
        Assert.Equal("", ghErr);
        Assert.NotNull(ghInfo);
        Assert.Equal("2.0.3", ghInfo!.Version);
        Assert.Equal("https://github.com/H4z305/Elauncher/releases/download/v2.0.3/Elauncher-Setup-2.0.3.exe", ghInfo.Url);
        Assert.Equal("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", ghInfo.Sha256);
    }

    [Fact]
    public void Updater_ResolveFeed_RespectsPrecedence()
    {
        var prev = System.Environment.GetEnvironmentVariable("EMILY_LAUNCHER_FEED");
        try
        {
            System.Environment.SetEnvironmentVariable("EMILY_LAUNCHER_FEED", "https://example.com/custom.json");
            Assert.Equal("https://custom.local/feed.json", Updater.ResolveFeed("https://custom.local/feed.json"));
            Assert.Equal("https://example.com/custom.json", Updater.ResolveFeed(""));

            System.Environment.SetEnvironmentVariable("EMILY_LAUNCHER_FEED", null);
            var fallback = Updater.ResolveFeed("");
            Assert.True(
                fallback.EndsWith("latest.json", System.StringComparison.OrdinalIgnoreCase),
                $"Expected latest.json feed fallback, got {fallback}");
        }
        finally
        {
            System.Environment.SetEnvironmentVariable("EMILY_LAUNCHER_FEED", prev);
        }
    }

    [Fact]
    public void SetupUpdater_IsBackgroundCheckDue_HandlesManualDailyAndWeeklyCadences()
    {
        var now = new System.DateTimeOffset(2026, 12, 22, 12, 0, 0, System.TimeSpan.Zero);

        Assert.False(EmilyLauncher.Modules.Updater.SetupUpdater.IsBackgroundCheckDue(
            new UpdaterSettings { Cadence = "manual", LastCheckUtc = "" }, now));

        Assert.True(EmilyLauncher.Modules.Updater.SetupUpdater.IsBackgroundCheckDue(
            new UpdaterSettings { Cadence = "daily", LastCheckUtc = "" }, now));
        Assert.False(EmilyLauncher.Modules.Updater.SetupUpdater.IsBackgroundCheckDue(
            new UpdaterSettings { Cadence = "daily", LastCheckUtc = now.AddHours(-12).ToString("O") }, now));
        Assert.True(EmilyLauncher.Modules.Updater.SetupUpdater.IsBackgroundCheckDue(
            new UpdaterSettings { Cadence = "daily", LastCheckUtc = now.AddHours(-25).ToString("O") }, now));

        Assert.False(EmilyLauncher.Modules.Updater.SetupUpdater.IsBackgroundCheckDue(
            new UpdaterSettings { Cadence = "weekly", LastCheckUtc = now.AddDays(-3).ToString("O") }, now));
        Assert.True(EmilyLauncher.Modules.Updater.SetupUpdater.IsBackgroundCheckDue(
            new UpdaterSettings { Cadence = "weekly", LastCheckUtc = now.AddDays(-8).ToString("O") }, now));
    }
}
