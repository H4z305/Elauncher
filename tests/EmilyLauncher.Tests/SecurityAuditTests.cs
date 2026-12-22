using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using EmilyLauncher.Core;
using EmilyLauncher.Modules.Updater.Sources;
using Xunit;

namespace EmilyLauncher.Tests;

public sealed class SecurityAuditTests
{
    [Fact]
    public void PackLoader_IsInsideVarsRoot_RejectsRelativeDotAndTraversal()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), "el-pack-root-" + Guid.NewGuid().ToString("N")[..6]);
        var vars = new Dictionary<string, string>
        {
            ["root"] = rootDir,
            ["rel"] = ".",
            ["flag"] = "fast",
        };

        Assert.True(PackLoader.IsInsideVarsRoot(Path.Combine(rootDir, "bot.paused"), vars));
        Assert.False(PackLoader.IsInsideVarsRoot(Path.Combine(rootDir, "..", "outside.txt"), vars));
        Assert.False(PackLoader.IsInsideVarsRoot(Path.Combine(Environment.CurrentDirectory, "EmilyLauncher.csproj"), vars));
        Assert.False(PackLoader.IsInsideVarsRoot(Path.Combine(Environment.CurrentDirectory, "fast", "x.txt"), vars));
    }

    [Fact]
    public void CliHandle_ServicesWithPack_DoesNotMutateLiveConfig()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), "el-cli-pack-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(rootDir);
        try
        {
            var packPath = Path.Combine(rootDir, "probe.pack.json");
            var packJson = JsonSerializer.Serialize(new
            {
                schema = PackLoader.SupportedSchema,
                id = "probe",
                name = "Probe",
                brandName = "Probe VIP",
                version = "1.0.0",
                vars = new { root = rootDir },
                services = new[]
                {
                    new { id = "s1", name = "S1", group = "G", probe = new { fileExists = "${root}\\missing.txt" } }
                }
            });
            File.WriteAllText(packPath, packJson);

            var liveCfg = new Config();
            var req = JsonSerializer.Serialize(new { cmd = "services", pack = packPath });
            var reply = Cli.Handle(liveCfg, req, null, null);

            using var doc = JsonDocument.Parse(reply);
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Empty(liveCfg.Settings.Packs);
        }
        finally
        {
            try { Directory.Delete(rootDir, true); } catch { }
        }
    }

    [Theory]
    [InlineData("pnpm", true)]
    [InlineData("@google/gemini-cli", true)]
    [InlineData("@scope_1/pkg-name.v2", true)]
    [InlineData("--ignore-scripts", false)]
    [InlineData("-f", false)]
    [InlineData("@-bad/pkg", false)]
    [InlineData("@scope/--bad", false)]
    [InlineData("pkg&calc", false)]
    public void NpmAndPnpm_PackageNameRegex_RejectsLeadingHyphensAndMetachars(string id, bool expected)
    {
        Assert.Equal(expected, NpmSource.IsSafePackageName(id));
        Assert.Equal(expected, PnpmSource.IsSafePackageName(id));
    }
}
