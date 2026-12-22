using System;
using System.IO;
using System.Linq;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Scanner;
using Xunit;

namespace EmilyLauncher.Tests;

public sealed class CleanUninstallerTests
{
    [Theory]
    [InlineData("\"C:\\Program Files\\MyApp\\unins000.exe\" /SILENT", @"C:\Program Files\MyApp\unins000.exe", "/SILENT")]
    [InlineData(@"C:\Program Files\My App\uninstall.exe /S", @"C:\Program Files\My App\uninstall.exe", "/S")]
    [InlineData(@"C:\Tools\app.exe.dir\setup.exe /uninstall", @"C:\Tools\app.exe.dir\setup.exe", "/uninstall")]
    [InlineData("msiexec /I{12345678-1234-1234-1234-1234567890AB}", "msiexec", "/I{12345678-1234-1234-1234-1234567890AB}")]
    [InlineData("   ", "", "")]
    public void ParseCommandLine_SplitsExecutableAndArgs(string raw, string expectedExe, string expectedArgs)
    {
        var (exe, args) = CleanUninstaller.ParseCommandLine(raw);
        Assert.Equal(expectedExe, exe);
        Assert.Equal(expectedArgs, args);
    }

    [Fact]
    public void IsProtectedPath_BlocksSystemAndSharedRoots_AllowsAppFolders()
    {
        Assert.True(CleanUninstaller.IsProtectedPath(null));
        Assert.True(CleanUninstaller.IsProtectedPath(""));
        Assert.True(CleanUninstaller.IsProtectedPath(@"C:\"));
        Assert.True(CleanUninstaller.IsProtectedPath(Environment.GetFolderPath(Environment.SpecialFolder.Windows)));
        Assert.True(CleanUninstaller.IsProtectedPath(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)));
        Assert.True(CleanUninstaller.IsProtectedPath(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)));
        Assert.True(CleanUninstaller.IsProtectedPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps")));
        Assert.True(CleanUninstaller.IsProtectedPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft")));
        Assert.True(CleanUninstaller.IsProtectedPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "Tasks")));

        var appDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "UniqueSampleVendorApp");
        Assert.False(CleanUninstaller.IsProtectedPath(appDir));
    }

    [Theory]
    [InlineData("/I{12345678-1234-1234-1234-1234567890AB}", false, "/X{12345678-1234-1234-1234-1234567890AB} /norestart")]
    [InlineData("/I{12345678-1234-1234-1234-1234567890AB}", true, "/X{12345678-1234-1234-1234-1234567890AB} /passive /norestart")]
    [InlineData("/X{12345678-1234-1234-1234-1234567890AB} /qn", true, "/X{12345678-1234-1234-1234-1234567890AB} /qn /norestart")]
    [InlineData("/X{12345678-1234-1234-1234-1234567890AB} /quiet /norestart", true, "/X{12345678-1234-1234-1234-1234567890AB} /quiet /norestart")]
    public void NormalizeMsiUninstallArgs_ConvertsInstallFlagAndAppliesFlags(string input, bool quiet, string expected)
    {
        Assert.Equal(expected, CleanUninstaller.NormalizeMsiUninstallArgs(input, quiet));
    }

    [Theory]
    [InlineData("", true, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART")]
    [InlineData("/SILENT", true, "/SILENT")]
    [InlineData("/VERYSILENT /NORESTART", true, "/VERYSILENT /NORESTART")]
    [InlineData("/LOG=out.log", false, "/LOG=out.log")]
    public void NormalizeInnoUninstallArgs_AppendsSilentFlagsOnlyWhenNeeded(string args, bool preferQuiet, string expected)
    {
        Assert.Equal(expected, CleanUninstaller.NormalizeInnoUninstallArgs(args, preferQuiet));
    }

    [Theory]
    [InlineData("Microsoft.WindowsTerminal_1.20.11781.0_x64__8wekyb3d8bbwe", true)]
    [InlineData("Contoso.SampleApp_2.0.1.0_neutral__abcdef1234567", true)]
    [InlineData("ab", false)]
    [InlineData("Bad;Remove-Item", false)]
    [InlineData("Bad Package Name", false)]
    [InlineData("Bad'Quote", false)]
    public void IsValidPackageFullName_EnforcesStrictPattern(string packageFullName, bool expected)
    {
        Assert.Equal(expected, CleanUninstaller.IsValidPackageFullName(packageFullName));
    }

    [Fact]
    public void ElevatedTryParseArgs_AcceptsValidCleanUninstallManifestInJobsDir()
    {
        var manifestPath = Path.Combine(Paths.JobsDir, "clean-abc123_XYZ.json");
        var args = new[] { "--elevated", "clean-uninstall", "--job", "job_clean_1", "--manifest", manifestPath };

        bool ok = Elevated.TryParseArgs(args, out var cmd, out var err);

        Assert.True(ok, err);
        Assert.NotNull(cmd);
        Assert.Equal(ElevatedVerb.CleanUninstall, cmd!.Verb);
        Assert.Equal(Path.GetFullPath(manifestPath), cmd.ManifestPath);
    }

    [Theory]
    [InlineData(@"C:\Windows\Temp\clean-evil.json", true)]
    [InlineData(@"..\clean-escape.json", true)]
    [InlineData("clean-relative.json", false)]
    [InlineData(@"subdir\clean-nested.json", true)]
    [InlineData("not-clean-prefix.json", true)]
    [InlineData("clean-bad!char.json", true)]
    public void ElevatedTryParseArgs_AndRun_RejectDisallowedManifestPathsWithExitCode2(string candidate, bool combineWithJobsDir)
    {
        var manifestArg = (!combineWithJobsDir || Path.IsPathRooted(candidate))
            ? candidate
            : Path.Combine(Paths.JobsDir, candidate);
        var args = new[] { "--elevated", "clean-uninstall", "--job", "job_clean_bad", "--manifest", manifestArg };

        bool ok = Elevated.TryParseArgs(args, out _, out _);
        Assert.False(ok);

        int exitCode = Elevated.Run(args);
        Assert.Equal(2, exitCode);
    }

    [Theory]
    [InlineData(@"reg:HKCU:SOFTWARE\Microsoft\Windows\CurrentVersion\Run:SampleApp", true)]
    [InlineData(@"reg:HKLM:SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce:SampleApp", true)]
    [InlineData(@"reg:HKLM:SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run:SampleApp", true)]
    [InlineData(@"reg:HKLM:SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System:EnableLUA", false)]
    [InlineData(@"reg:HKLM:SYSTEM\CurrentControlSet\Services\Foo:ImagePath", false)]
    [InlineData(@"reg:HKCU:Software\SampleApp:Setting", false)]
    public void RegistryValueAllowlist_AllowsOnlyRunKeys(string id, bool expected)
    {
        Assert.Equal(expected, CleanUninstaller.IsAllowedRegistryValueId(id));
    }

    [Theory]
    [InlineData(@"regkey:HKLM:SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\7-Zip", true)]
    [InlineData(@"regkey:HKLM:SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\{12345678-1234-1234-1234-1234567890AB}", true)]
    [InlineData(@"regkey:HKCU:Software\UniqueSampleApp", true)]
    [InlineData(@"regkey:HKLM:SOFTWARE\JetBrains\Rider", true)]
    [InlineData(@"regkey:HKLM:SOFTWARE\WOW6432Node\UniqueVendor\UniqueSampleApp", true)]
    [InlineData(@"regkey:HKLM:SOFTWARE\Microsoft", false)]
    [InlineData(@"regkey:HKCU:Software", false)]
    [InlineData(@"regkey:HKLM:SOFTWARE", false)]
    [InlineData(@"regkey:HKLM:SOFTWARE\Microsoft\Windows\CurrentVersion", false)]
    [InlineData(@"regkey:HKLM:SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", false)]
    [InlineData(@"regkey:HKLM:SOFTWARE\Google", false)]
    [InlineData(@"regkey:HKCU:Software\Adobe", false)]
    [InlineData(@"regkey:HKLM:SYSTEM\CurrentControlSet", false)]
    public void RegistryKeyAllowlist_RejectsProtectedRootsAndAcceptsAppKeys(string id, bool expected)
    {
        Assert.Equal(expected, CleanUninstaller.IsAllowedRegistryKeyId(id));
    }

    [Fact]
    public void InspectTarget_FallsBackToWingetOrPortableWhenNoLocalUninstallerExists()
    {
        var wgTarget = CleanUninstaller.InspectTarget(
            name: "NonExistentSampleWingetTool_9911",
            exePath: "",
            publisherHint: "SampleVendor",
            wingetId: "SampleVendor.SampleTool");

        Assert.Equal("winget", wgTarget.AppKind);
        Assert.Equal("SampleVendor.SampleTool", wgTarget.WingetId);
        Assert.Equal("winget uninstall --id SampleVendor.SampleTool -e", wgTarget.UninstallCommand);
        Assert.True(wgTarget.HasUninstallCommand);

        var portableTarget = CleanUninstaller.InspectTarget(
            name: "NonExistentPortableTool_9911",
            exePath: "");

        Assert.Equal("portable", portableTarget.AppKind);
        Assert.Equal("", portableTarget.UninstallCommand);
        Assert.False(portableTarget.HasUninstallCommand);
    }

    [Fact]
    public void ScanResidues_And_CleanResidues_HandlesTempInstallFolderSafely()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "ElauncherTest_" + Guid.NewGuid().ToString("N")[..8]);
        var exePath = Path.Combine(tempRoot, "unique_sample_tool.exe");
        try
        {
            Directory.CreateDirectory(tempRoot);
            File.WriteAllText(exePath, "dummy");

            var target = CleanUninstaller.InspectTarget("UniqueSampleTool_9911", exePath);
            Assert.Equal("portable", target.AppKind);

            var residues = CleanUninstaller.ScanResidues(target);
            var folderResidue = residues.FirstOrDefault(r =>
                r.Kind == "folder" &&
                string.Equals(r.Path.TrimEnd('\\'), tempRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));

            Assert.NotNull(folderResidue);
            Assert.False(folderResidue!.RequiresAdmin);

            var outcomes = CleanUninstaller.CleanResidues(new[] { folderResidue }, target.DisplayName);
            Assert.Single(outcomes);
            Assert.True(outcomes[0].Ok, outcomes[0].Message);
            Assert.False(Directory.Exists(tempRoot));
        }
        finally
        {
            try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }
}
