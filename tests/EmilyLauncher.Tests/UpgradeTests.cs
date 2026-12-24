using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmilyLauncher.Core;
using Xunit;

namespace EmilyLauncher.Tests;

/// <summary>Catalogs as 1.3, 2.0.7 and 2.1.1 wrote them (tests/fixtures), opened by this version.</summary>
public sealed class UpgradeTests : IDisposable
{
    private static readonly HashSet<string> NoPacks = new();
    private readonly string _data = Directory.CreateTempSubdirectory("el-upgrade-").FullName;
    private readonly string? _before = Environment.GetEnvironmentVariable("ELAUNCHER_DATA");
    private readonly Func<string, bool> _paths = PcEdge.PathThere, _drives = PcEdge.DriveThere;
    private readonly HashSet<string> _onThisPc = new(StringComparer.OrdinalIgnoreCase);

    public UpgradeTests()
    {
        Environment.SetEnvironmentVariable("ELAUNCHER_DATA", _data);
        PcEdge.PathThere = _onThisPc.Contains;
        PcEdge.DriveThere = root => root.StartsWith("C:", StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        (PcEdge.PathThere, PcEdge.DriveThere) = (_paths, _drives);
        Environment.SetEnvironmentVariable("ELAUNCHER_DATA", _before);
        Directory.Delete(_data, true);
    }

    private Config Open(string version)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(dir!.FullName, "tests", "fixtures"))) dir = dir.Parent;
        File.Copy(Path.Combine(dir.FullName, "tests", "fixtures", $"config-{version}.json"), Store.ConfigPath, true);
        return Store.Load();
    }

    [Theory]
    [InlineData("1.3")]
    [InlineData("2.0.7")]
    [InlineData("2.1.1")]
    public void ProgramsThatWereNeverHere_Go_AndEverythingOfTheUserStays(string version)
    {
        _onThisPc.Add(@"C:\Program Files\Everything\Everything.exe");
        var c = Open(version);
        var all = c.Apps.Select(a => a.Id).ToList();
        Assert.True(Upgrade.Run(c, NoPacks));

        var removed = c.Notice!.Removed.Select(r => r.App.Id).Order().ToList();
        var expected = new List<string> { "7-zip", "ai-stack", "bitwarden", "comfyui", "crystaldiskinfo", "lm-studio", "notepad", "obsidian", "ollama", "powertoys", "sharex", "system-informer", "upscayl" };
        if (version == "1.3") expected.Add("vs-code");   // the others have it in a saved layout
        Assert.Equal(expected.Order(), removed);

        foreach (var kept in new[] { "everything", "gimp", "wiztree", "audacity", "obs-studio", "downloads", "documents", "streaming", "my-tool", "garden-planner", "steam", "spotify" })
            Assert.Contains(c.Apps, a => a.Id == kept);
        // Starter profiles no longer point at what is gone.
        Assert.DoesNotContain(c.Settings.Profiles, p => p.Start == "ai-stack" || p.Pins.Any(id => removed.Contains(id)));

        // Only once, and never again after the user undid it.
        Assert.False(Upgrade.Run(c, NoPacks));
        Assert.Equal(removed.Count, Upgrade.UndoRemoval(c));
        Assert.Equal(all, c.Apps.Select(a => a.Id));
        Assert.Contains("obsidian", c.Settings.Profiles.Single(p => p.Id == "study").Pins);
        Assert.Equal("ai-stack", c.Settings.Profiles.Single(p => p.Id == "work").Start);
        Assert.True(Store.Save(c));
        Assert.False(Upgrade.Run(Store.Load(), NoPacks));
    }

    [Fact]
    public void TheAiGroupStays_WhenOneOfItsPartsIsHere_AndSoDoWhatItStarts()
    {
        _onThisPc.Add(Environment.ExpandEnvironmentVariables(@"%LOCALAPPDATA%\Programs\Ollama\ollama app.exe"));
        var c = Open("2.1.1");
        Upgrade.Run(c, NoPacks);
        foreach (var id in new[] { "ai-stack", "ollama", "comfyui" }) Assert.Contains(c.Apps, a => a.Id == id);
    }

    [Fact]
    public void EntriesOfAPack_AreNotTouched()
    {
        var c = Open("2.1.1");
        c.Apps.Single(a => a.Id == "sharex").Pack = "studio";                     // approved with 2.2.0
        Upgrade.Run(c, new HashSet<string> { "Bitwarden", "Krita" });             // approved before: only the pack file knows
        foreach (var id in new[] { "sharex", "bitwarden" }) Assert.Contains(c.Apps, a => a.Id == id);
        Assert.Equal("Productivity", c.Apps.Single(a => a.Id == "bitwarden").Cat);
        Assert.Equal("Content", c.Apps.Single(a => a.Id == "krita").Cat);
    }

    [Fact]
    public void WhenAPackCannotBeRead_NothingIsRemoved()
    {
        var c = Open("2.1.1");
        int before = c.Apps.Count;
        Upgrade.Run(c, new HashSet<string>(), allPacksRead: false);
        Assert.Equal(before, c.Apps.Count);
        Assert.Equal(Upgrade.Rev, c.UpgradeRev);
    }

    [Fact]
    public void AProgramOnADriveThatIsNotConnected_IsNotMissing()
    {
        var onD = new AppEntry { Kind = "app", Path = @"D:\Apps\x.exe" };
        Assert.False(Catalog.Exists(onD));
        Assert.True(Catalog.IsOffline(onD));
        Assert.False(Catalog.IsOffline(new AppEntry { Kind = "app", Path = @"C:\Apps\x.exe" }));
        Assert.False(Catalog.IsOffline(new AppEntry { Kind = "app", Path = "notepad.exe" }));
        Assert.False(Catalog.IsOffline(new AppEntry { Kind = "url", Path = "https://example.com" }));
    }

    [Theory]
    [InlineData("1.3")]
    [InlineData("2.0.7")]
    [InlineData("2.1.1")]
    public void OldCategories_BecomeTheNewOnes_WhereTheScanPutThem(string version)
    {
        _onThisPc.Add(@"C:\Program Files\Everything\Everything.exe");
        var c = Open(version);
        Upgrade.Run(c, NoPacks);
        string Cat(string id) => c.Apps.Single(a => a.Id == id).Cat;
        Assert.Equal("Media", Cat("spotify"));
        Assert.Equal("Creative", Cat("krita"));
        Assert.Equal("Files and cloud", Cat("winrar"));
        Assert.Equal("Communication", Cat("discord"));
        Assert.Equal("Command line tools", Cat("git"));
        Assert.Equal("Browsers", Cat("microsoft-edge"));
        Assert.Equal("Files and cloud", Cat("everything"));
        Assert.Equal("Other", Cat("tidebook"));
        Assert.Equal("Games", Cat("hades-ii"));
        // What the user decided stays, also under an old name.
        Assert.Equal("Productivity", Cat("steam"));
        Assert.Equal("Dev", Cat("garden-planner"));
        Assert.Equal("School", Cat("my-tool"));

        var s = c.Settings;
        Assert.Equal("rose", s.CatColors["Media"]);
        Assert.Equal("rose", s.CatColors["Creative"]);
        Assert.Equal("lime", s.CatColors["Dev"]);
        Assert.Equal("lime", s.CatColors["Command line tools"]);
        Assert.Equal("teal", s.CatColors["School"]);
        Assert.False(s.CatColors.ContainsKey("Content"));
        if (version != "1.3")
        {
            Assert.Equal(["School", "Dev", "Development", "Files and cloud", "Command line tools", "Media", "Creative", "Communication", "Folders", "Workspaces"], s.Rail.CategoryOrder);
            // "Files and cloud" also holds what was in "Dev", which was not hidden.
            Assert.DoesNotContain("Files and cloud", s.Rail.HiddenCategories);
        }
        var hides = s.Profiles.Single(p => p.Id == "gaming").HideCats;
        Assert.Contains("Productivity", hides);   // Steam is still in it
        Assert.Contains("Dev", hides);
        Assert.Contains("Command line tools", hides);
    }

    [Theory]
    [InlineData("1.3", null, 1.25, true)]
    [InlineData("2.0.7", null, 1.25, true)]
    [InlineData("2.1.1", 1.1, 1.1, false)]      // the user's own size stays
    [InlineData("2.1.1", 1.25, 1.25, false)]
    public void TheOldSize_GrowsOnce(string version, double? own, double expected, bool told)
    {
        var c = Open(version);
        if (own is { } o) c.Settings.Theme.Scale = o;
        int w = c.Settings.W;
        Upgrade.Run(c, NoPacks);
        Assert.Equal(expected, c.Settings.Theme.Scale);
        Assert.Equal(told, c.Notice!.Resized);
        Assert.Equal(told ? (int)(w * 1.25) : w, c.Settings.W);
        c.Settings.Theme.Scale = 1.0;            // chosen after the upgrade
        Upgrade.Run(c, NoPacks);
        Assert.Equal(1.0, c.Settings.Theme.Scale);
    }

    [Fact]
    public void ANewCatalog_AssumesNoProgram_AndHasNothingToUpgrade()
    {
        PcEdge.PathThere = _paths;
        var c = Store.Load();
        Assert.Empty(c.Apps);
        Upgrade.Run(c, NoPacks);
        Assert.Null(c.Notice);
        Assert.Equal(1.25, c.Settings.Theme.Scale);
        var start = Starter.Entries();
        Assert.NotEmpty(start);
        Assert.All(start, a => Assert.True(a.Kind == "folder" && Catalog.Exists(a), a.Path));
    }

    [Fact]
    public void Documents_FollowTheRealFolder_WhenWindowsMovedIt()
    {
        var folder = PcEdge.Folder;
        var moved = Directory.CreateDirectory(Path.Combine(_data, "OneDrive", "Documents")).FullName;
        try
        {
            PcEdge.PathThere = _paths;
            PcEdge.Folder = f => f == Environment.SpecialFolder.MyDocuments ? moved : folder(f);
            var c = Open("2.1.1");
            var docs = c.Apps.Single(a => a.Id == "documents");
            docs.Path = @"C:\no such folder\Documents";
            Assert.True(Starter.FollowMovedFolders(c));
            Assert.Equal(moved, docs.Path);
        }
        finally { PcEdge.Folder = folder; }
    }

    [Fact]
    public void TheFileIsKeptAsItWas_AndIsNotOneOfTheDailyBackups()
    {
        Open("2.1.1");
        var before = File.ReadAllText(Store.ConfigPath);
        Assert.True(Store.BackupBefore("2.2.0"));
        var copy = Path.Combine(Store.BackupDir, "before-2.2.0.json");
        Assert.Equal(before, File.ReadAllText(copy));
        File.WriteAllText(Store.ConfigPath, "{}");
        Assert.True(Store.BackupBefore("2.2.0"));      // a second start does not replace it
        Assert.Equal(before, File.ReadAllText(copy));
        Assert.Empty(Directory.GetFiles(Store.BackupDir, "config-*.json"));
    }

    [Fact]
    public void ACatalogFromAnOlderVersion_IsBroughtUpToDate_WhenItIsImported()
    {
        var c = CatalogImport.ForThisPc(Open("2.1.1"), new Config());
        Assert.DoesNotContain(c.Apps, a => a.Id == "ollama");
        Assert.Null(c.Notice);
    }
}
