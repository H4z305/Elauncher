using System.Linq;
using EmilyLauncher.Modules.Scanner.Sources;
using Xunit;

namespace EmilyLauncher.Tests;

public sealed class WingetSourceTests
{
    [Fact]
    public void ParseOutput_StandardWingetListFixture_ParsesIdsAndMsixAumid()
    {
        const string fixture =
            "   - \r   \\ \r   | \rName                                    Id                                        Version          Available    Source\n" +
            "-------------------------------------------------------------------------------------------------------------------------------\n" +
            "7-Zip 25.01 (x64)                       7zip.7zip                                 25.01            26.06        winget\n" +
            "Alacritty                               Alacritty.Alacritty                       0.17.0                        winget\n" +
            "Topgrade                                topgrade-rs.topgrade                      16.0.2                        winget\n" +
            "Krokiet                                 qarmin.krokiet                            9.0.0                         winget\n" +
            "dust                                    bootandy.dust                             1.2.8                         winget\n" +
            "yazi                                    sxyazi.yazi                               25.5.31                       winget\n" +
            "Windows Terminal                        MSIX\\Microsoft.WindowsTerminal_1.21.0_x64__8wekyb3d8bbwe 1.21.0\n" +
            "3uTools                                 ARP\\Machine\\X86\\3uTools9_x64              9.09.008\n";

        var items = WingetSource.ParseOutput(fixture);

        Assert.Equal(8, items.Count);
        Assert.Equal("7zip.7zip", items.First(i => i.Name.StartsWith("7-Zip")).WingetId);
        Assert.Equal("Alacritty.Alacritty", items.First(i => i.Name == "Alacritty").WingetId);
        Assert.Equal("topgrade-rs.topgrade", items.First(i => i.Name == "Topgrade").WingetId);
        Assert.Equal("qarmin.krokiet", items.First(i => i.Name == "Krokiet").WingetId);
        Assert.Equal("bootandy.dust", items.First(i => i.Name == "dust").WingetId);
        Assert.Equal("sxyazi.yazi", items.First(i => i.Name == "yazi").WingetId);

        var wt = items.First(i => i.Name == "Windows Terminal");
        Assert.Equal("store", wt.Kind);
        Assert.Equal("Microsoft.WindowsTerminal_8wekyb3d8bbwe", wt.Aumid);
    }

    [Fact]
    public void ParseOutput_LocalizedHeadersAndWideGlyphBoundary_ParsesCleanly()
    {
        const string fixture =
            "الاسم                                   المعرّف                         الإصدار        المصدر\n" +
            "---------------------------------------------------------------------------------------------\n" +
            "Zed Editor                              ZedIndustries.Zed               0.175.0        winget\n" +
            "Long App Name With Truncation…         Example.LongApp                 1.0.0          winget\n";

        var items = WingetSource.ParseOutput(fixture);

        Assert.Equal(2, items.Count);
        Assert.Equal("ZedIndustries.Zed", items[0].WingetId);
        Assert.Equal("Example.LongApp", items[1].WingetId);
    }

    [Fact]
    public void ParseOutput_EmptyOrNoSeparator_ReturnsEmpty()
    {
        Assert.Empty(WingetSource.ParseOutput(""));
        Assert.Empty(WingetSource.ParseOutput("No installed package found matching input criteria."));
    }
}
