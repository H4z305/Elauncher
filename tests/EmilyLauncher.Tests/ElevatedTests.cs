using EmilyLauncher.Core;
using Xunit;

namespace EmilyLauncher.Tests;

public sealed class ElevatedTests
{
    [Theory]
    [InlineData("--elevated wu-shield set manual --no-drivers --job job1", ElevatedVerb.WuShieldSet)]
    [InlineData("--elevated wu-shield restore --snapshot 20261222-020500 --job job2", ElevatedVerb.WuShieldRestore)]
    [InlineData("--elevated wu-apply --kb KB5034441,KB5034765 --job job3", ElevatedVerb.WuApply)]
    [InlineData("--elevated pkg-update --source winget --ids 7zip.7zip,Git.Git --job job4", ElevatedVerb.PkgUpdate)]
    [InlineData("--elevated pkg-update --source choco --ids Everything --job job5", ElevatedVerb.PkgUpdate)]
    [InlineData("--elevated restore-point --job job6", ElevatedVerb.RestorePoint)]
    public void TryParseArgs_AcceptsValidAllowlistedCommands(string argLine, ElevatedVerb expectedVerb)
    {
        var args = argLine.Split(' ');
        bool ok = Elevated.TryParseArgs(args, out var cmd, out var err);

        Assert.True(ok, err);
        Assert.NotNull(cmd);
        Assert.Equal(expectedVerb, cmd!.Verb);
    }

    [Theory]
    [InlineData("--elevated pkg-update --source winget --ids x&calc --job t1")]
    [InlineData("--elevated pkg-update --source winget --ids foo;calc.exe --job t1")]
    [InlineData("--elevated pkg-update --source npm --ids lodash --job t1")]
    [InlineData("--elevated wu-shield restore --snapshot ..\\..\\evil --job t1")]
    [InlineData("--elevated wu-shield set bogus --job t1")]
    [InlineData("--elevated unknown-verb --job t1")]
    [InlineData("--elevated pkg-update --source winget --ids 7zip.7zip")]
    [InlineData("--elevated pkg-update --source winget --ids 7zip.7zip --job ../bad")]
    public void TryParseArgs_AndRun_RejectInjectionAndInvalidInputs(string argLine)
    {
        var args = argLine.Split(' ');
        bool ok = Elevated.TryParseArgs(args, out _, out _);
        Assert.False(ok);

        int exitCode = Elevated.Run(args);
        Assert.True(exitCode is 2 or 3);
    }
}
