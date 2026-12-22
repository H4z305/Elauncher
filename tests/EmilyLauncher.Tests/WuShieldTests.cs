using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using EmilyLauncher.Modules.WuShield;
using Xunit;

namespace EmilyLauncher.Tests;

public sealed class WuShieldTests
{
    [Fact]
    public void Inspect_OnCurrentHost_ReportsCoreEditionAndExternalManualOnly()
    {
        var prev = Environment.GetEnvironmentVariable("EMILY_LAUNCHER_DATA");
        var temp = Path.Combine(Path.GetTempPath(), "el-wu-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        try
        {
            Environment.SetEnvironmentVariable("EMILY_LAUNCHER_DATA", temp);
            var status = WuShieldModule.Inspect();

            Assert.Equal("Core", status.EditionId);
            Assert.True(status.IsHomeEdition);
            Assert.Contains("Home", status.EditionNote, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("manual", status.Mode);
            Assert.Equal("Manual-Only (set outside the launcher)", status.Classification);
            Assert.False(status.OwnedByLauncher);
            Assert.NotEmpty(status.Policies);
            Assert.Contains(status.Policies, p => !p.OwnedByLauncher);
            Assert.Contains(status.Services, s => s.Name == "wuauserv");
            Assert.Contains(status.Services, s => s.Name == "UsoSvc");
            Assert.Contains(status.Services, s => s.Name == "WaaSMedicSvc");
        }
        finally
        {
            Environment.SetEnvironmentVariable("EMILY_LAUNCHER_DATA", prev);
            try { Directory.Delete(temp, true); } catch { }
        }
    }

    [Fact]
    public void ClassifyStatus_CoversOwnedExternalRevertedAndDefault()
    {
        var manualOwned = new WuOwnedValues(1, 0, 2, 1);
        var receiptManual = new WuShieldReceipt("manual", true, "20261222-020000", DateTimeOffset.UtcNow);
        var (_, cls1, owned1, _) = WuShieldModule.ClassifyStatus(manualOwned, "Manual", receiptManual);
        Assert.Equal("Manual-Only", cls1);
        Assert.True(owned1);

        var disableOwned = new WuOwnedValues(null, 1, null, null);
        var receiptDisable = new WuShieldReceipt("disable", false, "20261222-020000", DateTimeOffset.UtcNow);
        var (_, clsRev, _, reverted) = WuShieldModule.ClassifyStatus(disableOwned, "Manual", receiptDisable);
        Assert.Equal("Full Disable (Windows reverted this)", clsRev);
        Assert.True(reverted);

        var emptyOwned = new WuOwnedValues(null, null, null, null);
        var (modeDef, clsDef, _, _) = WuShieldModule.ClassifyStatus(emptyOwned, "Manual", null);
        Assert.Equal("default", modeDef);
        Assert.Equal("Windows Default", clsDef);
    }

    [Fact]
    public void SnapshotAndRegExport_RoundTripsAndRejectsTamperedKeys()
    {
        var prev = Environment.GetEnvironmentVariable("EMILY_LAUNCHER_DATA");
        var temp = Path.Combine(Path.GetTempPath(), "el-wu-snap-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        try
        {
            Environment.SetEnvironmentVariable("EMILY_LAUNCHER_DATA", temp);

            var snap = new WuSnapshot
            {
                Timestamp = "20261222-021500",
                CreatedUtc = DateTimeOffset.UtcNow,
                TargetMode = "manual",
                WuauservStart = 3,
                OwnedValues = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["WindowsUpdate\\ExcludeWUDriversInQualityUpdate"] = 1,
                    ["WindowsUpdate\\AU\\NoAutoUpdate"] = null,
                    ["WindowsUpdate\\AU\\AUOptions"] = 2,
                    ["WindowsUpdate\\AU\\NoAutoRebootWithLoggedOnUsers"] = 1,
                },
            };

            var (jsonPath, regPath) = WuShieldModule.WriteSnapshotFiles(snap);
            Assert.True(File.Exists(jsonPath));
            Assert.True(File.Exists(regPath));

            var regText = File.ReadAllText(regPath);
            Assert.Contains("Windows Registry Editor Version 5.00", regText);
            Assert.Contains("\"ExcludeWUDriversInQualityUpdate\"=dword:00000001", regText);
            Assert.Contains("\"NoAutoUpdate\"=-", regText);
            Assert.Contains("\"AUOptions\"=dword:00000002", regText);
            Assert.Contains("\"NoAutoRebootWithLoggedOnUsers\"=dword:00000001", regText);

            var parsed = JsonSerializer.Deserialize<WuSnapshot>(
                File.ReadAllText(jsonPath),
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.True(WuShieldModule.ValidateSnapshot(parsed, out var err), err);
            Assert.Equal("20261222-021500", parsed!.Timestamp);
            Assert.Equal(3, parsed.WuauservStart);
            Assert.Null(parsed.OwnedValues["WindowsUpdate\\AU\\NoAutoUpdate"]);
            Assert.Equal(2, parsed.OwnedValues["WindowsUpdate\\AU\\AUOptions"]);

            var badSnap = new WuSnapshot
            {
                Timestamp = "20261222-021500",
                WuauservStart = 3,
                OwnedValues = new Dictionary<string, int?> { ["WindowsUpdate\\TargetReleaseVersion"] = 1 },
            };
            Assert.False(WuShieldModule.ValidateSnapshot(badSnap, out _));
        }
        finally
        {
            Environment.SetEnvironmentVariable("EMILY_LAUNCHER_DATA", prev);
            try { Directory.Delete(temp, true); } catch { }
        }
    }
}
