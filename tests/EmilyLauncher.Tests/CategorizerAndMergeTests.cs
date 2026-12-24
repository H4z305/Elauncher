using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Scanner;
using EmilyLauncher.Modules.Scanner.Sources;
using Xunit;

namespace EmilyLauncher.Tests;

public sealed class CategorizerAndMergeTests
{
    [Theory]
    [InlineData("Ollama", @"C:\Users\u\AppData\Local\Programs\Ollama\ollama app.exe", "app", "AI")]
    [InlineData("DaVinci Resolve", @"C:\Program Files\Blackmagic Design\DaVinci Resolve\Resolve.exe", "app", "Creative")]
    [InlineData("Topgrade", @"C:\Tools\topgrade.exe", "cli", "Command line tools")]
    [InlineData("Krokiet", @"C:\Tools\krokiet.exe", "cli", "Command line tools")]
    [InlineData("Alacritty", @"C:\Program Files\Alacritty\alacritty.exe", "app", "Development")]
    [InlineData("Zed", @"C:\Users\u\AppData\Local\Programs\Zed\bin\zed.exe", "cli", "Command line tools")]
    [InlineData("Yazi", @"C:\Tools\yazi.exe", "cli", "Command line tools")]
    [InlineData("AnyDesk", @"C:\Program Files (x86)\AnyDesk\AnyDesk.exe", "app", "Utilities")]
    [InlineData("Obsidian", @"C:\Users\u\AppData\Local\Programs\Obsidian\Obsidian.exe", "app", "Office and notes")]
    [InlineData("BlueStacks", @"C:\Program Files\BlueStacks_nxt\HD-Player.exe", "app", "Emulators")]
    [InlineData("Elden Ring", "steam://rungameid/1245620", "game", "Games")]
    [InlineData("Vortex", @"C:\Program Files\Black Tree Gaming Ltd\Vortex\Vortex.exe", "app", "Game tools")]
    [InlineData("Brave Browser", @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe", "app", "Browsers")]
    [InlineData("3uTools", @"C:\Program Files\3uTools9\3uTools.exe", "app", "Utilities")]
    [InlineData("Free Download Manager", @"C:\Program Files\Softdeluxe\Free Download Manager\fdm.exe", "app", "Files and cloud")]
    [InlineData("PDF24 Creator", @"C:\Program Files\PDF24\pdf24-Creator.exe", "app", "Office and notes")]
    [InlineData("shadPS4", @"E:\Emulators\shadPS4\shadPS4.exe", "app", "Emulators")]
    [InlineData("Microsoft Edge", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", "app", "Browsers")]
    [InlineData("Microsoft OneDrive", @"C:\Users\u\AppData\Local\Microsoft\OneDrive\OneDrive.exe", "app", "Files and cloud")]
    [InlineData("PowerToys", @"C:\Users\u\AppData\Local\PowerToys\PowerToys.exe", "app", "Utilities")]
    [InlineData("Notepad++", @"C:\Program Files\Notepad++\notepad++.exe", "app", "Development")]
    public void Categorize_AppliesSingleOwnerRules(string name, string exe, string kind, string expectedCat)
    {
        var cat = Categorizer.Categorize(name, exe, "", kind);
        Assert.Equal(expectedCat, cat);
    }

    [Fact]
    public void MicrosoftApps_AreStillRecognised_ForTheUpdatersMicrosoftRule()
    {
        Assert.True(Categorizer.IsMicrosoftApp("Calculator", @"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", "", "store", "Microsoft Corporation"));
        Assert.True(Categorizer.IsMicrosoftApp("XBOX", "", "", "store", null, null, @"Microsoft.GamingApp_8wekyb3d8bbwe!App"));
        Assert.True(Categorizer.IsMicrosoftApp("Photos", "", "", "app", null, @"ARP\Machine\X64\ODPhotosOneDriveSetup.exe"));
        Assert.False(Categorizer.IsMicrosoftApp("Obsidian", @"C:\Apps\Obsidian.exe", "", "app"));
    }

    [Fact]
    public void Categorize_RespectsPackRulesFirst()
    {
        var packRules = new List<(PackCategoryRule, Dictionary<string, string>)>
        {
            (new PackCategoryRule { PathContains = "${root}\\custom\\", Cat = "CustomSuite", Class = "pack" },
             new Dictionary<string, string> { ["root"] = @"C:\Apps" })
        };

        var cat = Categorizer.Categorize("MyTool", @"C:\Apps\custom\mytool.exe", "", "app", null, packRules);
        Assert.Equal("CustomSuite", cat);

        var deskItem = new DeskItem { Name = "MyTool", Target = @"C:\Apps\custom\mytool.exe" };
        Categorizer.ClassifyDesktopItem(deskItem, packRules);
        Assert.Equal("pack", deskItem.Class);
        Assert.Equal("CustomSuite", deskItem.Cat);
    }

    [Fact]
    public void MergeAndCategorize_DeduplicatesExeAumidNamePublisherAndAttachesWingetId()
    {
        var records = new[]
        {
            // Same exe across StartMenu, Registry, and CLI
            new ProgramRecord("", "Alacritty", "", @"C:\Program Files\Alacritty\alacritty.exe", "", "app", ["startmenu"], null, null, "Apps", [], RecentStartMenu: true),
            new ProgramRecord("", "Alacritty 0.17.0", "Alacritty", @"C:\Program Files\Alacritty\alacritty.exe", "", "app", ["registry"], null, null, "Apps", []),
            new ProgramRecord("", "Alacritty", "", @"C:\Program Files\Alacritty\alacritty.exe", "", "cli", ["cli"], null, null, "Dev", ["rust"]),

            // Same AUMID across StartMenu (explorer.exe shell:AppsFolder\...) and Appx
            new ProgramRecord("", "Windows Terminal", "", @"C:\Windows\explorer.exe", @"shell:AppsFolder\Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", "store", ["startmenu"], null, @"Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", "Apps", []),
            new ProgramRecord("", "Terminal", "Microsoft Corporation", @"shell:AppsFolder\Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", "", "store", ["appx"], null, @"Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", "Apps", ["store"]),

            // Same Name + Publisher without exe
            new ProgramRecord("", "Custom Suite", "Acme Corp", "", "", "app", ["registry"], null, null, "Apps", []),
            new ProgramRecord("", "Custom Suite", "Acme Corp", "", "", "app", ["startmenu"], null, null, "Apps", []),

            // Winget records for enrichment
            new ProgramRecord("", "Alacritty", "", "", "", "app", ["winget"], "Alacritty.Alacritty", null, "Apps", []),
            new ProgramRecord("", "Windows Terminal", "", "", "", "store", ["winget"], "MSIX\\Microsoft.WindowsTerminal_1.21.0_x64__8wekyb3d8bbwe", "Microsoft.WindowsTerminal_8wekyb3d8bbwe", "Apps", []),
        };

        var cfg = new Config
        {
            Apps =
            [
                new AppEntry { Id = "alacritty", Name = "Alacritty", Kind = "app", Path = @"C:\Program Files\Alacritty\alacritty.exe" },
                new AppEntry { Id = "archived-wt", Name = "Windows Terminal", Kind = "app", Path = @"shell:AppsFolder\Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", Archived = true },
            ]
        };

        var merged = ProgramScanner.MergeAndCategorize(records, cfg);

        Assert.Equal(3, merged.Count);

        var alacritty = merged.Single(r => r.Name == "Alacritty");
        Assert.Equal(["startmenu", "registry", "cli", "winget"], alacritty.Sources);
        Assert.Equal("Alacritty.Alacritty", alacritty.WingetId);
        Assert.Equal("Alacritty", alacritty.Publisher);
        Assert.Equal("Development", alacritty.SuggestedCat);
        Assert.True(alacritty.InCatalog);
        Assert.True(alacritty.RecentStartMenu);

        var wt = merged.Single(r => r.Aumid == @"Microsoft.WindowsTerminal_8wekyb3d8bbwe!App");
        Assert.Contains("startmenu", wt.Sources);
        Assert.Contains("appx", wt.Sources);
        Assert.Equal("Windows Terminal", wt.Name);
        Assert.Equal("Microsoft Corporation", wt.Publisher);
        Assert.False(wt.InCatalog); // archived entry must not mark InCatalog

        var custom = merged.Single(r => r.Name == "Custom Suite");
        Assert.Equal(["registry", "startmenu"], custom.Sources);
    }

    [Fact]
    public void ReposSource_IsAllowedRoot_RejectsPrivateFoldersAndAcceptsDevFolder()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.False(ReposSource.IsAllowedRoot(home, out _));
        Assert.False(ReposSource.IsAllowedRoot(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), out _));
        Assert.False(ReposSource.IsAllowedRoot(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), out _));

        var devRoot = Path.Combine(Path.GetTempPath(), "el-dev-root-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(devRoot);
        try
        {
            Assert.True(ReposSource.IsAllowedRoot(devRoot, out var resolved));
            Assert.Equal(Path.GetFullPath(devRoot), resolved);
        }
        finally
        {
            try { Directory.Delete(devRoot, true); } catch { }
        }
    }
}
