using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Scanner;
using Xunit;

namespace EmilyLauncher.Tests;

/// <summary>From whatever starts a program to the program file itself. None of these files could be run: they hold one letter.</summary>
public sealed class RealFileTests
{
    [Fact]
    public void UpdaterStubs_LeadToTheNewestVersion()
    {
        using var pc = new FakePc();
        var home = Path.Combine(pc.Local, "Discord");
        var update = pc.File_(home, "Update.exe");
        pc.File_(home, "app-1.0.9", "Discord.exe");
        var newest = pc.File_(home, "app-1.0.9021", "Discord.exe");
        Assert.Equal(newest, RealFile.Of(update, "--processStart Discord.exe"));
        Assert.Equal(newest, RealFile.Of(update, "--processStart \"Discord.exe\" --process-start-args \"--x\""));
        Assert.Equal("", RealFile.Of(update, "--processStart Gone.exe"));        // says so instead of naming Update.exe

        var slack = Path.Combine(pc.Local, "slack");
        pc.File_(slack, "Update.exe");
        var stub = pc.File_(slack, "slack.exe");
        var real = pc.File_(slack, "app-4.41.105", "slack.exe");
        Assert.Equal(real, RealFile.Of(stub));
        var velopack = pc.File_(pc.Local, "Velo", "current", "Velo.exe");
        Assert.Equal(velopack, RealFile.Of(pc.File_(pc.Local, "Velo", "Update.exe"), "--processStart Velo.exe"));
    }

    [Fact]
    public void Shims_LeadToTheProgram()
    {
        using var pc = new FakePc();
        // Scoop
        var rg = pc.File_(pc.Profile, "scoop", "apps", "ripgrep", "current", "rg.exe");
        var shim = pc.File_(pc.Profile, "scoop", "shims", "rg.exe");
        File.WriteAllText(Path.ChangeExtension(shim, ".shim"), $"path = \"{rg}\"\nargs = --x\n");
        Assert.Equal(rg, RealFile.Of(shim));
        // Chocolatey keeps the path as UTF-16 text inside the shim, at an even or odd place
        var tool = pc.File_(pc.ProgramData, "chocolatey", "lib", "ffmpeg", "tools", "ffmpeg.exe");
        var choco = pc.File_(pc.ProgramData, "chocolatey", "bin", "ffmpeg.exe");
        foreach (var pad in new[] { 6, 7 })
        {
            File.WriteAllBytes(choco, [.. new byte[pad], .. Encoding.Unicode.GetBytes(@"..\lib\ffmpeg\tools\ffmpeg.exe"), .. new byte[9]]);
            Assert.Equal(tool, RealFile.Of(choco));
        }
        // npm: a script, and a package that ships its own program
        var npm = Path.Combine(pc.Roaming, "npm");
        var js = pc.File_(npm, "node_modules", "tidy", "bin", "cli.js");
        File.WriteAllText(pc.File_(npm, "tidy.cmd"), """
            @ECHO off
            GOTO start
            :find_dp0
            SET dp0=%~dp0
            EXIT /b
            :start
            SETLOCAL
            CALL :find_dp0
            IF EXIST "%dp0%\node.exe" (
              SET "_prog=%dp0%\node.exe"
            ) ELSE (
              SET "_prog=node"
            )
            endLocal & goto #_undefined_# 2>NUL || title %COMSPEC% & "%_prog%"  "%dp0%\node_modules\tidy\bin\cli.js" %*
            """);
        Assert.Equal(js, RealFile.Of(Path.Combine(npm, "tidy.cmd")));
        var exe = pc.File_(npm, "node_modules", "@acme", "code", "bin", "acme.exe");
        File.WriteAllText(pc.File_(npm, "acme.cmd"), "@ECHO off\r\nSET dp0=%~dp0\r\n\"%dp0%\\node_modules\\@acme\\code\\bin\\acme.exe\"   %*\r\n");
        Assert.Equal(exe, RealFile.Of(Path.Combine(npm, "acme.cmd")));
    }

    [Fact]
    public void WrapperScripts_LeadToWhatTheyStart_OrStayThemselves()
    {
        using var pc = new FakePc();
        var real = pc.File_(pc.Root, "Comfy UI", "run.exe");
        var bat = pc.File_(pc.Root, "start.bat");
        File.WriteAllText(bat, "@echo off\r\nrem \"C:\\Windows\\notepad.exe\"\r\ncd /d \"%~dp0\"\r\nstart \"\" \"%~dp0Comfy UI\\run.exe\" --port 1\r\n");
        Assert.Equal(real, RealFile.Of(bat));
        File.WriteAllText(bat, "@echo hello\r\n");
        Assert.Equal(bat, RealFile.Of(bat));                                     // the script is the program
        var jar = pc.File_(pc.Root, "Games", "launcher.jar");
        Assert.Equal(jar, RealFile.Of(pc.File_(pc.Root, "java", "javaw.exe"), $"-Xmx1g -jar \"{jar}\""));
    }

    [Fact]
    public void ShortcutsAppPathsAndLinks_AreFollowed()
    {
        using var pc = new FakePc();
        var exe = pc.File_(pc.ProgramFiles, "Quill", "quill.exe");
        var lnk = Path.Combine(pc.StartMenu, "Quill.lnk");
        pc.Shortcut(lnk, exe);
        Assert.Equal(exe, RealFile.Of(lnk));
        using (var k = pc.Hive("HKLM").CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\quill.exe")) k.SetValue("", $"\"{exe}\"");
        Assert.Equal(exe, RealFile.Of("quill.exe"));
        Assert.Equal(exe, RealFile.Of("quill"));
        pc.Path_.Add(Path.GetDirectoryName(pc.File_(pc.Root, "bin", "onpath.exe"))!);
        Assert.Equal(Path.Combine(pc.Root, "bin", "onpath.exe"), RealFile.Of("onpath"));
        Assert.Equal("", RealFile.Of(@"C:\no such folder\x.exe"));
        Assert.Equal("", RealFile.Of(""));
    }

    [Fact]
    public void StoreApps_AreFoundInTheirPackage()
    {
        using var pc = new FakePc();
        var pkg = Path.Combine(pc.Root, "WindowsApps", "Acme.Notes_1.0_x64__abc");
        var exe = pc.File_(pkg, "app", "Notes.exe");
        File.WriteAllText(Path.Combine(pkg, "AppxManifest.xml"), """
            <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"><Applications>
              <Application Id="Other" Executable="other.exe" /><Application Id="App" Executable="app\Notes.exe" EntryPoint="x" />
            </Applications></Package>
            """);
        Assert.Equal(exe, RealFile.InPackage(pkg, "App"));
        Assert.Equal(pkg, RealFile.InPackage(pkg, "Other"));                     // the folder, when the file is not there
        Assert.Equal("", RealFile.InPackage(pkg + "x", "App"));

        var store = PcEdge.StoreApp;
        try
        {
            PcEdge.StoreApp = aumid => aumid == "Acme.Notes_abc!App" ? exe : "";
            Assert.Equal(exe, RealFile.Of(@"shell:AppsFolder\Acme.Notes_abc!App"));
            Assert.Equal(exe, RealFile.Of("explorer.exe", @"shell:AppsFolder\Acme.Notes_abc!App"));
        }
        finally { PcEdge.StoreApp = store; }
    }

    [Fact]
    public void ARealProgram_SaysWhetherItIsACommandLineTool()
    {
        Assert.True(RealFile.IsConsole(Path.Combine(Environment.SystemDirectory, "where.exe")));
        Assert.False(RealFile.IsConsole(Path.Combine(Environment.SystemDirectory, "charmap.exe")));
        Assert.Null(RealFile.IsConsole(Path.Combine(Environment.SystemDirectory, "no.exe")));
    }

    [Fact]
    public void WhatTwoSourcesStartDifferently_IsOneProgram_AndKeepsWhatStartsIt()
    {
        const string real = @"C:\L\Discord\app-1.0\Discord.exe";
        var one = Assert.Single(ProgramScanner.MergeAndCategorize(
        [
            new ProgramRecord("", "Discord", "", @"C:\L\Discord\Update.exe", "--processStart Discord.exe", "app", ["startmenu"], null, null, "", [], File: real),
            new ProgramRecord("", "Discord", "Discord Inc.", real, "", "app", ["registry"], null, null, "", [], File: real),
        ]));
        Assert.Equal(("--processStart Discord.exe", real, "Discord Inc."), (one.Args, one.File, one.Publisher));
        Assert.EndsWith("Update.exe", one.Exe);
    }

    [Fact]
    public void AddingFromTheScan_RemembersTheCategory_AndKeepsProgramsThatShareAFile()
    {
        var cfg = new Config();
        var items = JsonSerializer.SerializeToElement(new object[]
        {
            new { name = "Mail App", exe = @"C:\B\proxy.exe", args = "--app-id=a", kind = "app", suggestedCat = "Communication" },
            new { name = "Map App", exe = @"C:\B\proxy.exe", args = "--app-id=b", kind = "app", suggestedCat = "Utilities" },
            new { name = "Map App", exe = @"C:\B\proxy.exe", args = "--app-id=b", kind = "app", suggestedCat = "Utilities" },
            new { name = "Ollama", exe = @"C:\O\ollama app.exe", args = "", kind = "app", suggestedCat = "AI" },
            new { name = "Hades II", exe = "steam://rungameid/1145350", args = "", kind = "game", suggestedCat = "Games", file = @"D:\H\Hades2.exe", tags = new[] { "steam", "gameid:1145350" } },
            new { name = "Old Game", exe = @"D:\GOG\old.exe", args = "", kind = "game", suggestedCat = "Games", tags = new[] { "gog", "gameid:7" } },
        });
        Assert.Equal(5, ProgramScanner.AddSelectedToCatalog(cfg, items));
        AppEntry Of(string name) => cfg.Apps.Single(a => a.Name == name);
        Assert.Equal("Utilities", Of("Map App").AutoCat);
        Assert.Equal(11434, Of("Ollama").Port);
        Assert.Equal(("url", "1145350", @"D:\H\Hades2.exe"), (Of("Hades II").Kind, Of("Hades II").GameId, Of("Hades II").Icon));
        Assert.Equal(("app", ""), (Of("Old Game").Kind, Of("Old Game").GameId));
    }

    [Fact]
    public void FindAgain_PutsTheSameNameFirst_ThenTheSameFile()
    {
        ProgramRecord R(string name, string exe) => new("", name, "", exe, "", "app", ["startmenu"], null, null, "", [], File: exe);
        var hits = ProgramScanner.Matches(new AppEntry { Name = "VS Code", Path = @"C:\Old\Code.exe" },
            [R("Garden", @"C:\G\garden.exe"), R("Editor", @"C:\E\Code.exe"), R("Visual Studio Code", @"D:\V\vsc.exe"), R("VS Code", @"D:\W\x.exe")]);
        Assert.Equal(["VS Code", "Editor", "Visual Studio Code"], hits.Select(h => h.Name));
    }
}
