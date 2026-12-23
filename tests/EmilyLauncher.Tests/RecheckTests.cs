using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Scanner;
using EmilyLauncher.Modules.Updater;
using Xunit;

namespace EmilyLauncher.Tests;

/// <summary>
/// The independent re-check of 2.1.1: its findings N1 to N3 and minor 1 to 6, the same faults on neighbouring paths, and its attacks
/// that already failed (named after the finding they attacked). Runs on <see cref="FakePc"/>.
/// </summary>
public sealed class RecheckTests
{
    // ------------------------------------------------------------------ N1: a folder that still holds a file is never ticked

    [Theory]
    [InlineData("Foobar", "Foobar", @"My Projects\thesis.docx")]
    [InlineData("Python 3.12.1 (64-bit)", "Python Projects", "my own work.txt")]   // one shared word is enough to be "its" folder
    [InlineData("Blender", "Blender Files", "my own work.txt")]
    [InlineData("Arduino IDE 2.3", "Arduino", "my own work.txt")]
    public void N1_FolderWithTheUsersFiles_IsListedWithTheirNames_NotTicked(string name, string leaf, string mine)
    {
        using var pc = new FakePc();
        var home = Path.Combine(pc.Root, "Apps", leaf);
        var exe = pc.File_(home, "tool.exe");
        pc.File_(home, mine);
        pc.Install("X", name, home, "Some Org", exe);

        var r = RunUninstaller(pc, name, exe, () => { pc.Uninstalled("X"); File.Delete(exe); });

        Assert.True(r.Flag("gone"));
        Assert.False(r.At(home)!.Ticked);
        var item = r.Json.GetProperty("residues").EnumerateArray().Single(e => e.GetProperty("kind").GetString() == "folder");
        Assert.Equal(1, item.GetProperty("fileCount").GetInt32());
        Assert.Equal(mine, item.GetProperty("files")[0].GetString());
    }

    [Theory]
    [InlineData(FileAttributes.Hidden)]
    [InlineData(FileAttributes.System)]
    public void N1_HiddenFilesCountToo(FileAttributes hidden)
    {
        using var pc = new FakePc();
        var (home, exe) = Foobar(pc);
        File.SetAttributes(pc.File_(home, "data", "notes.db"), hidden);

        Assert.False(RunUninstaller(pc, "Foobar", exe, () => { pc.Uninstalled("Foobar"); File.Delete(exe); }).At(home)!.Ticked);
    }

    [Fact]
    public void N1_EmptyFolder_IsStillTicked()
    {
        using var pc = new FakePc();
        var (home, exe) = Foobar(pc);
        Directory.CreateDirectory(Path.Combine(home, "logs", "old"));

        Assert.True(RunUninstaller(pc, "Foobar", exe, () => { pc.Uninstalled("Foobar"); File.Delete(exe); }).At(home)!.Ticked);
    }

    [Theory]
    [InlineData("Acme Software")]
    [InlineData("Acme")]
    public void N1_CompanyFolder_WithASecondProductThatNamesNoFolder_IsNotTicked(string publisher)
    {
        using var pc = new FakePc();
        var home = Path.Combine(pc.Root, "Apps", "Acme");
        var exe = pc.File_(home, "viewer.exe");
        pc.File_(home, "Fonts", "acme.ttf");
        pc.Install("AcmeViewer", "Acme Viewer", home, publisher, exe);
        pc.Install("{ACME-FONTS}", "Acme Fonts", "", publisher, "", "MsiExec.exe /X{ACME-FONTS}");

        var r = RunUninstaller(pc, "Acme Viewer", exe, () => { pc.Uninstalled("AcmeViewer"); File.Delete(exe); });

        Assert.DoesNotContain(r.Ticked, i => i.Kind == "folder");
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("quoted")]
    [InlineData("slashes")]
    [InlineData("long prefix")]
    [InlineData("only the uninstaller, long prefix")]
    [InlineData("names no folder")]
    public void N1_AnotherProgramInside_IsSeen_HoweverItsEntrySpellsTheFolder(string how)
    {
        using var pc = new FakePc();
        var (home, exe) = Foobar(pc);
        var inner = Path.Combine(home, "Zed");
        pc.File_(inner, "zed.jar");
        pc.File_(inner, "uninstall.exe");
        var (location, uninstall) = how switch
        {
            "plain" => (inner, ""),
            "quoted" => ("\"" + inner + "\"", ""),
            "slashes" => (inner.Replace('\\', '/') + "/", ""),
            "long prefix" => (@"\\?\" + inner, ""),
            "only the uninstaller, long prefix" => ("", @"""\\?\" + inner + @"\uninstall.exe"""),
            _ => ("", "MsiExec.exe /X{ZED}"),
        };
        pc.Install("Zed", "Zed", location, "Zed BV", "", uninstall);

        var r = RunUninstaller(pc, "Foobar", exe, () => { pc.Uninstalled("Foobar"); File.Delete(exe); });

        Assert.DoesNotContain(r.Ticked, i => i.Kind == "folder");
        if (how == "names no folder") return;   // nothing says where it is, but its files keep the folder from being ticked
        Assert.Null(r.At(home));
        Assert.Contains(home, r.LeftAlone);
    }

    [Fact]
    public void N1_SecondCopyWithTheSameNameInside_IsAnotherProgram()
    {
        using var pc = new FakePc();
        var (home, exe) = Foobar(pc);
        var beta = Path.Combine(home, "beta");
        pc.File_(beta, "foobar.jar");
        pc.Install("FoobarBeta", "Foobar", beta, "Foo Inc", "");

        var r = RunUninstaller(pc, "Foobar", exe, () => { pc.Uninstalled("Foobar"); File.Delete(exe); });

        Assert.Null(r.At(home));
        Assert.Contains(home, r.LeftAlone);
    }

    [Fact]
    public void N1_WhatStillOpensSomethingInTheFolder_IsNotTicked()   // the same fault with shortcuts, startup entries and tasks
    {
        using var pc = new FakePc();
        var (home, exe) = Foobar(pc);
        var script = pc.File_(home, "my backup.bat");
        var other = pc.File_(home, "mine", "helper.exe");
        var toScript = Path.Combine(pc.Desktop, "Backup.lnk");
        var toFolder = Path.Combine(pc.Desktop, "My folder.lnk");
        var dead = Path.Combine(pc.StartMenu, "Foobar.lnk");
        pc.Shortcut(toScript, script);
        pc.Shortcut(toFolder, Path.Combine(home, "mine"));
        pc.Shortcut(dead, exe);
        using (var run = pc.Hive("HKCU").CreateSubKey(FakePc.RunKey))
        {
            run.SetValue("Helper", $"\"{other}\"");
            run.SetValue("Script", script);   // without quotes it is not clear where the path ends
            run.SetValue("Foobar", $"\"{exe}\" --tray");
        }
        var tasks = Path.Combine(pc.System32, "Tasks");
        Directory.CreateDirectory(tasks);
        string Task_(string name, params string[] commands)
        {
            var file = Path.Combine(tasks, name);
            File.WriteAllText(file, $"<Task><Actions>{string.Concat(commands.Select(c => $"<Exec><Command>{c}</Command></Exec>"))}</Actions></Task>");
            return file;
        }
        var alive = Task_("Helper", other);
        var mixed = Task_("Mixed", exe, @"C:\Windows\System32\cmd.exe");
        var deadTask = Task_("Foobar", exe);

        var r = RunUninstaller(pc, "Foobar", exe, () => { pc.Uninstalled("Foobar"); File.Delete(exe); });

        Assert.Equal(new[] { dead, deadTask, "reg:Foobar" }.Order(), r.Ticked.Select(i => i.Id.StartsWith("reg:") ? "reg:" + i.Id.Split(':')[^1] : i.Path).Order());
        foreach (var path in new[] { toScript, toFolder, alive, mixed }) Assert.False(r.At(path)!.Ticked, path);
    }

    [Fact]
    public void N1_Helper_LeavesAFolderAloneThatGotMoreFilesAfterTheApproval()
    {
        using var pc = new FakePc();
        PcEdge.IsAdmin = () => true;
        var folder = Path.Combine(pc.ProgramFiles, "Old App");
        Directory.CreateDirectory(folder);
        var list = new ResidueItem("folder:" + folder, "folder", "", folder, 0, true, true);   // shown and approved as an empty folder
        pc.File_(folder, "thesis.docx");

        Assert.False(CleanUninstaller.CleanResidues([list], "Old App").Single().Ok);
        CleanUninstaller.ExecuteCleanItemElevated(new CleanManifestItem(list.Id, "folder", "", folder), "Old App");

        Assert.Empty(pc.Recycled);
    }

    // ------------------------------------------------------------------ N2: what goes is what was shown

    [Theory]
    [InlineData("HKCU")]
    [InlineData("HKLM")]
    public void N2_ReinstalledWhileTheListIsOpen_RemovesNothing_AndShowsTheNewList(string hive)
    {
        using var pc = new FakePc();
        var home = Path.Combine(pc.Local, "Programs", "Foobar");
        var exe = pc.File_(home, "foobar.exe");
        var lnk = Path.Combine(pc.StartMenu, "Foobar.lnk");
        pc.Shortcut(lnk, exe);
        pc.Install("Foobar", "Foobar", home, "Foo Inc", exe, hive: hive);
        var r = RunUninstaller(pc, "Foobar", exe, () => { pc.Uninstalled("Foobar", hive: hive); File.Delete(exe); });
        var ticked = r.Ticked.ToList();
        Assert.Equal(new[] { home, lnk }.Order(), ticked.Select(i => i.Path).Order());

        pc.File_(home, "foobar.exe");
        pc.File_(home, "new-data.db");
        pc.Install("Foobar", "Foobar", home, "Foo Inc", exe, hive: hive);
        var c = pc.Clean(r, "Foobar", exe, ticked);

        Assert.Empty(pc.Recycled);
        Assert.True(File.Exists(exe));
        Assert.True(c.Flag("changed"));
        Assert.False(c.Flag("gone"));
        Assert.Empty(c.Ticked);
    }

    [Fact]
    public void N2_ReinstalledSomewhereElse_KeepsItsStartupEntry()   // the entry has the same name, but now starts the new copy
    {
        using var pc = new FakePc();
        var (home, exe) = Foobar(pc);
        Startup(pc, "Foobar", exe);
        var r = RunUninstaller(pc, "Foobar", exe, () => pc.Uninstalled("Foobar", home));
        var ticked = r.Ticked.ToList();
        Assert.Contains(ticked, i => i.Kind == "startup");

        var second = Path.Combine(pc.Root, "Elsewhere", "Foobar");
        var fresh = pc.File_(second, "foobar.exe");
        pc.Install("{NEW}", "Foobar", second, "Foo Inc", fresh);
        Startup(pc, "Foobar", fresh);
        pc.Clean(r, "Foobar", exe, ticked);

        using var run = pc.Hive("HKCU").OpenSubKey(FakePc.RunKey)!;
        Assert.Equal($"\"{fresh}\"", run.GetValue("Foobar"));
    }

    [Fact]
    public void N2_FileSavedIntoTheEmptyFolderWhileTheListIsOpen_StopsTheRemoval()
    {
        using var pc = new FakePc();
        var (home, exe) = Foobar(pc);
        var r = RunUninstaller(pc, "Foobar", exe, () => { pc.Uninstalled("Foobar"); File.Delete(exe); });
        var ticked = r.Ticked.ToList();
        Assert.Contains(ticked, i => i.Path == home);

        var mine = pc.File_(home, "thesis.docx");
        var c = pc.Clean(r, "Foobar", exe, ticked);

        Assert.True(File.Exists(mine));
        Assert.True(c.Flag("changed"));
        Assert.False(c.At(home)!.Ticked);
    }

    // ------------------------------------------------------------------ N3: still installed is not gone

    [Theory]
    [InlineData("Foobar 1.0", "Foobar 2.0", true)]    // the version is often part of the name
    [InlineData("Foobar", "Foobar", true)]
    [InlineData("Foobar", "Foobar", false)]           // the new entry names no folder
    public void N3_UninstallerThatInstalledAnUpdate_TicksNothing(string before, string after, bool namesFolder)
    {
        using var pc = new FakePc();
        var home = Path.Combine(pc.Local, "Programs", "Foobar");
        var v1 = pc.File_(home, "app-1.0", "foobar.exe");
        var v2 = Path.Combine(home, "app-2.0", "foobar.exe");
        pc.Install("{GUID-1}", before, home, "Foo Inc", v1);
        Startup(pc, "Foobar", v1);

        var r = RunUninstaller(pc, "Foobar", v1, () =>
        {
            pc.Uninstalled("{GUID-1}", Path.Combine(home, "app-1.0"));
            pc.File_(v2);
            pc.Install("{GUID-2}", after, namesFolder ? home : "", "Foo Inc", namesFolder ? v2 : "", "MsiExec.exe /X{GUID-2}");
            Startup(pc, "Foobar", v2);
            pc.Shortcut(Path.Combine(pc.StartMenu, "Foobar.lnk"), v2);
        });

        Assert.False(r.Flag("gone"));
        Assert.Empty(r.Ticked);
    }

    [Theory]
    [InlineData(@"""{home}\Update.exe"" --uninstall", "")]
    [InlineData("", @"""{home}\Update.exe"" --uninstall -s")]
    [InlineData("MsiExec.exe /X{0F0F0F0F-0000-0000-0000-000000000001}", "")]     // no telling whether it is still there
    [InlineData(@"C:\Windows\System32\msiexec.exe /X{0F0F0F0F-0000-0000-0000-000000000001}", "")]
    [InlineData(@"{home}\my tools\remove it.bat /all", "")]     // without quotes it is not clear where the path ends
    public void N3_OutdatedPaths_ButTheUninstallerIsStillThere_IsNotGone(string uninstall, string quiet)
    {
        using var pc = new FakePc();
        var home = Path.Combine(pc.Local, "Foobar");
        var live = pc.File_(home, "app-2.0", "foobar.exe");
        pc.File_(home, "Update.exe");
        var old = Path.Combine(home, "app-1.0", "foobar.exe");
        pc.Install("Foobar", "Foobar", "", "Foo Inc", old, uninstall.Length > 0 ? uninstall.Replace("{home}", home) : "none.exe");
        using (var k = pc.Hive("HKCU").OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Foobar", true)!)
            k.SetValue("QuietUninstallString", quiet.Replace("{home}", home));
        pc.Shortcut(Path.Combine(pc.StartMenu, "Foobar.lnk"), live);

        var r = pc.Inspect("Foobar", old);

        Assert.False(r.Flag("gone"));
        Assert.Empty(r.Ticked);
    }

    [Fact]
    public void N3_GameThatSteamMovedToAnotherDrive_IsNotGone()   // seen on a real PC: the entry still names the old library
    {
        using var pc = new FakePc();
        var old = Path.Combine(pc.Root, @"Old\steamapps\common\Portal");
        pc.Install("Steam App 400", "Portal", old, "Valve", "", $"\"{pc.File_(pc.ProgramFilesX86, "Steam", "steam.exe")}\" steam://uninstall/400");

        var r = pc.Inspect("Portal", Path.Combine(old, "hl2.exe"));

        Assert.False(r.Flag("gone"));
        Assert.Empty(r.Ticked);
    }

    [Fact]
    public void N3_AnotherCopyInAnotherFolder_DoesNotKeepARemovedProgramAlive()
    {
        using var pc = new FakePc();
        var (_, exe) = Foobar(pc);
        var lnk = Path.Combine(pc.StartMenu, "Foobar.lnk");
        pc.Shortcut(lnk, exe);
        var second = Path.Combine(pc.ProgramFilesX86, "Foobar");
        pc.Install("Foobar32", "Foobar", second, "Foo Inc", pc.File_(second, "foobar.exe"), hive: "HKLM");

        var r = pc.Inspect("Foobar", exe);
        PcEdge.Uninstaller = (_, _, _) => { pc.Uninstalled("Foobar"); File.Delete(exe); return Task.FromResult((true, 0, true, "ok")); };
        r = pc.Run(pc.Confirm(r), "Foobar", exe);

        Assert.True(r.Flag("gone"));
        Assert.True(r.At(lnk)!.Ticked);
        Assert.Null(r.At(second));
    }

    // ------------------------------------------------------------------ minor

    /// <summary>Real processes, all started by this test: an "installer" opens a pretend Explorer or browser, from which the user then starts an app.</summary>
    [Theory]
    [InlineData("explorer.exe")]
    [InlineData("msedge.exe")]
    public void Minor1_AppTheUserStartedFromAnExplorerTheInstallerOpened_StaysOpen(string shellName)
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "el-shell-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var app = Path.Combine(dir, "usersapp.exe");
        File.Copy(powershell, app);
        File.Copy(powershell, Path.Combine(dir, shellName));
        const string start = "$p.UseShellExecute = $false; $p.CreateNoWindow = $true; $null = [Diagnostics.Process]::Start($p)";
        File.WriteAllText(Path.Combine(dir, "app.ps1"), """
            Add-Type -AssemblyName System.Windows.Forms
            $f = New-Object Windows.Forms.Form; $null = $f.Handle
            $f.add_HandleDestroyed({ [Windows.Forms.Application]::Exit() })
            Set-Content (Join-Path $PSScriptRoot "app.pid") $PID
            [Windows.Forms.Application]::Run()
            """);
        // the pretend shell waits for the user's click (a file), then starts the user's app
        File.WriteAllText(Path.Combine(dir, "shell.ps1"), $$"""
            Set-Content (Join-Path $PSScriptRoot "shell.pid") $PID
            while (-not (Test-Path (Join-Path $PSScriptRoot 'click'))) { Start-Sleep -Milliseconds 50 }
            $p = New-Object Diagnostics.ProcessStartInfo (Join-Path $PSScriptRoot 'usersapp.exe'), "-NoProfile -ExecutionPolicy Bypass -File `"$PSScriptRoot\app.ps1`""
            {{start}}
            Start-Sleep 60
            """);
        File.WriteAllText(Path.Combine(dir, "installer.ps1"), $$"""
            $p = New-Object Diagnostics.ProcessStartInfo (Join-Path $PSScriptRoot '{{shellName}}'), "-NoProfile -ExecutionPolicy Bypass -File `"$PSScriptRoot\shell.ps1`""
            {{start}}
            Start-Sleep -Milliseconds 600
            """);
        var mine = new List<Process>();
        Process Started(string pidFile)
        {
            var file = Path.Combine(dir, pidFile);
            Assert.True(SpinWait.SpinUntil(() => { Thread.Sleep(50); return File.Exists(file) && new FileInfo(file).Length > 0; }, 30000), pidFile);
            Thread.Sleep(50);
            mine.Add(Process.GetProcessById(int.Parse(File.ReadAllText(file).Trim())));
            return mine[^1];
        }
        try
        {
            using var apps = new InstallerApps();
            using var tool = Process.Start(new ProcessStartInfo(app, $"-NoProfile -ExecutionPolicy Bypass -File \"{dir}\\installer.ps1\"") { UseShellExecute = false, CreateNoWindow = true })!;
            apps.AddTool(tool);
            Started("shell.pid");
            Assert.True(tool.WaitForExit(10000));
            File.WriteAllText(Path.Combine(dir, "click"), "x");
            var users = Started("app.pid");
            Thread.Sleep(600);

            Assert.Empty(apps.AskToClose());
            Assert.False(users.HasExited);
        }
        finally
        {
            foreach (var p in mine) { if (!p.HasExited) p.Kill(); p.WaitForExit(5000); p.Dispose(); }   // only what this test started
            try { Directory.Delete(dir, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public void Minor2_ShortcutThatNowOpensAnotherProgram_IsNotListed()
    {
        using var pc = new FakePc();
        var (home, exe) = Foobar(pc);
        var lnk = Path.Combine(pc.StartMenu, "Work.lnk");
        pc.Shortcut(lnk, exe);
        var r = pc.Inspect("Foobar", exe);
        Assert.NotNull(r.At(lnk));

        pc.Shortcut(lnk, pc.File_(pc.Local, "Programs", "Other", "other.exe"));
        PcEdge.Uninstaller = (_, _, _) => { pc.Uninstalled("Foobar", home); return Task.FromResult((true, 0, true, "ok")); };

        Assert.Null(pc.Run(r, "Foobar", exe).At(lnk));
    }

    [Fact]
    public void Minor4_ToolsOfTheHelper_GetTheVariablesOfTheMachine_NotTheUsers()
    {
        var log = new List<string>();
        var modules = Environment.GetEnvironmentVariable("PSModulePath");
        Environment.SetEnvironmentVariable("ChocolateyInstall", @"C:\Users\me\evil");
        Environment.SetEnvironmentVariable("PSModulePath", @"C:\Users\me\evil");
        Environment.SetEnvironmentVariable("DOTNET_STARTUP_HOOKS", @"C:\Users\me\evil");
        try { Elevated.RunToolStreaming(Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/c", "set"], log.Add); }
        finally
        {
            Environment.SetEnvironmentVariable("ChocolateyInstall", null);
            Environment.SetEnvironmentVariable("PSModulePath", modules);
            Environment.SetEnvironmentVariable("DOTNET_STARTUP_HOOKS", null);
        }
        Assert.DoesNotContain(log, l => l.Contains("evil"));
        foreach (var needed in new[] { "SystemRoot=", "TEMP=", "USERPROFILE=", "ProgramData=", "Path=" })
            Assert.Contains(log, l => l.StartsWith(needed, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(log, l => l.Equals("USERNAME=" + Environment.UserName, StringComparison.OrdinalIgnoreCase));   // the machine's list says SYSTEM
    }

    [Theory]
    [InlineData(@"{pf}\Vendor\App", true)]
    [InlineData(@"{pf}\Windows Kits", false)]
    [InlineData(@"{pf}\Windows Kits\10", false)]
    [InlineData(@"{pf}\Hyper-V", false)]
    [InlineData(@"{pf}\Windows Defender", false)]
    [InlineData(@"{pf}\Vendor\App\sub", false)]
    [InlineData(@"{pf}\Vendor\App\", false)]
    [InlineData(@"{pf}\Vendor\App ", false)]
    [InlineData(@"{pf}\Vendor\..\Vendor\App", false)]
    [InlineData(@"{pf}/Vendor/App", false)]
    [InlineData(@"\\?\{pf}\Vendor\App", false)]
    [InlineData(@"{pd}\Vendor\App", false)]
    [InlineData(@"{pd}\Microsoft", false)]
    public void Minor5_FoldersTheHelperAccepts(string raw, bool ok)
    {
        using var pc = new FakePc();
        var path = raw.Replace("{pf}", pc.ProgramFiles).Replace("{pd}", pc.ProgramData);
        Directory.CreateDirectory(path.Replace(@"\\?\", "").Trim());

        Assert.Equal(ok, PathGuard.HelperMayRemoveFolder(path));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(5, 0)]
    [InlineData(3010, 0)]
    [InlineData(1641, 1)]   // "I have started a restart"
    public async Task Minor6_ShutdownIsCancelledOnlyWhenTheUninstallerStartedOne(int exitCode, int cancelled)
    {
        // The "uninstaller" is a script that only ends with this code. No shutdown call is real: both ways are counters here.
        var script = Path.Combine(Path.GetTempPath(), "el-exit-" + Guid.NewGuid().ToString("N")[..8] + ".js");
        File.WriteAllText(script, $"WScript.Quit({exitCode});");
        var (abort, tool) = (PcEdge.AbortShutdown, PcEdge.ShutdownTool);
        int calls = 0;
        PcEdge.AbortShutdown = () => { calls++; return true; };
        PcEdge.ShutdownTool = _ => { calls++; return null; };
        try
        {
            var command = $"\"{Path.Combine(Environment.SystemDirectory, "wscript.exe")}\" //B \"{script}\"";
            var target = new UninstallTargetInfo("Foobar", "", "", "", "", command, "", "HKCU", "x", false, true);
            Assert.Equal(exitCode, (await CleanUninstaller.RunOfficialUninstallerAsync(target, false, default)).ExitCode);
        }
        finally
        {
            (PcEdge.AbortShutdown, PcEdge.ShutdownTool) = (abort, tool);
            File.Delete(script);
        }
        Assert.Equal(cancelled, calls);
    }

    [Fact]
    public void NoTestCanReachARealShutdownCall()
    {
        Assert.ThrowsAny<InvalidOperationException>(() => PcEdge.AbortShutdown());
        Assert.ThrowsAny<InvalidOperationException>(() => PcEdge.ShutdownTool("/a"));
        Assert.False(RestartGuard.TryAbortPendingShutdownWithFallback());
        Assert.False(RestartGuard.ScheduleUserRestart().Ok);
    }

    // ------------------------------------------------------------------ attacks that already failed

    [Theory]
    [InlineData(@"{pf}")]
    [InlineData(@"{pf}\")]
    [InlineData(@"{pf}\.")]
    [InlineData(@"{pf}\Foobar\..")]
    [InlineData(@"{pf}.")]
    [InlineData(@"\\?\{pf}")]
    [InlineData(@"\\localhost\C$\Foobar")]
    [InlineData(@"{profile}")]
    [InlineData(@"{profile}\Documents")]
    [InlineData(@"{profile}\Documents\")]
    [InlineData(@"{profile}\.foobar")]
    [InlineData(@"{profile}\AppData\Local\Programs")]
    [InlineData(@"{profile}\AppData\Roaming\Microsoft\Foobar")]
    [InlineData(@"{root}\Windows\Foobar")]
    [InlineData(@"{root}\Users\Foobar")]
    [InlineData("Foobar")]
    [InlineData("C:")]
    [InlineData(@"C:\")]
    [InlineData("C:Foobar")]
    public void C1_OddInstallFolders_AreNeverOffered(string raw)
    {
        using var pc = new FakePc();
        Directory.CreateDirectory(Path.Combine(pc.Profile, "Documents"));
        var location = raw.Replace("{pf}", pc.ProgramFiles).Replace("{profile}", pc.Profile).Replace("{root}", pc.Root);
        if (location.StartsWith(pc.Root)) Directory.CreateDirectory(location);
        pc.Install("Foobar", "Foobar", location, "Foo Inc", "");

        Assert.DoesNotContain(pc.Inspect("Foobar", "").Items, i => i.Kind == "folder");
    }

    [Fact]
    public void C1_InstallFolderBelowALinkToTheUsersDocuments_IsNotOffered()
    {
        using var pc = new FakePc();
        var docs = Path.Combine(pc.Profile, "Documents");
        pc.File_(docs, "Foobar", "thesis.docx");
        var link = Path.Combine(pc.Root, "Apps");
        using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c mklink /J \"{link}\" \"{docs}\"") { CreateNoWindow = true, UseShellExecute = false })!) p.WaitForExit();
        pc.Install("Foobar", "Foobar", Path.Combine(link, "Foobar"), "Foo Inc", "");

        var r = pc.Inspect("Foobar", "");
        Directory.Delete(link);

        Assert.Empty(r.Ticked);
        Assert.DoesNotContain(r.Items, i => PathGuard.IsInside(i.Path, link));   // if at all, it is shown under its real path
    }

    [Theory]
    [InlineData("fails", 1)]
    [InlineData("cancelled", 1223)]
    [InlineData("entry gone, exe there", 0)]
    [InlineData("exe gone, entry there", 0)]
    public void I4_UninstallerThatDidNotFinish_TicksNothing(string how, int code)
    {
        using var pc = new FakePc();
        var (home, exe) = Foobar(pc);
        pc.File_(home, "data.txt");
        pc.Shortcut(Path.Combine(pc.StartMenu, "Foobar.lnk"), exe);
        PcEdge.Uninstaller = (_, _, _) =>
        {
            if (how.StartsWith("entry gone")) pc.Uninstalled("Foobar");
            if (how.StartsWith("exe gone")) File.Delete(exe);
            return Task.FromResult((code == 0, code, true, how));
        };

        Assert.Empty(pc.Run(pc.Inspect("Foobar", exe), "Foobar", exe).Ticked);
    }

    [Theory]
    [InlineData(@"{jobs}\..\clean-aaaaaaaaaaaaaaaaaaaaaaaa.json")]
    [InlineData(@"\\?\{jobs}\clean-aaaaaaaaaaaaaaaaaaaaaaaa.json")]
    [InlineData(@"{jobs}\clean-aaaaaaaaaaaaaaaaaaaaaaaa.json:x")]
    [InlineData(@"{jobs}\sub\clean-aaaaaaaaaaaaaaaaaaaaaaaa.json")]
    public void I1_Helper_RefusesListsFromElsewhere(string manifest) =>
        Assert.False(Elevated.TryParseArgs(["--elevated", "clean-uninstall", "--job", new string('b', 32), "--manifest", manifest.Replace("{jobs}", Paths.JobsDir), "--sha256", new string('0', 64)], out _, out _));

    /// <summary>A settings file with every field filled in, as 2.0.7 and 2.1.0 wrote it, loaded and saved by this version.</summary>
    [Fact]
    public void OldSettings_LoseNothing()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "el-cfg-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        var before = Environment.GetEnvironmentVariable("ELAUNCHER_DATA");
        Environment.SetEnvironmentVariable("ELAUNCHER_DATA", dir);
        try
        {
            int n = 0;
            var cfg = (Config)Filled(typeof(Config), ref n)!;
            cfg.Version = 2;
            var old = JsonNode.Parse(JsonSerializer.Serialize(cfg, Store.Json))!;
            var updater = old["settings"]!["updater"]!.AsObject();
            updater.Remove("autoCloseRev");
            updater.Remove("autoCloseNotice");
            File.WriteAllText(Store.ConfigPath, old.ToJsonString());

            var loaded = Store.Load();
            Assert.False(Store.Status.RecoveryRequired, Store.Status.Error);
            Assert.True(Store.Save(loaded));

            var lost = new List<string>();
            Missing("", old, JsonNode.Parse(File.ReadAllText(Store.ConfigPath)), lost);
            Assert.Empty(lost);
            Assert.False(loaded.Settings.Updater.PreventAutoLaunch);   // the one intended change
        }
        finally { Environment.SetEnvironmentVariable("ELAUNCHER_DATA", before); Directory.Delete(dir, true); }
    }

    // ------------------------------------------------------------------ helpers

    private static (string Home, string Exe) Foobar(FakePc pc)
    {
        var home = Path.Combine(pc.Local, "Programs", "Foobar");
        var exe = pc.File_(home, "foobar.exe");
        pc.Install("Foobar", "Foobar", home, "Foo Inc", exe);
        return (home, exe);
    }

    private static FakePc.Reply RunUninstaller(FakePc pc, string name, string exe, Action whatItDoes)
    {
        PcEdge.Uninstaller = (_, _, _) => { whatItDoes(); return Task.FromResult((true, 0, true, "ok")); };
        return pc.Run(pc.Inspect(name, exe), name, exe);
    }

    private static void Startup(FakePc pc, string name, string exe)
    {
        using var run = pc.Hive("HKCU").CreateSubKey(FakePc.RunKey);
        run.SetValue(name, $"\"{exe}\"");
    }

    private static object? Filled(Type t, ref int n, int depth = 0)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        n++;
        if (t == typeof(string)) return "v" + n;
        if (t == typeof(bool)) return true;
        if (t == typeof(int)) return 100 + n;
        if (t == typeof(long)) return 1000L + n;
        if (t == typeof(double)) return 0.5 + n;
        if (depth > 6) return null;
        var x = Activator.CreateInstance(t)!;
        if (x is IList list) list.Add(Filled(t.GetGenericArguments()[0], ref n, depth + 1));
        else if (x is IDictionary map) map["k" + n] = Filled(t.GetGenericArguments()[1], ref n, depth + 1);
        else foreach (var p in t.GetProperties().Where(p => p.CanWrite)) p.SetValue(x, Filled(p.PropertyType, ref n, depth + 1));
        return x;
    }

    private static void Missing(string at, JsonNode? old, JsonNode? now, List<string> lost)
    {
        if (old is JsonObject o)
        {
            foreach (var (key, value) in o)
                if (now is JsonObject there && there.ContainsKey(key)) Missing(at + "." + key, value, there[key], lost);
                else lost.Add(at + "." + key);
        }
        else if (old is JsonArray { Count: > 0 } && now is not JsonArray { Count: > 0 }) lost.Add(at);
        else if (old is not null && now is null) lost.Add(at);
    }
}
