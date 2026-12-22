using System;
using System.Collections.Generic;
using System.IO;
using EmilyLauncher.Core;
using Xunit;

namespace EmilyLauncher.Tests;

public sealed class S5SettingsAndLayoutsTests
{
    [Fact]
    public void ProfileBundle_ExportExcludesCatalogPathsAndSecrets_ImportPreservesTargetCatalog()
    {
        const string secretValue = "sk-live-secret-token-should-never-export";
        const string appPath = @"C:\PrivateTools\MySecretApp\secret-app.exe";
        const string tidyDir = @"C:\Users\Alice\PrivateTidy";
        const string capDir = @"C:\Users\Alice\PrivateNotes";
        const string wsRoot = @"C:\Users\Alice\SecretWorkspace";
        const string packPath = @"C:\Users\Alice\packs\custom.pack.json";
        const string endpointUrl = "https://private-llm.internal.local/v1";

        var source = new Config
        {
            Settings = new Settings
            {
                Language = "ar",
                HideOnBlur = false,
                CloseAfterLaunch = false,
                View = "list",
                Accent = "cyan",
                Backdrop = "acrylic",
                Hotkey = "Ctrl+Alt+Space",
                CaptureHotkey = "Ctrl+Shift+KeyN",
                TidyFolder = tidyDir,
                CaptureFolder = capDir,
                UpdateFeed = @"C:\Feeds\latest.json",
                OnboardCliPath = @"C:\Tools\onboard.exe",
                ScannerRoots = [wsRoot],
                Theme = new ThemeSettings
                {
                    Preset = "paper",
                    AccentHex = "#125588",
                    Backdrop = "acrylic",
                    Density = "comfortable",
                    UiFont = "Cairo",
                    MonoFont = "Cascadia Code",
                    Scale = 1.1,
                    Radius = 8,
                },
                Keymap = new Dictionary<string, string>
                {
                    ["global:summon"] = "Ctrl+Alt+Space",
                    ["layout:coding"] = "Ctrl+Alt+Digit1",
                    ["app:add"] = "Ctrl+Shift+KeyA",
                },
                Layouts =
                [
                    new SavedLayout
                    {
                        Id = "coding",
                        Name = "Coding Split",
                        Items =
                        [
                            new SavedLayoutItem
                            {
                                Ref = "vs-code",
                                Placement = new Placement { Monitor = 0, X = 0, Y = 0, W = 0.5, H = 1, Maximize = false },
                            },
                        ],
                    },
                ],
                Profiles =
                [
                    new Profile
                    {
                        Id = "deep-work",
                        Name = "Deep Work",
                        Pins = ["vs-code"],
                        HideCats = ["Games"],
                        Theme = new ThemeSettings { Preset = "high-contrast", Backdrop = "solid" },
                        Layout = "coding",
                    },
                ],
                Ai = new AiSettings
                {
                    DefaultAsk = "ollama",
                    DeepAsk = "custom-ai",
                    WorkspaceRoot = wsRoot,
                    LastPlanId = "plan-123",
                    Providers =
                    [
                        new AiEndpoint { Id = "custom-ai", Kind = "openai", Name = "Private LLM", Endpoint = endpointUrl, Model = "llama3" },
                    ],
                },
                Packs =
                [
                    new PackRef { Id = "custom", Path = packPath, Sha256 = "abc123", Enabled = true },
                ],
            },
            Apps =
            [
                new AppEntry { Id = "secret-app", Name = "Secret App", Cat = "Dev", Kind = "app", Path = appPath },
            ],
            Usage = new Dictionary<string, UsageEntry>
            {
                ["secret-app"] = new UsageEntry { Count = 42, Last = 1700000000 },
            },
            KnownStart = ["Secret App"],
        };

        // Also store a DPAPI secret to ensure ProfileBundle never pulls from Secrets
        var tmpDir = Path.Combine(Path.GetTempPath(), "el-prof-test-" + Guid.NewGuid().ToString("N")[..8]);
        var secretsPath = Path.Combine(tmpDir, "secrets.bin");
        try
        {
            Secrets.Set("ai:custom-ai", secretValue, secretsPath);

            var exported = ProfileBundle.ExportJson(source);

            Assert.Contains(ProfilePackage.SupportedSchema, exported);
            Assert.DoesNotContain(secretValue, exported, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("secret-app", exported, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("PrivateTools", exported, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("PrivateTidy", exported, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("PrivateNotes", exported, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SecretWorkspace", exported, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("custom.pack.json", exported, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(endpointUrl, exported, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("plan-123", exported, StringComparison.OrdinalIgnoreCase);

            // Import into a separate target config and verify target catalog/paths are preserved
            var target = new Config
            {
                Settings = new Settings
                {
                    TidyFolder = @"D:\TargetTidy",
                    CaptureFolder = @"D:\TargetNotes",
                    Packs = [new PackRef { Id = "target-pack", Path = @"D:\target.pack.json", Sha256 = "def456" }],
                    Ai = new AiSettings
                    {
                        WorkspaceRoot = @"D:\TargetWorkspace",
                        Providers = [new AiEndpoint { Id = "target-ep", Endpoint = "http://127.0.0.1:8080/v1" }],
                    },
                },
                Apps = [new AppEntry { Id = "target-app", Name = "Target App", Path = @"D:\Apps\target.exe" }],
                Usage = new Dictionary<string, UsageEntry> { ["target-app"] = new UsageEntry { Count = 7, Last = 123 } },
            };

            ProfileBundle.ImportJson(target, exported);

            // Imported profile fields applied
            Assert.Equal("ar", target.Settings.Language);
            Assert.Equal("paper", target.Settings.Theme.Preset);
            Assert.Equal("#125588", target.Settings.Theme.AccentHex);
            Assert.Equal("Cairo", target.Settings.Theme.UiFont);
            Assert.Equal(1.1, target.Settings.Theme.Scale, 2);
            Assert.Equal(8, target.Settings.Theme.Radius);
            Assert.Equal("Ctrl+Alt+Space", target.Settings.Hotkey);
            Assert.Equal("Ctrl+Alt+Digit1", target.Settings.Keymap["layout:coding"]);
            Assert.Single(target.Settings.Layouts);
            Assert.Equal("Coding Split", target.Settings.Layouts[0].Name);
            var importedProf = Assert.Single(target.Settings.Profiles);
            Assert.Equal("high-contrast", importedProf.Theme?.Preset);
            Assert.Equal("coding", importedProf.Layout);

            // Target catalog, paths, packs, and endpoints untouched
            Assert.Equal(@"D:\TargetTidy", target.Settings.TidyFolder);
            Assert.Equal(@"D:\TargetNotes", target.Settings.CaptureFolder);
            Assert.Equal(@"D:\TargetWorkspace", target.Settings.Ai.WorkspaceRoot);
            Assert.Single(target.Settings.Packs);
            Assert.Equal("target-pack", target.Settings.Packs[0].Id);
            Assert.Single(target.Settings.Ai.Providers);
            Assert.Equal("target-ep", target.Settings.Ai.Providers[0].Id);
            Assert.Single(target.Apps);
            Assert.Equal("target-app", target.Apps[0].Id);
            Assert.Equal(7, target.Usage["target-app"].Count);

            // Rejects invalid schema
            Assert.Throws<InvalidDataException>(() => ProfileBundle.Parse("{\"schema\":\"wrong/1\"}"));
        }
        finally
        {
            try { Directory.Delete(tmpDir, true); } catch { }
        }
    }

    [Fact]
    public void SavedLayout_PersistenceAndValidation_WorkCleanly()
    {
        var prevData = Environment.GetEnvironmentVariable("ELAUNCHER_DATA");
        var dir = Path.Combine(Path.GetTempPath(), "el-layout-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            Environment.SetEnvironmentVariable("ELAUNCHER_DATA", dir);

            var valid = new SavedLayout
            {
                Id = "dual-ide",
                Name = "Dual IDE",
                Items =
                [
                    new SavedLayoutItem
                    {
                        Ref = "vs-code",
                        Placement = new Placement { Monitor = 0, X = 0, Y = 0, W = 0.5, H = 1, Maximize = false },
                    },
                    new SavedLayoutItem
                    {
                        Ref = "terminal",
                        Placement = new Placement { Monitor = 0, X = 0.5, Y = 0, W = 0.5, H = 1, Maximize = false },
                    },
                ],
            };

            var (ok, err) = Layout.ValidateSavedLayout(valid);
            Assert.True(ok, err);

            var cfg = new Config();
            cfg.Settings.Layouts.Add(valid);
            cfg.Settings.Profiles.Add(new Profile
            {
                Id = "dev",
                Name = "Dev",
                Layout = "dual-ide",
                Theme = new ThemeSettings { Preset = "graphite", Density = "compact" },
            });

            Assert.True(Store.Save(cfg));
            var reloaded = Store.Load();
            var lay = Assert.Single(reloaded.Settings.Layouts);
            Assert.Equal("dual-ide", lay.Id);
            Assert.Equal("Dual IDE", lay.Name);
            Assert.Equal(2, lay.Items.Count);
            Assert.Equal(0.5, lay.Items[1].Placement!.X, 3);
            var prof = Assert.Single(reloaded.Settings.Profiles);
            Assert.Equal("dual-ide", prof.Layout);
            Assert.Equal("graphite", prof.Theme?.Preset);

            // Validation rejects bad layouts
            Assert.False(Layout.ValidateSavedLayout(new SavedLayout { Name = "", Items = valid.Items }).Ok);
            Assert.False(Layout.ValidateSavedLayout(new SavedLayout { Name = "Empty", Items = [] }).Ok);
            Assert.False(Layout.ValidateSavedLayout(new SavedLayout
            {
                Name = "BadCoords",
                Items = [new SavedLayoutItem { Ref = "app1", Placement = new Placement { X = -0.1, Y = 0, W = 0.5, H = 0.5 } }],
            }).Ok);
            Assert.False(Layout.ValidateSavedLayout(new SavedLayout
            {
                Name = "ZeroWidth",
                Items = [new SavedLayoutItem { Ref = "app1", Placement = new Placement { X = 0, Y = 0, W = 0, H = 0.5 } }],
            }).Ok);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ELAUNCHER_DATA", prevData);
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void EditionKey_RoundtripsSealedBrandingAndRejectsWrongKeys()
    {
        const string key = "SYNTH-KEY-1234";
        var expected = new EditionBranding("Private Brand", "priv", "Private Brand");
        var blob = EditionKey.Seal(key, expected);

        Assert.DoesNotContain("Private Brand", blob, StringComparison.OrdinalIgnoreCase);
        Assert.True(EditionKey.TryUnseal(key.ToLowerInvariant(), blob, out var actual));
        Assert.NotNull(actual);
        Assert.Equal("Private Brand", actual!.BrandName);
        Assert.Equal("priv", actual.Wordmark);
        Assert.False(EditionKey.TryUnseal("WRONG-KEY", blob, out _));
    }

    [Fact]
    public void CurrencyRates_ConvertsAcrossBaselineRatesAccurately()
    {
        var snap = CurrencyRates.GetCachedOrBaseline(Path.Combine(Path.GetTempPath(), "nonexistent-cur-" + Guid.NewGuid().ToString("N") + ".json"));
        Assert.True(CurrencyRates.TryConvert(100, "USD", "SAR", snap, out var sar));
        Assert.Equal(375.0, sar, 2);
        Assert.True(CurrencyRates.TryConvert(375, "SAR", "USD", snap, out var usd));
        Assert.Equal(100.0, usd, 2);
        Assert.False(CurrencyRates.TryConvert(10, "USD", "INVALID", snap, out _));
    }

    [Fact]
    public void TaskbarAndCloseDefaults_PersistThroughProfileBundle()
    {
        var s = new Settings();
        Assert.True(s.ShowInTaskbar);
        Assert.Equal("tray", s.CloseAction);
        Assert.False(s.HideOnBlur);

        var cfg = new Config
        {
            Settings = new Settings { ShowInTaskbar = false, CloseAction = "ask", HideOnBlur = true }
        };
        var json = ProfileBundle.ExportJson(cfg);
        var target = new Config();
        ProfileBundle.ImportJson(target, json);
        Assert.False(target.Settings.ShowInTaskbar);
        Assert.Equal("ask", target.Settings.CloseAction);
        Assert.True(target.Settings.HideOnBlur);
    }

    [Fact]
    public void KeymapHelper_DetectsNormalizedDuplicatesAndValidatesGlobalHotkeys()
    {
        var settings = new Settings
        {
            Hotkey = "Ctrl+Alt+L",
            CaptureHotkey = "Ctrl+Alt+N",
            Layouts =
            [
                new SavedLayout { Id = "focus", Name = "Focus", Items = [] },
                new SavedLayout { Id = "comms", Name = "Comms", Items = [] },
            ],
            Keymap = new Dictionary<string, string>
            {
                // Collides with Settings.Hotkey even with different modifier order and KeyL vs L
                ["layout:focus"] = "Alt+Ctrl+KeyL",
                // Collides with default app:focusSearch ("Ctrl+KeyL")
                ["layout:comms"] = "ctrl+l",
            },
        };

        var conflicts = KeymapHelper.DetectConflicts(settings);
        Assert.Equal(2, conflicts.Count);

        var summonConflict = Assert.Single(conflicts, c => c.CanonicalChord == "Ctrl+Alt+KeyL");
        Assert.Contains("global:summon", summonConflict.Actions);
        Assert.Contains("layout:focus", summonConflict.Actions);

        var searchConflict = Assert.Single(conflicts, c => c.CanonicalChord == "Ctrl+KeyL");
        Assert.Contains("app:focusSearch", searchConflict.Actions);
        Assert.Contains("layout:comms", searchConflict.Actions);

        // Removing stale layout should drop its keymap entry from conflict checks
        settings.Layouts.RemoveAll(l => l.Id == "comms");
        settings.Keymap["layout:focus"] = "Ctrl+Alt+Digit1";
        Assert.Empty(KeymapHelper.DetectConflicts(settings));

        // Hotkey parsing requires at least one modifier + valid key
        Assert.True(KeymapHelper.TryParseHotkey("Ctrl+Alt+KeyL", out uint mods, out uint vk));
        Assert.Equal(Native.MOD_CONTROL | Native.MOD_ALT, mods);
        Assert.Equal((uint)'L', vk);
        Assert.False(KeymapHelper.TryParseHotkey("KeyL", out _, out _));
        Assert.False(KeymapHelper.TryParseHotkey("", out _, out _));
    }
}
