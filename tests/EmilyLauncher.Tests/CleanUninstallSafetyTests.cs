using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Scanner;
using Xunit;

namespace EmilyLauncher.Tests;

/// <summary>Clean Uninstall may only ever offer and remove what belongs to the program being removed. Runs on <see cref="FakePc"/>.</summary>
public sealed class CleanUninstallSafetyTests
{
    // ------------------------------------------------------------------ C1: whose folder is this

    [Fact]
    public void C1_PortableExeInDownloads_NeverOffersDownloads()
    {
        using var pc = new FakePc();
        var exe = pc.File_(pc.Downloads, "rufus.exe");
        pc.File_(pc.Downloads, "unins000.exe");   // some other program's uninstaller

        var r = pc.Inspect("Rufus", exe);

        Assert.DoesNotContain(r.Items, i => i.Kind == "folder");
        Assert.Equal("", r.TargetUninstall);
        Assert.Contains(pc.Downloads, r.LeftAlone);
    }

    [Theory]
    [InlineData("ripgrep", @".cargo\bin\rg.exe")]
    [InlineData("Codex CLI", @"AppData\Roaming\npm\codex.cmd")]
    [InlineData("fzf", @"AppData\Local\Microsoft\WinGet\Links\fzf.exe")]
    [InlineData("7-Zip CLI", @"dev\bin\7z.exe")]
    [InlineData("tools", @"tools\tools.exe")]
    public void C1_ToolInSharedFolder_OffersNoFolder(string name, string relative)
    {
        using var pc = new FakePc();
        var exe = pc.File_(pc.Profile, relative);
        pc.File_(Path.GetDirectoryName(exe)!, "another-tool.exe");
        pc.File_(pc.Profile, "dev", "my documents.txt");
        pc.Path_.Add(Path.GetDirectoryName(exe)!);

        Assert.DoesNotContain(pc.Inspect(name, exe, kind: "cli").Items, i => i.Kind is "folder" or "appdata");
    }

    [Fact]
    public void C1_RemovingOnePython_LeavesTheOtherAlone()
    {
        using var pc = new FakePc();
        var root = Path.Combine(pc.Local, "Programs", "Python");
        var exe = pc.File_(root, "Python311", "python.exe");
        pc.File_(root, "Python312", "python.exe");
        pc.Install("{311}", "Python 3.11.5 (64-bit)", Path.Combine(root, "Python311"), "Python Software Foundation");
        pc.Install("{312}", "Python 3.12.1 (64-bit)", Path.Combine(root, "Python312"), "Python Software Foundation");
        pc.Hive("HKCU").CreateSubKey(@"Software\Python\PythonCore\3.12").Dispose();

        var first = pc.Inspect("Python 3.11.5 (64-bit)", exe);
        Assert.Equal(Path.Combine(root, "Python311"), first.TargetFolder);
        PcEdge.Uninstaller = (_, _, _) => { pc.Uninstalled("{311}"); File.Delete(exe); return Done(); };
        var after = pc.Run(first, "Python 3.11.5 (64-bit)", exe);

        Assert.Null(after.At(root));
        Assert.DoesNotContain(after.Items, i => i.Path.Contains("312") || i.Id.EndsWith(@"Software\Python", StringComparison.OrdinalIgnoreCase));
        Assert.True(after.At(Path.Combine(root, "Python311"))?.Ticked, after.Json.ToString());
    }

    [Fact]
    public void C1_AppRegisteredAtItsVendorFolder_LeavesTheVendorFolderAndKeysAlone()
    {
        using var pc = new FakePc();
        var vendor = Path.Combine(pc.ProgramFiles, "Contoso");
        var exe = pc.File_(vendor, "Paint Tool", "paint.exe");
        pc.File_(vendor, "Other App", "other.exe");
        pc.File_(pc.ProgramData, "Contoso", "shared.db");
        pc.Install("paint", "Contoso Paint Tool", vendor, "Contoso Ltd.", hive: "HKLM");
        pc.Hive("HKLM").CreateSubKey(@"SOFTWARE\Contoso\Other App").Dispose();

        var r = pc.Inspect("Contoso Paint Tool", exe);

        Assert.Null(r.At(vendor));
        Assert.Null(r.At(Path.Combine(pc.ProgramData, "Contoso")));
        Assert.DoesNotContain(r.Items, i => i.Id.EndsWith(@"SOFTWARE\Contoso", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(vendor, r.LeftAlone);
    }

    [Fact]
    public void C1_FolderThatHoldsAnotherInstalledProgram_IsLeftAlone()
    {
        using var pc = new FakePc();
        var folder = Path.Combine(pc.ProgramFiles, "Alpha Suite");
        var exe = pc.File_(folder, "alpha.exe");
        pc.File_(folder, "Beta", "beta.exe");
        pc.Install("alpha", "Alpha Suite", folder, hive: "HKLM");
        pc.Install("beta", "Beta", Path.Combine(folder, "Beta"), hive: "HKLM");

        var r = pc.Inspect("Alpha Suite", exe);

        Assert.Null(r.At(folder));
        Assert.Contains(folder, r.LeftAlone);
    }

    [Fact]
    public void C1_PortableAppInItsOwnFolder_IsOfferedButNotTicked()
    {
        using var pc = new FakePc();
        var folder = Path.Combine(pc.Profile, "Apps", "KeePass-2.57");
        var exe = pc.File_(folder, "KeePass.exe");

        Assert.False(pc.Inspect("KeePass", exe).At(folder)!.Ticked);

        pc.Shortcut(Path.Combine(pc.StartMenu, "Other.lnk"), pc.File_(folder, "Other.exe"));
        Assert.Null(pc.Inspect("KeePass", exe).At(folder));
    }

    [Fact]
    public void C1_TidiedShortcut_LeadsToTheProgram_NotToTheShortcutFolder()
    {
        using var pc = new FakePc();
        var exe = pc.File_(pc.ProgramFiles, "Sketch Pad", "sketch.exe");
        var shortcuts = Path.Combine(pc.Local, "Elauncher", "Shortcuts");
        pc.Shortcut(Path.Combine(shortcuts, "Sketch Pad.lnk"), exe);
        pc.Shortcut(Path.Combine(shortcuts, "Other.lnk"), exe);

        var r = pc.Inspect("Sketch Pad", Path.Combine(shortcuts, "Sketch Pad.lnk"));

        Assert.Equal(Path.GetDirectoryName(exe), r.TargetFolder);
        Assert.Null(r.At(shortcuts));
    }

    [Fact]
    public void C1_FolderTheUserChose_ThatHasNothingToDoWithTheName_IsLeftAlone()
    {
        using var pc = new FakePc();
        var games = Path.Combine(pc.Root, "Games");
        var exe = pc.File_(games, "booster.exe");
        pc.File_(games, "Another Game", "save.dat");
        pc.Install("gb", "Game Booster", games);

        var r = pc.Inspect("Game Booster", exe);

        Assert.Null(r.At(games));
        Assert.Contains(games, r.LeftAlone);
    }

    [Fact]
    public void C1_NeighbourWithALongerName_KeepsItsStartupEntryAndShortcut()
    {
        using var pc = new FakePc();
        var folder = Path.Combine(pc.ProgramFiles, "Foo");
        var exe = pc.File_(folder, "foo.exe");
        var neighbour = pc.File_(pc.ProgramFiles, "Foo Bar", "bar.exe");
        pc.Install("foo", "Foo Player", folder, hive: "HKLM");
        using (var run = pc.Hive("HKCU").CreateSubKey(FakePc.RunKey)) run.SetValue("FooBar", $"\"{neighbour}\" --tray");

        Assert.DoesNotContain(pc.Inspect("Foo Player", exe).Items, i => i.Kind == "startup");
    }

    [Fact]
    public void C1_SizeThatWasNotCountedToTheEnd_SaysSo()
    {
        using var pc = new FakePc();
        var folder = Path.Combine(pc.ProgramFiles, "Huge App");
        var exe = pc.File_(folder, "huge.exe");
        for (int i = 0; i < 30; i++) File.WriteAllText(Path.Combine(folder, i + ".txt"), "x");
        PcEdge.SizeCountLimit = 20;
        pc.Install("huge", "Huge App", folder, hive: "HKLM");

        var reply = pc.Inspect("Huge App", exe).Json;
        PcEdge.SizeCountLimit = 4000;
        var item = reply.GetProperty("residues").EnumerateArray().Single(e => e.GetProperty("kind").GetString() == "folder");

        Assert.True(item.TryGetProperty("sizeIsMinimum", out var min) && min.GetBoolean());
    }

    // ------------------------------------------------------------------ C2: never switch to another program

    [Fact]
    public void C2_AfterUninstallingDiscord_DiscordPtbIsNeverListed()
    {
        using var pc = new FakePc();
        var folder = Path.Combine(pc.Local, "Discord");
        var ptb = Path.Combine(pc.Local, "DiscordPTB");
        var exe = pc.File_(folder, "Discord.exe");
        pc.File_(ptb, "DiscordPTB.exe");
        pc.File_(pc.Roaming, "discordptb", "messages.db");
        pc.File_(pc.Roaming, "discord", "messages.db");
        pc.Install("Discord", "Discord", folder, "Discord Inc.");
        pc.Install("DiscordPTB", "Discord PTB", ptb, "Discord Inc.");
        PcEdge.Uninstaller = (t, _, _) => { Assert.Equal("Discord", t.DisplayName); pc.Uninstalled("Discord", folder); return Done(); };

        var after = pc.Run(pc.Inspect("Discord", exe), "Discord", exe);
        Assert.Equal("Discord", after.TargetName);
        var again = pc.Send("uninstallRescan", new { session = after.Session, name = "Discord", exe });
        var cleaned = pc.Clean(again, "Discord", exe, again.Items);

        foreach (var r in new[] { after, again, cleaned })
        {
            Assert.Equal("Discord", r.TargetName);
            Assert.DoesNotContain(r.Items, i => i.Id.Contains("PTB", StringComparison.OrdinalIgnoreCase));
        }
        Assert.DoesNotContain(pc.Recycled, p => p.Contains("PTB", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void C2_PartOfANameIsNotAMatch()
    {
        using var pc = new FakePc();
        var ptb = Path.Combine(pc.Local, "DiscordPTB");
        pc.File_(ptb, "DiscordPTB.exe");
        pc.Install("DiscordPTB", "Discord PTB", ptb, "Discord Inc.");

        var r = pc.Inspect("Discord", Path.Combine(pc.Local, "Discord", "Discord.exe"), "Discord Inc.");

        Assert.Equal("Discord", r.TargetName);
        Assert.False(r.Json.GetProperty("target").GetProperty("foundInRegistry").GetBoolean());
        Assert.Empty(r.Ticked);
    }

    [Fact]
    public void C2_TwoVersionsWithTheSameName_AreNotGuessedBetween()
    {
        using var pc = new FakePc();
        pc.Install("a", "Studio 1.0.1", Path.Combine(pc.ProgramFiles, "Studio 1"));
        pc.Install("b", "Studio 2.0.1", Path.Combine(pc.ProgramFiles, "Studio 2"));

        Assert.False(pc.Inspect("Studio", @"X:\nowhere\studio.exe").Json.GetProperty("target").GetProperty("foundInRegistry").GetBoolean());
    }

    // ------------------------------------------------------------------ I3: host programs and games

    [Fact]
    public void I3_WebApp_DoesNotLeadToTheBrowser()
    {
        using var pc = new FakePc();
        var app = Path.Combine(pc.ProgramFiles, "Google", "Chrome", "Application");
        var proxy = pc.File_(app, "chrome_proxy.exe");
        pc.File_(app, "chrome.exe");
        pc.Install("Chrome", "Google Chrome", app, "Google LLC", hive: "HKLM");

        var r = pc.Inspect("YouTube", proxy);
        Assert.Equal("YouTube", r.TargetName);
        Assert.Empty(r.Items);

        // Chrome does register its web apps, without a folder of their own
        pc.Install("yt", "YouTube", "", "Google\\Chrome", uninstall: $"\"{Path.Combine(app, "chrome.exe")}\" --uninstall-app-id=abc");
        r = pc.Inspect("YouTube", proxy);
        Assert.Contains("--uninstall-app-id", r.TargetUninstall);
        Assert.DoesNotContain(r.Items, i => i.Kind == "folder");
    }

    [Fact]
    public void I3_GameInsideSteam_DoesNotLeadToSteam()
    {
        using var pc = new FakePc();
        var steam = Path.Combine(pc.ProgramFilesX86, "Steam");
        pc.File_(steam, "steam.exe");
        var game = pc.File_(steam, "steamapps", "common", "Portal", "portal.exe");
        pc.Install("Steam", "Steam", steam, "Valve Corporation", hive: "HKLM");

        var r = pc.Inspect("Portal", game);

        Assert.Equal("Portal", r.TargetName);
        Assert.Null(r.At(steam));
    }

    [Fact]
    public void I3_AnotherNameThanTheOneClicked_StopsUntilConfirmed()
    {
        using var pc = new FakePc();
        var folder = Path.Combine(pc.ProgramFiles, "Contoso Office");
        var exe = pc.File_(folder, "writer.exe");
        pc.Install("office", "Contoso Office", folder, hive: "HKLM");
        int runs = 0;
        PcEdge.Uninstaller = (_, _, _) => { runs++; return Done(); };

        var r = pc.Inspect("Writer", exe);
        pc.Run(r, "Writer", exe);
        pc.Clean(r, "Writer", exe, r.Items);
        Assert.Equal(0, runs);
        Assert.Empty(pc.Recycled);
        Assert.True(r.Flag("needsConfirm"));

        pc.Confirm(r);
        pc.Run(r, "Writer", exe);
        Assert.Equal(1, runs);
    }

    [Fact]
    public void I3_SameNameInAnotherPlace_StopsUntilConfirmed_ButNotForWinGetPackages()
    {
        using var pc = new FakePc();
        pc.File_(pc.ProgramFiles, "Arrow", "arrow.exe");
        pc.Install("arrow", "Arrow", Path.Combine(pc.ProgramFiles, "Arrow"), hive: "HKLM");
        Assert.True(pc.Inspect("Arrow", pc.File_(pc.Profile, "tools", "arrow.exe")).Flag("needsConfirm"));

        var package = Path.Combine(pc.Local, "Microsoft", "WinGet", "Packages", "Quill.Quill");
        pc.Install("quill", "Quill", package);
        Assert.False(pc.Inspect("Quill", pc.File_(package, "quill.exe")).Flag("needsConfirm"));
    }

    [Fact]
    public void I3_ConfirmedCopy_IsTheOneThatIsRemoved_NotTheCopyThatWasClicked()
    {
        using var pc = new FakePc();
        var folder = Path.Combine(pc.Local, "Programs", "Arrow");
        var installed = pc.File_(folder, "arrow.exe");
        pc.Install("arrow", "Arrow", folder, icon: installed);
        var clicked = pc.File_(pc.Profile, "tools", "arrow.exe");
        using (var run = pc.Hive("HKCU").CreateSubKey(FakePc.RunKey)) run.SetValue("My arrow copy", $"\"{clicked}\" --background");
        PcEdge.Uninstaller = (_, _, _) => { pc.Uninstalled("arrow", folder); return Done(); };

        var r = pc.Confirm(pc.Inspect("Arrow", clicked));
        Assert.DoesNotContain(r.Items, i => i.Kind == "startup");
        var after = pc.Run(r, "Arrow", clicked);

        Assert.True(after.Flag("gone"));
        Assert.DoesNotContain(after.Items, i => i.Kind == "startup");
    }

    // ------------------------------------------------------------------ I4: nothing is ticked while the program is there

    [Fact]
    public void I4_NothingIsTicked_BeforeTheUninstallerRan_OrWhenItFailed()
    {
        using var pc = new FakePc();
        var (exe, _) = Signal(pc);

        var first = pc.Inspect("Signal", exe);
        Assert.Empty(first.Ticked);

        PcEdge.Uninstaller = (_, _, _) => Task.FromResult((false, 1223, true, "UAC elevation was cancelled."));
        Assert.Empty(pc.Run(first, "Signal", exe).Ticked);

        PcEdge.Uninstaller = (_, _, _) => Done();   // says it worked, but everything is still there
        var after = pc.Run(first, "Signal", exe);
        Assert.Empty(after.Ticked);
        Assert.False(after.Flag("gone"));
    }

    [Fact]
    public void I4_ProgramOnADriveThatIsNotConnected_IsNotGone()
    {
        using var pc = new FakePc();
        var drive = Enumerable.Range('D', 'Z' - 'D' + 1).Select(c => (char)c + @":\").First(d => !Directory.Exists(d));
        pc.Install("usb", "Stick Tool", drive + "Stick Tool");

        var r = pc.Inspect("Stick Tool", drive + @"Stick Tool\stick.exe");

        Assert.False(r.Flag("gone"));
        Assert.Empty(r.Ticked);
    }

    [Fact]
    public void I4_UserData_IsNeverTicked()
    {
        using var pc = new FakePc();
        var (exe, folder) = Signal(pc);
        PcEdge.Uninstaller = (_, _, _) => { pc.Uninstalled("signal"); File.Delete(exe); return Done(); };

        var after = pc.Run(pc.Inspect("Signal", exe), "Signal", exe);

        Assert.True(after.Flag("gone"));
        Assert.False(after.At(folder)!.Ticked);   // leftover.log is still in it
        Assert.False(after.At(Path.Combine(pc.Roaming, "Signal"))!.Ticked);
    }

    // ------------------------------------------------------------------ still useful

    [Fact]
    public void OrdinaryProgram_StillGetsItsOwnLeftoversOfferedAndRemoved()
    {
        using var pc = new FakePc();
        var folder = Path.Combine(pc.Local, "Programs", "Note Keeper");
        var exe = pc.File_(folder, "notekeeper.exe");
        var log = pc.File_(folder, "leftover.log");
        var data = Path.GetDirectoryName(pc.File_(pc.Roaming, "Note Keeper", "notes.db"))!;
        var lnk = Path.Combine(pc.StartMenu, "Note Keeper.lnk");
        pc.Shortcut(lnk, exe);
        pc.Install("nk", "Note Keeper 4.2.0", folder, "Quiet Software", $"{exe},0");
        pc.Hive("HKCU").CreateSubKey(@"Software\Note Keeper").Dispose();
        pc.Hive("HKCU").CreateSubKey(@"Software\Somebody Else").Dispose();
        using (var run = pc.Hive("HKCU").CreateSubKey(FakePc.RunKey)) { run.SetValue("NoteKeeper", $"\"{exe}\" --tray"); run.SetValue("Other", "\"X:\\other.exe\""); }
        PcEdge.Uninstaller = (_, _, _) => { pc.Uninstalled("nk"); File.Delete(exe); return Done(); };

        var after = pc.Run(pc.Inspect("Note Keeper", exe), "Note Keeper", exe);

        Assert.False(after.At(folder)!.Ticked);   // leftover.log is still in it; whose it is, only the user knows
        Assert.True(after.At(lnk)!.Ticked);
        Assert.True(after.Items.Single(i => i.Kind == "startup").Ticked);
        Assert.False(after.At(data)!.Ticked);
        var key = after.Items.Single(i => i.Id.EndsWith(@"Software\Note Keeper", StringComparison.OrdinalIgnoreCase));
        Assert.False(key.Ticked);

        var done = pc.Clean(after, "Note Keeper", exe, after.Items);   // the user ticks everything

        Assert.True(done.Flag("ok"));
        Assert.Equal(new[] { data, folder, lnk }.Order(), pc.Recycled.Order());
        Assert.False(File.Exists(log));
        Assert.False(pc.KeyExists("HKCU", @"Software\Note Keeper"));
        Assert.True(pc.KeyExists("HKCU", @"Software\Somebody Else"));
        using var left = pc.Hive("HKCU").OpenSubKey(FakePc.RunKey)!;
        Assert.Equal(new[] { "Other" }, left.GetValueNames());
        Assert.Empty(done.Items);
    }

    [Theory]
    [InlineData("Llama Box version 0.40.25", "Llama Box")]        // how Inno Setup names programs unless told otherwise
    [InlineData("SyncTool (x64) version 2.2.0.0", "SyncTool")]
    public void NameWithTheWordVersion_StillFindsItsOwnFolder(string name, string company)
    {
        using var pc = new FakePc();
        var folder = Path.Combine(pc.Local, "Programs", company.Replace(" ", ""));
        var exe = pc.File_(folder, "app.exe");
        pc.Install("x", name, folder, company);
        PcEdge.Uninstaller = (_, _, _) => { pc.Uninstalled("x"); File.Delete(exe); return Done(); };

        Assert.True(pc.Run(pc.Inspect(company, exe), company, exe).At(folder)?.Ticked);
    }

    [Fact]
    public void OrphanedEntry_IsOfferedAndTicked()
    {
        using var pc = new FakePc();
        var id = pc.Install("ghost", "Ghost App", Path.Combine(pc.Local, "Programs", "Ghost App"));

        var r = pc.Inspect("Ghost App", Path.Combine(pc.Local, "Programs", "Ghost App", "ghost.exe"));

        Assert.True(r.Items.Single(i => i.Id == id).Ticked);
    }

    // ------------------------------------------------------------------ I5: a way back

    [Fact]
    public void I5_WhenTheBackupFails_NothingIsRemoved()
    {
        using var pc = new FakePc();
        var (exe, folder) = Signal(pc);
        pc.Hive("HKCU").CreateSubKey(@"Software\Signal").Dispose();
        PcEdge.Uninstaller = (_, _, _) => { pc.Uninstalled("signal"); File.Delete(exe); return Done(); };
        var after = pc.Run(pc.Inspect("Signal", exe), "Signal", exe);

        foreach (var broken in new Func<string, string, bool>[] { (_, _) => false, (_, _) => true, (_, _) => throw new IOException("disk full") })
        {
            PcEdge.ExportKey = broken;   // refuses, says yes without writing a file, or breaks
            var done = pc.Clean(after, "Signal", exe, after.Items);
            Assert.False(done.Flag("ok"));
            Assert.True(pc.KeyExists("HKCU", @"Software\Signal"));
            Assert.Empty(pc.Recycled);
        }
        Assert.True(Directory.Exists(folder));
    }

    [Fact]
    public void I5_AfterCleaning_TheBackupFolderIsNamed()
    {
        using var pc = new FakePc();
        var (exe, _) = Signal(pc);
        pc.Hive("HKCU").CreateSubKey(@"Software\Signal").Dispose();
        PcEdge.Uninstaller = (_, _, _) => { pc.Uninstalled("signal"); File.Delete(exe); return Done(); };
        var after = pc.Run(pc.Inspect("Signal", exe), "Signal", exe);

        var dir = pc.Clean(after, "Signal", exe, after.Items).Text("backupDir");

        Assert.StartsWith(pc.Root, dir);
        Assert.NotEmpty(Directory.GetFiles(dir, "*.reg"));
    }

    [Fact]
    public void I5_ScheduledTask_IsRemovedThroughTheScheduler_AfterAnExport()
    {
        using var pc = new FakePc();
        var folder = Path.Combine(pc.ProgramFiles, "Old App");
        var task = Path.Combine(pc.System32, "Tasks", "Old App", "Update");
        Directory.CreateDirectory(Path.GetDirectoryName(task)!);
        File.WriteAllText(task, $"<Task><Actions><Exec><Command>{Path.Combine(folder, "old.exe")}</Command></Exec></Actions></Task>");
        PcEdge.IsAdmin = () => true;
        var item = new ResidueItem("task:" + task, "task", "", task, 0, true, true);

        var done = CleanUninstaller.CleanResidues([item], "Old App");

        Assert.True(done.Single().Ok, done.Single().Message);
        Assert.Equal(new[] { @"\Old App\Update" }, pc.RemovedTasks);
        Assert.Empty(pc.Recycled);
    }

    // ------------------------------------------------------------------ I6: only what the last scan listed

    [Fact]
    public void I6_ItemsThatWereNotInTheScan_AreRefused()
    {
        using var pc = new FakePc();
        var (exe, _) = Signal(pc);
        var photos = Path.GetDirectoryName(pc.File_(pc.Root, "Family Photos", "1.jpg"))!;
        pc.Hive("HKCU").CreateSubKey(@"Software\Precious").Dispose();
        var r = pc.Inspect("Signal", exe);

        var done = pc.Clean(r, "Signal", exe,
        [
            new("folder:" + photos, "folder", photos, true),
            new("regkey:HKCU:Software", "registry", @"HKCU\Software", true),
        ]);

        Assert.False(done.Flag("ok"));
        Assert.Empty(pc.Recycled);
        Assert.True(pc.KeyExists("HKCU", @"Software\Precious"));
    }

    [Fact]
    public void I6_RegistryAllowlist_AppliesWithoutAdministratorRightsToo()
    {
        using var pc = new FakePc();
        pc.Hive("HKCU").CreateSubKey(@"Software\Precious").Dispose();

        CleanUninstaller.CleanResidues([new ResidueItem("regkey:HKCU:Software", "registry", "", @"HKCU\Software", 0, true)], "x");

        Assert.True(pc.KeyExists("HKCU", @"Software\Precious"));
    }

    // ------------------------------------------------------------------ I1 + I2: the administrator helper

    [Fact]
    public void I1_ListSwappedAfterApproval_IsRefused()
    {
        using var pc = new FakePc();
        PcEdge.IsAdmin = () => true;
        pc.File_(pc.ProgramFiles, "Old App", "old.exe");
        var other = Path.GetDirectoryName(pc.File_(pc.ProgramFiles, "Wanted App", "wanted.exe"))!;
        var file = Path.Combine(Paths.JobsDir, "clean-test.json");
        var sha = WriteList(file, Path.Combine(pc.ProgramFiles, "Old App"));
        var args = new[] { "--elevated", "clean-uninstall", "--job", "j1", "--manifest", file };
        var withHash = args.Concat(["--sha256", sha]).ToArray();
        if (Elevated.TryParseArgs(withHash, out _, out _)) args = withHash;   // 2.1.0 knew no hash

        WriteList(file, other);
        Elevated.Run(args);

        Assert.Empty(pc.Recycled);
        Assert.False(Elevated.TryParseArgs(["--elevated", "clean-uninstall", "--job", "j1", "--manifest", file], out _, out _));
    }

    [Theory]
    [InlineData(@"Windows\System32\drivers")]
    [InlineData(@"Windows\WinSxS")]
    [InlineData(@"Windows\System32\config")]
    [InlineData(@"Program Files\Windows Defender")]
    [InlineData(@"Program Files\Windows Defender\en-US")]
    [InlineData(@"Program Files\Common Files\Services")]
    [InlineData(@"Program Files\WindowsApps\Some.App")]
    [InlineData(@"Program Files\Vendor\App\bin")]
    [InlineData(@"ProgramData\Microsoft\Windows")]
    [InlineData(@"ProgramData\Vendor\Data")]
    [InlineData(@"Users\someone\Documents")]
    [InlineData(@"Users\me\Downloads")]
    [InlineData(@"Users\me\Pictures")]
    [InlineData(@"Users\me\.ssh")]
    [InlineData(@"Family Photos")]
    public void I1_Helper_RefusesWhatIsNotAProgramFolder(string relative)
    {
        using var pc = new FakePc();
        PcEdge.IsAdmin = () => true;
        var dir = Path.Combine(pc.Root, relative);
        pc.File_(dir, "x.txt");

        foreach (var form in new[] { dir, @"\\?\" + dir, @"\\localhost\" + dir.Replace(':', '$'), dir.Replace('\\', '/') })
            CleanUninstaller.ExecuteCleanItemElevated(new CleanManifestItem("folder:" + form, "folder", "", form, FileCount: 99));

        Assert.Empty(pc.Recycled);
    }

    [Fact]
    public void I1_Helper_RefusesAProgramFolderThatIsReallyALink()
    {
        using var pc = new FakePc { RecycleReallyRemoves = false };
        PcEdge.IsAdmin = () => true;
        var drivers = Path.GetDirectoryName(pc.File_(pc.Windows, "System32", "drivers", "disk.sys"))!;
        var link = Path.Combine(pc.ProgramFiles, "Vendor");
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{Path.GetDirectoryName(drivers)}\"") { CreateNoWindow = true })!) p.WaitForExit();
        Assert.True(Directory.Exists(Path.Combine(link, "drivers")));

        foreach (var path in new[] { link, Path.Combine(link, "drivers") })
            CleanUninstaller.ExecuteCleanItemElevated(new CleanManifestItem("folder:" + path, "folder", "", path, FileCount: 99));
        Directory.Delete(link);

        Assert.Empty(pc.Recycled);
    }

    [Fact]
    public void I1_Helper_StillRemovesAnApprovedProgramFolderAndKey()
    {
        using var pc = new FakePc();
        PcEdge.IsAdmin = () => true;
        var direct = Path.GetDirectoryName(pc.File_(pc.ProgramFiles, "Old App", "old.log"))!;
        var nested = Path.GetDirectoryName(pc.File_(pc.ProgramFiles, "Vendor", "Old App", "old.log"))!;
        var file = Path.Combine(Paths.JobsDir, "clean-ok.json");
        var sha = WriteList(file, direct, nested);

        int code = Elevated.Run(["--elevated", "clean-uninstall", "--job", "j2", "--manifest", file, "--sha256", sha]);

        Assert.Equal(0, code);
        Assert.Equal(new[] { direct, nested }, pc.Recycled);
    }

    [Theory]
    [InlineData("choco", ".exe")]
    [InlineData("winget", ".exe")]
    [InlineData("powershell", ".exe")]
    [InlineData("reg", ".exe")]
    [InlineData("shutdown", ".exe")]
    public void I2_Helper_NeverTakesAToolFromTheUsersFolders(string tool, string ext)
    {
        using var pc = new FakePc();
        var home = Path.Combine(pc.Profile, ".local", "bin");
        pc.File_(home, tool + ext);
        var path = Environment.GetEnvironmentVariable("PATH");
        try
        {
            Environment.SetEnvironmentVariable("PATH", home + ";" + path);
            var found = Elevated.HelperTool(tool);
            Assert.False(found is not null && found.StartsWith(pc.Profile, StringComparison.OrdinalIgnoreCase), found);
        }
        finally { Environment.SetEnvironmentVariable("PATH", path); }
    }

    [Fact]
    public void I2_Helper_UsesTheKnownChocolateyFolder()
    {
        using var pc = new FakePc();
        var choco = pc.File_(pc.ProgramData, "chocolatey", "bin", "choco.exe");
        Assert.Equal(choco, Elevated.HelperTool("choco"));
    }

    // ------------------------------------------------------------------ helpers

    private static Task<(bool, int, bool, string)> Done() => Task.FromResult((true, 0, true, "ok"));

    private static (string Exe, string Folder) Signal(FakePc pc)
    {
        var folder = Path.Combine(pc.Local, "Programs", "signal-desktop");
        var exe = pc.File_(folder, "Signal.exe");
        pc.File_(folder, "leftover.log");
        pc.File_(pc.Roaming, "Signal", "messages.db");
        pc.Install("signal", "Signal", folder, "Signal Messenger, LLC");
        return (exe, folder);
    }

    private static string WriteList(string file, params string[] folders)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(
            new { appName = "Old App", items = folders.Select(f => new { id = "folder:" + f, kind = "folder", label = "", path = f, fileCount = 1 }) },
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        File.WriteAllBytes(file, bytes);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }
}
