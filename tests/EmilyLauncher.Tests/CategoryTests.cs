using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmilyLauncher.Modules.Scanner;
using Xunit;

namespace EmilyLauncher.Tests;

/// <summary>Real programs and what they are, plus names and folders that used to lead the old rules astray.</summary>
public sealed class CategoryTests
{
    private static string Fixture(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "tests", "fixtures"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "tests", "fixtures", name);
    }

    private static List<string[]> Table() => File.ReadAllLines(Fixture("programs.txt"))
        .Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split('\t')).ToList();

    [Fact]
    public void EveryProgramInTheTable_GetsItsCategory()
    {
        var table = Table();
        Assert.True(table.Count >= 150, $"only {table.Count} programs");
        Assert.All(table, r => Assert.Equal(6, r.Length));
        var wrong = table.Select(r =>
        {
            bool store = r[3].Contains('!');
            var v = Categorizer.Judge(new ProgramFacts(r[0], r[1], "", r[4], r[2], store ? null : r[3], store ? r[3] : null));
            return v.Cat == r[5] ? null : $"{r[0]} ({r[1]}): expected {r[5]}, got {v.Cat} because of {v.Why}";
        }).Where(x => x is not null).ToList();
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public void KnownPrograms_AreSortedAndUnique_AndUseRealCategories()
    {
        var text = File.ReadAllText(Path.Combine(Path.GetDirectoryName(Fixture("x"))!, "..", "..", "Modules", "Scanner", "Data", "known-programs.txt"));
        var (programs, words, helperWords) = KnownPrograms.Parse(text);
        Assert.True(programs.Count > 700);
        Assert.NotEmpty(helperWords);
        var allowed = Categorizer.All.Append(KnownPrograms.Helpers).ToHashSet();
        Assert.All(programs, p => Assert.Contains(p.Cat, allowed));
        Assert.All(words, w => Assert.Contains(w.Item2, allowed));

        foreach (var group in programs.GroupBy(p => p.Cat))
        {
            var names = group.Select(p => p.Name.ToLowerInvariant()).ToList();
            Assert.Equal(names.Order(StringComparer.Ordinal), names);
        }
        void Unique(IEnumerable<string> keys) => Assert.Empty(keys.GroupBy(k => k, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key));
        Unique(programs.SelectMany(p => p.AlsoCalled.Prepend(p.Name).Select(KnownPrograms.Key).Distinct()));
        Unique(programs.SelectMany(p => p.Exes));
        Unique(programs.SelectMany(p => p.Ids));
    }

    [Theory]
    [InlineData("Microsoft Visual C++ 2013 Redistributable (x64) - 12.0.40664", true)]
    [InlineData("Microsoft Windows Desktop Runtime - 10.0.1 (x64)", true)]
    [InlineData("Microsoft Edge WebView2 Runtime", true)]
    [InlineData("Uninstall Foo", true)]
    [InlineData("Acme Printer Driver", true)]
    [InlineData("Foo Release Notes", true)]
    [InlineData("Revo Uninstaller", false)]
    [InlineData("Driver Booster 12", false)]
    [InlineData("Uninstalled Memories", false)]
    public void RuntimesDriversAndUninstallers_AreHelpers(string name, bool helper) =>
        Assert.Equal(helper, Categorizer.Judge(new ProgramFacts(name)).Helper);

    [Fact]
    public void AFilesOwnNameAndPublisher_DecideWhenTheShortcutSaysNothing()
    {
        // A program that is certainly here and says who it is.
        var notepad = Path.Combine(Environment.SystemDirectory, "charmap.exe");
        var v = Categorizer.Judge(new ProgramFacts("My letters", notepad));
        Assert.Equal("Utilities", v.Cat);
        Assert.Contains(v.Why, new[] { "file", "exe" });
    }

    [Fact]
    public void Scan_KeepsCommandLineToolsApart_AndSuggestsOnlyWhatAPersonOpens()
    {
        ProgramRecord R(string name, string exe, string kind, string source, string? aumid = null, string args = "") =>
            new("", name, "", exe, args, kind, [source], null, aumid, "", []);
        var all = ProgramScanner.MergeAndCategorize(
        [
            R("Obsidian", @"C:\Apps\Obsidian.exe", "app", "startmenu"),
            R("ripgrep", @"C:\Tools\rg.exe", "cli", "cli"),
            R("Vulkan Runtime", @"C:\V\vk.exe", "app", "registry"),
            R("Calculator", @"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", "store", "appx", "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"),
            R("Mail App", @"C:\Program Files\B\proxy.exe", "app", "startmenu", args: "--app-id=aaa"),
            R("Map App", @"C:\Program Files\B\proxy.exe", "app", "startmenu", args: "--app-id=bbb"),
        ]);
        ProgramRecord Of(string name) => all.Single(r => r.Name == name);
        Assert.Equal(Categorizer.CommandLine, Of("ripgrep").SuggestedCat);
        Assert.False(Of("ripgrep").Suggested);
        Assert.True(Of("Vulkan Runtime").Helper);
        Assert.False(Of("Vulkan Runtime").Suggested);
        Assert.False(Of("Calculator").Suggested);
        Assert.True(Of("Obsidian").Suggested);
        Assert.Equal("--app-id=bbb", Of("Map App").Args);   // two web apps of one browser stay two
    }
}
