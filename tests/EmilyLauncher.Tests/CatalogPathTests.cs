using System;
using System.IO;
using Xunit;

namespace EmilyLauncher.Tests;

public sealed class CatalogPathTests : IDisposable
{
    private readonly string _root;

    public CatalogPathTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "el-path-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    [Fact]
    public void GetEffectivePathDirs_MergesProcessUserMachineAndStandardCliDirsWithoutDuplicates()
    {
        var procDir = Path.Combine(_root, "proc");
        var userDir = Path.Combine(_root, "user");
        var machineDir = Path.Combine(_root, "machine");
        var homeDir = Path.Combine(_root, "home");
        var localBin = Path.Combine(homeDir, ".local", "bin");
        var roamingDir = Path.Combine(_root, "roaming");
        var npmDir = Path.Combine(roamingDir, "npm");
        Directory.CreateDirectory(localBin);
        Directory.CreateDirectory(npmDir);

        var dirs = Catalog.GetEffectivePathDirs(
            processPath: procDir + ";" + userDir,
            userPath: userDir + ";" + procDir,
            machinePath: machineDir,
            userProfile: homeDir,
            appData: roamingDir,
            localAppData: Path.Combine(_root, "local"));

        Assert.Equal(5, dirs.Count);
        Assert.Equal(Path.GetFullPath(procDir), dirs[0], ignoreCase: true);
        Assert.Equal(Path.GetFullPath(userDir), dirs[1], ignoreCase: true);
        Assert.Equal(Path.GetFullPath(machineDir), dirs[2], ignoreCase: true);
        Assert.Equal(Path.GetFullPath(localBin), dirs[3], ignoreCase: true);
        Assert.Equal(Path.GetFullPath(npmDir), dirs[4], ignoreCase: true);
    }

    [Fact]
    public void OnPath_FindsAiCliInUserFallbackWhenProcessPathTruncated()
    {
        var homeDir = Path.Combine(_root, "home");
        var localBin = Path.Combine(homeDir, ".local", "bin");
        var roamingDir = Path.Combine(_root, "roaming");
        var npmDir = Path.Combine(roamingDir, "npm");
        Directory.CreateDirectory(localBin);
        Directory.CreateDirectory(npmDir);

        var claudeExe = Path.Combine(localBin, "claude.exe");
        var codexCmd = Path.Combine(npmDir, "codex.cmd");
        File.WriteAllText(claudeExe, "stub");
        File.WriteAllText(codexCmd, "@echo off");

        var dirs = Catalog.GetEffectivePathDirs(
            processPath: @"C:\Windows\System32",
            userPath: "",
            machinePath: "",
            userProfile: homeDir,
            appData: roamingDir,
            localAppData: Path.Combine(_root, "local"));

        Assert.Equal(Path.GetFullPath(claudeExe), Catalog.OnPath("claude", dirs));
        Assert.Equal(Path.GetFullPath(codexCmd), Catalog.OnPath("codex", dirs));
    }
}
