using EmilyLauncher.Core;
using Xunit;

namespace EmilyLauncher.Tests;

public sealed class GithubLinksTests
{
    [Theory]
    [InlineData("https://github.com/H4z305/Elauncher", true)]
    [InlineData("https://github.com/H4z305/Elauncher/", true)]
    [InlineData("https://github.com/H4z305/Elauncher/releases", true)]
    [InlineData("https://github.com/H4z305/Elauncher/issues/new?title=Test&labels=bug", true)]
    [InlineData("https://github.com/H4z305/Elauncher/../other/repo", false)]
    [InlineData("https://github.com/other/repo", false)]
    [InlineData("http://github.com/H4z305/Elauncher", false)]
    [InlineData("https://evilgithub.com/H4z305/Elauncher", false)]
    [InlineData("https://user@github.com/H4z305/Elauncher", false)]
    [InlineData("https://github.com:8443/H4z305/Elauncher", false)]
    [InlineData("file:///C:/Windows/System32/cmd.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsAllowedRepoUrl_EnforcesStrictRepoAllowlist(string? url, bool expected)
    {
        Assert.Equal(expected, GithubLinks.IsAllowedRepoUrl(url));
    }

    [Fact]
    public void SafeOsSummary_ContainsNoUserProfilePath()
    {
        var summary = GithubLinks.SafeOsSummary();
        Assert.Contains("Windows", summary);
        Assert.Contains("Build", summary);
        Assert.DoesNotContain("\\Users\\", summary);
        Assert.DoesNotContain(":\\", summary);
    }
}
