using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Updater;
using Xunit;

namespace EmilyLauncher.Tests;

/// <summary>Parts that did not exist before 2.1.1.</summary>
public sealed class NewIn211Tests
{
    [Theory]
    [InlineData(DriveType.Fixed, false, 1000, 5_000_000, true)]
    [InlineData(DriveType.Fixed, false, 1, 5_000_000, false)]      // too large
    [InlineData(DriveType.Fixed, false, 1000, -1, false)]          // size could not be counted
    [InlineData(DriveType.Fixed, true, 1000, 1, false)]            // bin switched off
    [InlineData(DriveType.Removable, false, 1000, 1, false)]
    [InlineData(DriveType.Network, false, 1000, 1, false)]
    public void I5_WhatTheRecycleBinWouldNotKeep_IsLeftAlone(DriveType drive, bool off, long maxMb, long size, bool ok) =>
        Assert.Equal(ok, RecycleBin.WhyNot(drive, off, maxMb, size) is null);

    // The reviewer saw Windows ask "Do you want to permanently delete this folder?" for a path over 260 characters.

    [Fact]
    public void Minor3_PathsTooLongForTheBin_AreLeftAlone()
    {
        Assert.Null(RecycleBin.WhyNot(DriveType.Fixed, false, 1000, 1, RecycleBin.MaxPath));
        Assert.NotNull(RecycleBin.WhyNot(DriveType.Fixed, false, 1000, 1, RecycleBin.MaxPath + 1));

        var root = Path.Combine(Path.GetTempPath(), "el-long-" + Guid.NewGuid().ToString("N")[..8]);
        var deep = Path.Combine([root, .. Enumerable.Repeat(new string('d', 40), 7)]);
        Directory.CreateDirectory(deep);
        try
        {
            Assert.Equal(deep.Length, FolderContents.Of(root).LongestPath);   // an empty folder counts as well
            Assert.StartsWith("Left alone: it holds paths that are too long", RecycleBin.Move(root).Error);   // refused before Windows is asked
            Assert.True(Directory.Exists(deep));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Minor3_WindowsNeverAsks_AndStopsWhenItWouldDeleteForGood()
    {
        Assert.Equal(RecycleBin.NoWindows, RecycleBin.Flags & RecycleBin.NoWindows);
        Assert.Equal(0u, RecycleBin.Flags & 0x4000);   // FOF_WANTNUKEWARNING is what made Windows ask
        Assert.True(RecycleBin.WillBeKept(0x80));      // TSF_DELETE_RECYCLE_IF_POSSIBLE
        Assert.False(RecycleBin.WillBeKept(0));
    }

    [Fact]
    public void N1_FolderContents_CountsALinkOnce_AndSaysWhenItDidNotSeeEverything()
    {
        using var pc = new FakePc();
        var folder = Path.Combine(pc.Root, "App");
        pc.File_(pc.Root, "Elsewhere", "1.txt");
        pc.File_(pc.Root, "Elsewhere", "2.txt");
        Directory.CreateDirectory(Path.Combine(folder, "empty"));
        Assert.True(FolderContents.Of(folder).IsEmpty);

        var link = Path.Combine(folder, "link");
        using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c mklink /J \"{link}\" \"{Path.Combine(pc.Root, "Elsewhere")}\"") { CreateNoWindow = true, UseShellExecute = false })!) p.WaitForExit();
        Assert.Equal(1, FolderContents.Of(folder).Files);
        Assert.Equal(new[] { "link" }, FolderContents.Of(folder).Names);
        Directory.Delete(link);

        pc.File_(folder, "a.txt");
        pc.File_(folder, "b.txt");
        Assert.False(FolderContents.Of(folder, limit: 1).Complete);
        Assert.False(FolderContents.Of(Path.Combine(folder, "not there")).IsEmpty);   // could not be read: unknown, not empty
    }

    [Fact]
    public void I5_RegistryExport_WritesAFile()   // the real reg.exe, reading a harmless key into a temp folder
    {
        var file = Path.Combine(Path.GetTempPath(), "el-export-" + Guid.NewGuid().ToString("N")[..8] + ".reg");
        try
        {
            Assert.True(PcEdge.ExportKey(@"HKCU\Control Panel\Desktop\WindowMetrics", file));
            Assert.StartsWith("Windows Registry Editor", File.ReadAllText(file));
            Assert.False(PcEdge.ExportKey(@"HKCU\Software\ElauncherTestNoSuchKey", file + "2"));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void I2_WinGet_IsTheInstalledWindowsApp_NotTheAliasInTheUsersFolder()
    {
        var found = Elevated.HelperTool("winget");   // null on a PC without WinGet
        Assert.True(found is null || found.Contains(@"\Program Files\WindowsApps\Microsoft.DesktopAppInstaller_", StringComparison.OrdinalIgnoreCase), found);
    }

    [Fact]
    public async Task C3_EveryPackageManagerStartedForAnUpdate_IsReported()
    {
        int pid = 0;
        UpdaterExec.ToolStarted = p => pid = p.Id;
        try { await foreach (var _ in UpdaterExec.RunStreamingAsync("t", "x", Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/c", "exit 0"], default)) { } }
        finally { UpdaterExec.ToolStarted = null; }
        Assert.NotEqual(0, pid);
    }

    /// <summary>
    /// Real processes, all started by this test: an "installer" that starts three apps and ends, and one app of the user.
    /// Only the installer's windowless app that agrees to close may be gone afterwards.
    /// </summary>
    [Fact]
    public void C3_Live_OnlyTheInstallersWindowlessApp_IsClosed_AndNothingByForce()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "el-apps-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        var app = Path.Combine(dir, "eltray.exe");   // a copy under a name that is not on the list of spared programs
        File.Copy(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), app);
        var script = Path.Combine(dir, "app.ps1");
        File.WriteAllText(script, """
            param($kind)
            Add-Type -AssemblyName System.Windows.Forms
            $f = New-Object Windows.Forms.Form
            if ($kind -eq 'stubborn') { $f.add_FormClosing({ $_.Cancel = $true }) }
            $null = $f.Handle
            if ($kind -eq 'window') {
                $f.ShowInTaskbar = $false; $f.StartPosition = 'Manual'; $f.Location = '-32000,-32000'; $f.Size = '1,1'
                $w = Add-Type -PassThru -Name W -Namespace N -MemberDefinition '[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);'
                $null = $w::ShowWindow($f.Handle, 4)   # shown without taking the focus
            }
            $f.add_HandleDestroyed({ [Windows.Forms.Application]::Exit() })
            Set-Content (Join-Path $PSScriptRoot "$kind.pid") $PID
            [Windows.Forms.Application]::Run()
            """);
        var installer = Path.Combine(dir, "installer.ps1");
        File.WriteAllText(installer, """
            foreach ($kind in 'quiet', 'stubborn', 'window') {
                $p = New-Object Diagnostics.ProcessStartInfo (Join-Path $PSScriptRoot 'eltray.exe'), "-NoProfile -ExecutionPolicy Bypass -File `"$PSScriptRoot\app.ps1`" $kind"
                $p.UseShellExecute = $false; $p.CreateNoWindow = $true
                $null = [Diagnostics.Process]::Start($p)
            }
            Start-Sleep -Milliseconds 600
            """);
        Process Start(string args) => Process.Start(new ProcessStartInfo(app, "-NoProfile -ExecutionPolicy Bypass -File " + args) { UseShellExecute = false, CreateNoWindow = true })!;

        var started = new System.Collections.Generic.Dictionary<string, Process>();
        try
        {
            using var apps = new InstallerApps();
            started["user"] = Start($"\"{script}\" user");
            using var tool = Start($"\"{installer}\"");
            apps.AddTool(tool);

            foreach (var kind in new[] { "quiet", "stubborn", "window", "user" })
            {
                var pidFile = Path.Combine(dir, kind + ".pid");
                Assert.True(SpinWait.SpinUntil(() => { Thread.Sleep(50); return File.Exists(pidFile) && new FileInfo(pidFile).Length > 0; }, 30000), kind + " did not start");
                Thread.Sleep(50);
                started[kind] = Process.GetProcessById(int.Parse(File.ReadAllText(pidFile).Trim()));
            }
            Assert.True(tool.WaitForExit(10000));
            Thread.Sleep(300);   // let the message loops start

            var closed = apps.AskToClose();

            Assert.Equal(new[] { "eltray" }, closed);
            Assert.True(started["quiet"].HasExited);
            foreach (var kind in new[] { "stubborn", "window", "user" }) Assert.False(started[kind].HasExited, kind + " was closed");
        }
        finally
        {
            foreach (var p in started.Values) { if (!p.HasExited) p.Kill(); p.WaitForExit(5000); p.Dispose(); }   // only what this test started
            try { Directory.Delete(dir, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
