using System;
using System.Collections.Generic;
using System.IO;
using EmilyLauncher.Core;
using Xunit;

namespace EmilyLauncher.Tests;

public sealed class RailSettingsTests
{
    [Fact]
    public void Store_SaveAndLoad_NormalizesRailSettingsWithoutTouchingLiveProfile()
    {
        var prev = Environment.GetEnvironmentVariable("EMILY_LAUNCHER_DATA");
        var temp = Path.Combine(Path.GetTempPath(), "el-rail-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        try
        {
            Environment.SetEnvironmentVariable("EMILY_LAUNCHER_DATA", temp);

            var cfg = new Config
            {
                Version = 2,
                Settings = new Settings
                {
                    SetupDone = true,
                    Rail = new RailSettings
                    {
                        Style = "chunky-buttons",
                        Width = 999,
                        ShowCounts = false,
                        Compact = true,
                        CategoriesCollapsed = true,
                        CategoryOrder = [" Dev ", "dev", "", "Local AI"],
                        HiddenCategories = ["Inbox", "inbox", "  "],
                        HiddenTabs = ["stale", "STALE", "actions"],
                    },
                },
            };

            Assert.True(Store.Save(cfg));
            var loaded = Store.Load();

            var rail = loaded.Settings.Rail;
            Assert.Equal("flat", rail.Style);
            Assert.Equal(260, rail.Width);
            Assert.False(rail.ShowCounts);
            Assert.True(rail.Compact);
            Assert.True(rail.CategoriesCollapsed);
            Assert.Equal(["Dev", "Local AI"], rail.CategoryOrder);
            Assert.Equal(["Inbox"], rail.HiddenCategories);
            Assert.Equal(["stale", "actions"], rail.HiddenTabs);

            loaded.Settings.Rail.Width = 40;
            loaded.Settings.Rail.Style = "pills";
            Assert.True(Store.Save(loaded));
            var clampedLow = Store.Load();
            Assert.Equal(156, clampedLow.Settings.Rail.Width);
            Assert.Equal("pills", clampedLow.Settings.Rail.Style);
        }
        finally
        {
            Environment.SetEnvironmentVariable("EMILY_LAUNCHER_DATA", prev);
            try { Directory.Delete(temp, true); } catch { }
        }
    }

    [Fact]
    public void ProfileBundle_RoundTripsRailSettingsAndSupportsLegacyPackagesWithoutRail()
    {
        var source = new Config
        {
            Settings = new Settings
            {
                Rail = new RailSettings
                {
                    Style = "minimal",
                    Width = 224,
                    ShowCounts = false,
                    Compact = true,
                    CategoriesCollapsed = true,
                    CategoryOrder = ["Local AI", "Dev", "Content"],
                    HiddenCategories = ["Inbox"],
                    HiddenTabs = ["stale", "archive"],
                },
            },
        };

        var json = ProfileBundle.ExportJson(source);
        var imported = new Config();
        ProfileBundle.ImportJson(imported, json);

        var r = imported.Settings.Rail;
        Assert.Equal("minimal", r.Style);
        Assert.Equal(224, r.Width);
        Assert.False(r.ShowCounts);
        Assert.True(r.Compact);
        Assert.True(r.CategoriesCollapsed);
        Assert.Equal(["Local AI", "Dev", "Content"], r.CategoryOrder);
        Assert.Equal(["Inbox"], r.HiddenCategories);
        Assert.Equal(["stale", "archive"], r.HiddenTabs);

        const string legacyJson = """{"schema":"elauncher.profile/1","general":{"language":"en","view":"grid","accent":"amber"}}""";
        var legacyTarget = new Config();
        ProfileBundle.ImportJson(legacyTarget, legacyJson);
        Assert.Equal("flat", legacyTarget.Settings.Rail.Style);
        Assert.Equal(196, legacyTarget.Settings.Rail.Width);
        Assert.True(legacyTarget.Settings.Rail.ShowCounts);
    }
}
