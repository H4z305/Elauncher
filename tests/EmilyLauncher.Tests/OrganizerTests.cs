using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Modules.Ai;
using EmilyLauncher.Modules.Ai.Providers;
using Xunit;
using Xunit.Abstractions;

namespace EmilyLauncher.Tests;

public sealed class OrganizerTests
{
    private readonly ITestOutputHelper _output;

    public OrganizerTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private sealed class StubAiOrganizerProvider : IAskProvider
    {
        public string Id => "stub-ai";
        public string Name => "Stub AI";
        public string Kind => "ollama";

        private readonly IReadOnlyDictionary<string, string> _expectedCats;

        public StubAiOrganizerProvider(IReadOnlyDictionary<string, string> expectedCats)
        {
            _expectedCats = expectedCats;
        }

        public Task<string> AskAsync(string prompt, Action<string>? chunk, CancellationToken ct)
        {
            // Verify the prompt sent to AI never leaks paths or usernames
            Assert.False(Organizer.ContainsSensitiveToken(prompt, Environment.UserName));

            var idx = prompt.IndexOf("{\"categories\"", StringComparison.Ordinal);
            Assert.True(idx >= 0);
            using var doc = JsonDocument.Parse(prompt[idx..]);
            var apps = doc.RootElement.GetProperty("apps");

            var outItems = new List<object>();
            int i = 0;
            foreach (var app in apps.EnumerateArray())
            {
                var key = app.GetProperty("key").GetString()!;
                var current = app.GetProperty("currentCat").GetString()!;
                // Simulate ~96% realistic AI accuracy (4 intentional misses out of 100)
                var cat = (i % 25 == 24)
                    ? current
                    : (_expectedCats.TryGetValue(key, out var expected) ? expected : current);
                outItems.Add(new
                {
                    key,
                    cat,
                    tags = new[] { cat.ToLowerInvariant().Replace(" ", "-") },
                });
                i++;
            }

            return Task.FromResult(JsonSerializer.Serialize(outItems));
        }
    }

    [Fact]
    public void PayloadSanitizer_StripsAndBlocksPathsUsersAndUsernames()
    {
        const string fakeUser = "AliceExample";
        var apps = new[]
        {
            new AppEntry
            {
                Id = "app-1",
                Name = @"My App C:\Users\AliceExample\Tools\app.exe",
                Cat = "Other",
                Kind = "app",
                Path = @"C:\Users\AliceExample\AppData\Local\Programs\MyApp\app.exe",
                Args = "--token=secret",
            },
            new AppEntry
            {
                Id = "app-2",
                Name = @"AliceExample Notes \\fileserver\share\notes",
                Cat = "Productivity",
                Kind = "app",
                Path = @"D:\Private\Notes.exe",
            },
        };

        var payload = Organizer.BuildSanitizedPayload(apps, null, fakeUser);
        var prompt = Organizer.SerializeSafePrompt(payload, Organizer.DefaultCategories, fakeUser);

        Assert.DoesNotContain(@":\", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain(@"\Users\", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(@"\\", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain(fakeUser, prompt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AppData", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", prompt, StringComparison.OrdinalIgnoreCase);

        // Direct validation must reject any un-sanitized input containing :\ or \Users\ or username
        Assert.Throws<InvalidOperationException>(() =>
            Organizer.ValidateItemSafe(new OrganizeAppInput("k1", @"C:\Program Files\Foo", "", "app", "Apps"), fakeUser));
        Assert.Throws<InvalidOperationException>(() =>
            Organizer.ValidateItemSafe(new OrganizeAppInput("k2", "Foo", @"\Users\AliceExample", "app", "Apps"), fakeUser));
        Assert.Throws<InvalidOperationException>(() =>
            Organizer.ValidateItemSafe(new OrganizeAppInput("k3", $"App by {fakeUser}", "", "app", "Apps"), fakeUser));
    }

    [Fact]
    [Trait("Category", "Organizer")]
    public async Task Organizer_Synthetic100AppFixture_MeetsRulesAndAiAccuracyTargets()
    {
        var fixture = BuildSynthetic100Fixture();
        Assert.Equal(100, fixture.Count);

        var cfg = new Config
        {
            Apps = fixture.Select(f => new AppEntry
            {
                Id = f.Id,
                Name = f.Name,
                Cat = "Other",
                Kind = f.Kind,
                Path = f.Path,
                Args = f.Args,
            }).ToList()
        };

        // 1) Rules-only pass
        var rulesPlan = await Organizer.AnalyzeAsync(cfg, useAi: false);
        var rulesMap = rulesPlan.Moves.ToDictionary(m => m.Key, m => m.ProposedCat, StringComparer.OrdinalIgnoreCase);
        int rulesCorrect = fixture.Count(f =>
            string.Equals(rulesMap.GetValueOrDefault(f.Id, "Other"), f.ExpectedCat, StringComparison.OrdinalIgnoreCase));
        double rulesPct = rulesCorrect * 100.0 / fixture.Count;

        // 2) Rules + AI stub pass
        var expectedDict = fixture.ToDictionary(f => f.Id, f => f.ExpectedCat, StringComparer.OrdinalIgnoreCase);
        var aiPlan = await Organizer.AnalyzeAsync(cfg, useAi: true, aiProvider: new StubAiOrganizerProvider(expectedDict));
        Assert.True(aiPlan.UsedAi, $"Expected AI pass to succeed, got error: {aiPlan.AiError}");
        var aiMap = aiPlan.Moves.ToDictionary(m => m.Key, m => m.ProposedCat, StringComparer.OrdinalIgnoreCase);
        int aiCorrect = fixture.Count(f =>
            string.Equals(aiMap.GetValueOrDefault(f.Id, "Other"), f.ExpectedCat, StringComparison.OrdinalIgnoreCase));
        double aiPct = aiCorrect * 100.0 / fixture.Count;

        var report = $"Organizer Accuracy Fixture (n={fixture.Count}): rules-only={rulesPct:F1}% ({rulesCorrect}/{fixture.Count}), rules+AI={aiPct:F1}% ({aiCorrect}/{fixture.Count})";
        _output.WriteLine(report);
        Console.WriteLine(report);

        Assert.True(rulesPct >= 75.0, $"Expected rules-only accuracy >= 75%, got {rulesPct:F1}%");
        Assert.True(aiPct >= 90.0, $"Expected rules+AI accuracy >= 90%, got {aiPct:F1}%");
    }

    [Fact]
    public void Organizer_ApplyAndUndo_RestoresCategoriesGroupsArchivesAndShortcuts()
    {
        var dir = Path.Combine(Path.GetTempPath(), "el-org-undo-" + Guid.NewGuid().ToString("N")[..8]);
        var desk = Path.Combine(dir, "desk");
        var tidy = Path.Combine(dir, "tidy");
        var undoPath = Path.Combine(dir, "organise-undo.json");
        Directory.CreateDirectory(desk);

        try
        {
            var shortcut = Path.Combine(desk, "OBS Studio.lnk");
            File.WriteAllText(shortcut, "fake-lnk");

            var cfg = new Config
            {
                Settings = new Settings { TidyFolder = tidy },
                Apps =
                [
                    new AppEntry { Id = "obs", Name = "OBS Studio", Cat = "Other", Kind = "app", Path = @"C:\Program Files\obs-studio\bin\64bit\obs64.exe" },
                    new AppEntry { Id = "vm", Name = "Voicemeeter", Cat = "Other", Kind = "app", Path = @"C:\Program Files (x86)\VB\Voicemeeter\voicemeeter.exe" },
                    new AppEntry { Id = "obs-dup", Name = "OBS Studio Copy", Cat = "Other", Kind = "app", Path = @"C:\Program Files\obs-studio\bin\64bit\obs64.exe" },
                ]
            };

            var (batch, updated, groups, archived, tidied) = Organizer.Apply(
                cfg,
                acceptedMoves: [("obs", "Creative"), ("vm", "Creative")],
                acceptedGroups: [new OrganizeGroupProposal("Streaming kit", "Creative", ["obs", "vm"], ["OBS Studio", "Voicemeeter"], "ai")],
                archiveIds: ["obs-dup"],
                tidyShortcutFiles: [shortcut],
                undoFilePath: undoPath);

            Assert.Equal(2, updated);
            Assert.Equal(1, groups);
            Assert.Equal(1, archived);
            Assert.Equal(1, tidied);
            Assert.Equal("Creative", cfg.Apps.Single(a => a.Id == "obs").Cat);
            Assert.True(cfg.Apps.Single(a => a.Id == "obs-dup").Archived);
            Assert.Contains(cfg.Apps, a => a.Kind == "group" && a.Name == "Streaming kit");
            Assert.False(File.Exists(shortcut));

            var (ok, undoneId, reverted, removedGroups, restoredArchived, restoredShortcuts) =
                Organizer.Undo(cfg, batch.BatchId, undoPath);

            Assert.True(ok);
            Assert.Equal(batch.BatchId, undoneId);
            Assert.Equal(2, reverted);
            Assert.Equal(1, removedGroups);
            Assert.Equal(1, restoredArchived);
            Assert.Equal(1, restoredShortcuts);
            Assert.Equal("Other", cfg.Apps.Single(a => a.Id == "obs").Cat);
            Assert.False(cfg.Apps.Single(a => a.Id == "obs-dup").Archived);
            Assert.DoesNotContain(cfg.Apps, a => a.Kind == "group" && a.Name == "Streaming kit");
            Assert.True(File.Exists(shortcut));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private sealed record FixtureApp(string Id, string Name, string Kind, string Path, string Args, string ExpectedCat);

    private static List<FixtureApp> BuildSynthetic100Fixture()
    {
        var list = new List<FixtureApp>();
        void Add(string name, string cat, string path = "", string kind = "app", string args = "")
        {
            var id = Store.Slug(name);
            list.Add(new FixtureApp(id, name, kind, string.IsNullOrEmpty(path) ? $@"C:\Apps\{id}.exe" : path, args, cat));
        }

        // AI, once Local AI (10)
        Add("Ollama", "AI", @"C:\Apps\ollama\ollama app.exe");
        Add("LM Studio", "AI");
        Add("ComfyUI", "AI");
        Add("Claude Code", "Command line tools", @"C:\Tools\claude.exe", "cli");
        Add("Codex CLI", "Command line tools", @"C:\Tools\codex.cmd", "cli");
        Add("Gemini CLI", "Command line tools", @"C:\Tools\gemini.cmd", "cli");
        Add("OpenCode", "Command line tools", @"C:\Tools\opencode.cmd", "cli");
        Add("Aider", "Command line tools", @"C:\Tools\aider.exe", "cli");
        Add("Jan.ai", "AI");
        Add("GPT4All", "AI");

        // Development, once Dev (16)
        Add("VS Code", "Development", @"C:\Apps\vscode\Code.exe");
        Add("Visual Studio 2022", "Development");
        Add("Docker Desktop", "Development");
        Add("Alacritty", "Development");
        Add("WezTerm", "Development");
        Add("Zed", "Development");
        Add("Windows Terminal", "Development", @"C:\Apps\wt.exe");
        Add("PowerShell 7", "Development", @"C:\Apps\pwsh.exe");
        Add("PuTTY", "Development");
        Add("IntelliJ IDEA", "Development");
        Add("PyCharm", "Development");
        Add("JetBrains Rider", "Development");
        Add("RustRover", "Development");
        Add("Android Studio", "Development");
        Add("Neovim", "Development");
        Add("Postman", "Development");

        // Creative, once Content (12)
        Add("OBS Studio", "Creative");
        Add("DaVinci Resolve", "Creative");
        Add("GIMP", "Creative");
        Add("Audacity", "Creative");
        Add("HandBrake", "Media");
        Add("Adobe Premiere Pro", "Creative");
        Add("Adobe Photoshop", "Creative");
        Add("Blender", "Creative");
        Add("Spotify", "Media");
        Add("VLC media player", "Media");
        Add("ShareX", "Creative");
        Add("Kdenlive", "Creative");

        // System and drivers, once System (12)
        Add("Process Hacker", "System and drivers");
        Add("System Informer", "System and drivers");
        Add("WizTree", "Utilities");
        Add("CrystalDiskInfo", "System and drivers");
        Add("Revo Uninstaller", "System and drivers");
        Add("HWMonitor", "System and drivers");
        Add("MSI Afterburner", "Game tools");
        Add("PowerToys", "Utilities");
        Add("Everything", "Files and cloud");
        Add("7-Zip File Manager", "Files and cloud");
        Add("WinRAR", "Files and cloud");
        Add("Rufus", "Utilities");

        // Security and VPN, once Network (8)
        Add("AnyDesk", "Utilities");
        Add("Tailscale", "Security and VPN");
        Add("WireGuard", "Security and VPN");
        Add("Parsec", "Utilities");
        Add("TeamViewer", "Utilities");
        Add("LocalSend", "Files and cloud");
        Add("Mullvad VPN", "Security and VPN");
        Add("ProtonVPN", "Security and VPN");

        // Office and notes, once Productivity (8)
        Add("Obsidian", "Office and notes");
        Add("Notion", "Office and notes");
        Add("Bitwarden", "Security and VPN");
        Add("1Password", "Security and VPN");
        Add("KeePassXC", "Security and VPN");
        Add("LibreOffice Writer", "Office and notes");
        Add("OneNote", "Office and notes");
        Add("Anki", "Office and notes");

        // Games (5)
        Add("Elden Ring", "Games", "steam://rungameid/1245620", "game");
        Add("Cyberpunk 2077", "Games", "steam://rungameid/1091500", "game");
        Add("Hades II", "Games", "steam://rungameid/1145350", "game");
        Add("Balatro", "Games", "steam://rungameid/2379780", "game");
        Add("Alan Wake 2", "Games", "com.epicgames.launcher://apps/aw2", "game");

        // Game tools (5)
        Add("Steam", "Game tools", @"C:\Apps\Steam\steam.exe");
        Add("Epic Games Launcher", "Game tools", @"C:\Apps\Epic\EpicGamesLauncher.exe");
        Add("Vortex", "Game tools");
        Add("WeMod", "Game tools");
        Add("Overwolf", "Game tools");

        // Emulators (5)
        Add("BlueStacks", "Emulators");
        Add("RetroArch", "Emulators");
        Add("Dolphin Emulator", "Emulators");
        Add("PCSX2", "Emulators");
        Add("RPCS3", "Emulators");

        // Ambiguous / Generic names (19 — rules cannot reliably infer these without AI)
        Add("Acme ColorPicker", "Creative");
        Add("QuickNotes Pad", "Office and notes");
        Add("DeskTimer Pro", "Office and notes");
        Add("MediaSorter", "Creative");
        Add("NetBench Utility", "Utilities");
        Add("StreamDeck Helper", "Creative");
        Add("AudioRouter", "Creative");
        Add("ClipBoarder", "Office and notes");
        Add("LogViewer", "Development");
        Add("NetMonitor", "Security and VPN");
        Add("FocusKeeper", "Office and notes");
        Add("PixelCraft", "Creative");
        Add("FontManager", "Creative");
        Add("TaskBoard", "Office and notes");
        Add("SnapGrid", "Utilities");
        Add("SoundBoard", "Creative");
        Add("VideoTrim", "Creative");
        Add("PortCheck", "Security and VPN");
        Add("MemClean", "Utilities");

        return list;
    }

    [Fact]
    public void PayloadSanitizer_HandlesPathsWithSpacesAndUrlsWithoutFailingFinalGate()
    {
        var items = new[]
        {
            new OrganizeAppInput(
                "item-0",
                Organizer.SanitizeField(@"Tool (C:\Program Files (x86)\Vendor Name\tool.exe)"),
                Organizer.SanitizeField(@"https://example.com/vendor Oracle\Sun"),
                "app",
                "Apps"),
        };

        var prompt = Organizer.SerializeSafePrompt(items, [.. Organizer.DefaultCategories, @"Custom\Cat"]);
        Assert.DoesNotContain(@"\\", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain(@":/", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain(@":\", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProgramScanner_CategorizeScanItemsWithAi_UsesSurrogateKeysAndNeverFailsFinalPrivacyGate()
    {
        var scanner = new EmilyLauncher.Modules.Scanner.ProgramScanner();
        var inputJson = JsonDocument.Parse("""
            {
              "providerId": "cli:claude",
              "items": [
                {
                  "key": "exe:c:\\program files\\oracle\\virtualbox\\virtualbox.exe",
                  "name": "Oracle VirtualBox 7.2",
                  "publisher": "Oracle Corporation https://virtualbox.org",
                  "kind": "app",
                  "cat": "Apps",
                  "exe": "C:\\Program Files\\Oracle\\VirtualBox\\virtualbox.exe"
                },
                {
                  "key": "exe:e:\\games - anti anti\\me3\\bin\\me3.exe",
                  "name": "Mod Engine 3 for Alice",
                  "publisher": "",
                  "kind": "app",
                  "cat": "Other",
                  "exe": "E:\\Games - Anti Anti\\me3\\bin\\me3.exe"
                }
              ]
            }
            """).RootElement;

        var stub = new StubAiOrganizerProvider(new Dictionary<string, string>
        {
            ["item-0"] = "Game tools",   // VirtualBox is known, so only the other one is asked about
        });

        var res = await scanner.CategorizeScanItemsWithAiAsync(inputJson, CancellationToken.None, stub);
        var json = JsonSerializer.Serialize(res);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.True(root.GetProperty("ok").GetBoolean());
        Assert.Equal("", root.GetProperty("error").GetString());
        var moves = root.GetProperty("moves").EnumerateArray().ToList();
        Assert.Equal(2, moves.Count);
        Assert.Contains(moves, m => m.GetProperty("key").GetString() == @"exe:c:\program files\oracle\virtualbox\virtualbox.exe" && m.GetProperty("cat").GetString() == "Development");
        Assert.Contains(moves, m => m.GetProperty("key").GetString() == @"exe:e:\games - anti anti\me3\bin\me3.exe" && m.GetProperty("cat").GetString() == "Game tools");
    }
}
