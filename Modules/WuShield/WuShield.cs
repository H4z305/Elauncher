using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EmilyLauncher.Core;
using Microsoft.Win32;

namespace EmilyLauncher.Modules.WuShield;

public sealed record WuOwnedValues(
    int? ExcludeWUDriversInQualityUpdate,
    int? NoAutoUpdate,
    int? AUOptions,
    int? NoAutoRebootWithLoggedOnUsers);

public sealed record WuPolicyEntry(
    string KeyPath,
    string Name,
    string Value,
    string ValueKind,
    bool OwnedByLauncher,
    string Description);

public sealed record WuServiceState(
    string Name,
    string Status,
    string StartType,
    int StartCode);

public sealed record WuEventEntry(
    string TimeIso,
    int EventId,
    string Kind,
    string Message,
    bool IsDefender);

public sealed record WuRebootState(
    bool RebootRequired,
    bool CbsRebootPending,
    bool PendingFileRename,
    bool AnyPending);

public sealed record WuShieldReceipt(
    string Mode,
    bool ExcludeDrivers,
    string SnapshotTs,
    DateTimeOffset AppliedUtc);

public sealed class WuSnapshot
{
    public string Timestamp { get; set; } = "";
    public DateTimeOffset CreatedUtc { get; set; }
    public string TargetMode { get; set; } = "";
    public Dictionary<string, int?> OwnedValues { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int WuauservStart { get; set; } = 3;
}

public sealed record WuShieldStatus(
    string EditionId,
    string ProductName,
    string DisplayVersion,
    bool IsHomeEdition,
    string EditionNote,
    string Mode,
    string Classification,
    bool OwnedByLauncher,
    bool RevertedByWindows,
    bool ExcludeDrivers,
    WuOwnedValues OwnedValues,
    IReadOnlyList<WuPolicyEntry> Policies,
    IReadOnlyList<WuServiceState> Services,
    WuRebootState Reboot,
    IReadOnlyList<WuEventEntry> Events,
    string EvidenceLine,
    IReadOnlyList<string> Snapshots,
    string? LatestSnapshot,
    string? OriginalSnapshot);

internal sealed class WuShieldModule : ILauncherModule
{
    public string Id => "wushield";
    public string Name => "Windows Update Shield";
    public bool Optional => true;
    public bool DefaultEnabled => true;

    public const string WuPolicySubKey = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
    public const string WuAuPolicySubKey = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU";
    private const string CurrentVersionSubKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

    private static readonly JsonSerializerOptions StoreJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private static readonly Dictionary<string, string> OwnedValueKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["WindowsUpdate\\ExcludeWUDriversInQualityUpdate"] = "Exclude driver updates from Windows Update quality updates",
        ["WindowsUpdate\\AU\\NoAutoUpdate"] = "Disable automatic updates (1 = disabled, 0 = enabled)",
        ["WindowsUpdate\\AU\\AUOptions"] = "Automatic Updates option (2 = notify for download and auto install)",
        ["WindowsUpdate\\AU\\NoAutoRebootWithLoggedOnUsers"] = "Prevent automatic reboot while a user is signed in",
    };

    private static readonly Dictionary<string, string> KnownExternalDescriptions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DeferQualityUpdates"] = "Defer quality updates (Pro/Enterprise WUfB policy)",
        ["DeferQualityUpdatesPeriodInDays"] = "Quality update deferral period in days",
        ["DeferFeatureUpdates"] = "Defer feature updates (Pro/Enterprise WUfB policy)",
        ["DeferFeatureUpdatesPeriodInDays"] = "Feature update deferral period in days",
        ["TargetReleaseVersion"] = "Target Windows release version",
        ["TargetReleaseVersionInfo"] = "Target release version string",
        ["ProductVersion"] = "Target Windows product version",
        ["ManagePreviewBuilds"] = "Preview builds management policy",
        ["ManagePreviewBuildsPolicyValue"] = "Preview builds policy level",
        ["SetAutoRestartNotificationDisable"] = "Auto-restart notification setting",
        ["SetUpdateNotificationLevel"] = "Update notification level",
        ["AUPowerManagement"] = "Wake for scheduled updates",
        ["NoAUAsDefaultShutdownOption"] = "Do not default shutdown button to Install Updates",
    };

    private ModuleContext? _ctx;
    private WuShieldStatus? _lastStatus;

    public Task StartAsync(ModuleContext ctx, CancellationToken ct)
    {
        _ctx = ctx;
        _ = Task.Run(() =>
        {
            try { _lastStatus = Inspect(); } catch { }
        }, ct);
        return Task.CompletedTask;
    }

    public Task StopAsync() => Task.CompletedTask;

    public IEnumerable<SysAction> Actions()
    {
        yield return new SysAction("wushield:open", "Windows Update Shield", "Inspect WU policies, mode & revert", "System", false);
        yield return new SysAction("wushield:apply", "Check for Windows updates", "Shows what is pending, then you choose", "System", false);
    }

    public IEnumerable<StatusChip> Chips()
    {
        var s = _lastStatus;
        if (s is null) yield break;

        string text;
        string tone;
        if (s.Reboot.RebootRequired || s.Reboot.CbsRebootPending)
        {
            text = "WU Reboot";
            tone = "warn";
        }
        else if (s.RevertedByWindows)
        {
            text = "WU Reverted";
            tone = "bad";
        }
        else
        {
            text = s.Mode switch
            {
                "manual" => "WU Manual",
                "disable" => "WU Disabled",
                "default" => "WU Auto",
                _ => "WU Custom",
            };
            tone = s.Mode switch
            {
                "manual" => "ok",
                "disable" => "warn",
                "default" => "warn",
                _ => "ok",
            };
        }

        yield return new StatusChip("wushield", text, tone, s.Classification);
    }

    public async Task<object?> HandleAsync(string verb, JsonElement args, CancellationToken ct)
    {
        string S(string k) => args.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        bool B(string k) => args.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;

        switch (verb)
        {
            case "status":
            {
                var status = await Task.Run(Inspect, ct).ConfigureAwait(false);
                _lastStatus = status;
                return new { @event = "status", ok = true, status };
            }

            case "set":
            {
                if (_ctx is null) return new { ok = false, message = "WU Shield not initialized." };
                var mode = S("mode").ToLowerInvariant();
                if (mode is not ("default" or "manual" or "disable"))
                    return new { ok = false, message = $"Unsupported mode '{mode}'." };

                var cmd = new List<string> { "wu-shield", "set", mode };
                if (B("noDrivers")) cmd.Add("--no-drivers");

                var res = await _ctx.Elevation.RunAsync(
                    cmd,
                    line => _ctx.Post("mod:wushield", new { @event = "log", line }),
                    ct).ConfigureAwait(false);

                var status = await Task.Run(Inspect, ct).ConfigureAwait(false);
                _lastStatus = status;
                return new
                {
                    @event = "setDone",
                    ok = res.Ok,
                    cancelled = res.Cancelled,
                    message = res.Message,
                    status,
                };
            }

            case "restore":
            {
                if (_ctx is null) return new { ok = false, message = "WU Shield not initialized." };
                var snap = S("snapshot");
                if (string.IsNullOrWhiteSpace(snap))
                    snap = ListSnapshots().FirstOrDefault() ?? "";
                if (!Elevated.IsValidSnapshotTs(snap))
                    return new { ok = false, message = "No valid snapshot found to restore." };

                var res = await _ctx.Elevation.RunAsync(
                    new[] { "wu-shield", "restore", "--snapshot", snap },
                    line => _ctx.Post("mod:wushield", new { @event = "log", line }),
                    ct).ConfigureAwait(false);

                var status = await Task.Run(Inspect, ct).ConfigureAwait(false);
                _lastStatus = status;
                return new
                {
                    @event = "restoreDone",
                    ok = res.Ok,
                    cancelled = res.Cancelled,
                    message = res.Message,
                    status,
                };
            }

            case "apply":
            case "wu-apply":
            {
                if (_ctx is null) return new { ok = false, message = "WU Shield not initialized." };
                var cmd = new List<string> { "wu-apply" };
                if (args.TryGetProperty("kbs", out var kbsEl) && kbsEl.ValueKind == JsonValueKind.Array)
                {
                    var kbs = kbsEl.EnumerateArray()
                        .Where(x => x.ValueKind == JsonValueKind.String)
                        .Select(x => x.GetString()!.Trim())
                        .Where(x => x.Length > 0)
                        .ToList();
                    if (kbs.Count > 0)
                    {
                        cmd.Add("--kb");
                        cmd.Add(string.Join(",", kbs));
                    }
                }

                var res = await _ctx.Elevation.RunAsync(
                    cmd,
                    line => _ctx.Post("mod:wushield", new { @event = "log", line }),
                    ct).ConfigureAwait(false);

                var status = await Task.Run(Inspect, ct).ConfigureAwait(false);
                _lastStatus = status;
                return new
                {
                    @event = "applyDone",
                    ok = res.Ok,
                    cancelled = res.Cancelled,
                    message = res.Message,
                    status,
                };
            }

            case "defenderUpdate":
            {
                var (ok, output) = await UpdateDefenderSignaturesAsync(ct).ConfigureAwait(false);
                return new { @event = "defenderDone", ok, message = output };
            }

            case "openSettings":
                Process.Start(new ProcessStartInfo("ms-settings:windowsupdate") { UseShellExecute = true })?.Dispose();
                return new { ok = true };
        }

        return new { error = $"Unknown wushield verb '{verb}'." };
    }

    // ------------------------------------------------------------------ live read-only inspection

    public static WuShieldStatus Inspect()
    {
        using var hklm64 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

        string editionId = "", productName = "", displayVersion = "";
        try
        {
            using var cv = hklm64.OpenSubKey(CurrentVersionSubKey, writable: false);
            if (cv is not null)
            {
                editionId = cv.GetValue("EditionID")?.ToString() ?? "";
                productName = cv.GetValue("ProductName")?.ToString() ?? "";
                displayVersion = cv.GetValue("DisplayVersion")?.ToString() ?? "";
            }
        }
        catch { }

        bool isHome = string.Equals(editionId, "Core", StringComparison.OrdinalIgnoreCase)
            || editionId.StartsWith("Core", StringComparison.OrdinalIgnoreCase);
        string editionNote = isHome
            ? "Windows Home (EditionID=Core) may ignore some Windows Update policies. The launcher reports what is set and what actually happened in the event log."
            : "";

        var policies = new List<WuPolicyEntry>();
        int? excludeDrivers = null, noAutoUpdate = null, auOptions = null, noAutoReboot = null;

        ReadPolicyKey(hklm64, WuPolicySubKey, "WindowsUpdate", policies, (name, val) =>
        {
            if (name.Equals("ExcludeWUDriversInQualityUpdate", StringComparison.OrdinalIgnoreCase) && val is int iv)
                excludeDrivers = iv;
        });
        ReadPolicyKey(hklm64, WuAuPolicySubKey, @"WindowsUpdate\AU", policies, (name, val) =>
        {
            if (val is not int iv) return;
            if (name.Equals("NoAutoUpdate", StringComparison.OrdinalIgnoreCase)) noAutoUpdate = iv;
            else if (name.Equals("AUOptions", StringComparison.OrdinalIgnoreCase)) auOptions = iv;
            else if (name.Equals("NoAutoRebootWithLoggedOnUsers", StringComparison.OrdinalIgnoreCase)) noAutoReboot = iv;
        });

        var owned = new WuOwnedValues(excludeDrivers, noAutoUpdate, auOptions, noAutoReboot);
        var services = new List<WuServiceState>
        {
            InspectService(hklm64, "wuauserv"),
            InspectService(hklm64, "UsoSvc"),
            InspectService(hklm64, "WaaSMedicSvc"),
        };

        var wuService = services[0];
        var receipt = LoadReceipt();
        var (mode, classification, ownedByLauncher, reverted) = ClassifyStatus(owned, wuService.StartType, receipt);

        var reboot = InspectReboot(hklm64);
        var events = ReadWuEvents(25);
        var evidence = BuildEvidenceLine(events, receipt);
        var snapshots = ListSnapshots();

        return new WuShieldStatus(
            EditionId: editionId,
            ProductName: productName,
            DisplayVersion: displayVersion,
            IsHomeEdition: isHome,
            EditionNote: editionNote,
            Mode: mode,
            Classification: classification,
            OwnedByLauncher: ownedByLauncher,
            RevertedByWindows: reverted,
            ExcludeDrivers: excludeDrivers == 1,
            OwnedValues: owned,
            Policies: policies,
            Services: services,
            Reboot: reboot,
            Events: events,
            EvidenceLine: evidence,
            Snapshots: snapshots,
            LatestSnapshot: snapshots.FirstOrDefault(),
            // taken before the very first change: what the user had themselves
            OriginalSnapshot: snapshots.Count > 1 ? snapshots[^1] : null);
    }

    public static (string Mode, string Classification, bool OwnedByLauncher, bool RevertedByWindows) ClassifyStatus(
        WuOwnedValues owned,
        string wuauservStartType,
        WuShieldReceipt? receipt)
    {
        bool wuaDisabled = string.Equals(wuauservStartType, "Disabled", StringComparison.OrdinalIgnoreCase);

        if (receipt is not null && receipt.Mode == "disable" && owned.NoAutoUpdate == 1 && !wuaDisabled)
        {
            return ("disable", "Full Disable (Windows reverted this)", true, true);
        }

        if (owned.NoAutoUpdate == 1 && wuaDisabled)
        {
            bool byLauncher = receipt is not null && receipt.Mode == "disable";
            return ("disable", byLauncher ? "Full Disable" : "Full Disable (set outside the launcher)", byLauncher, false);
        }

        if (owned.AUOptions == 2 && owned.NoAutoRebootWithLoggedOnUsers == 1 && (owned.NoAutoUpdate is null or 0) && !wuaDisabled)
        {
            bool byLauncher = receipt is not null
                && receipt.Mode == "manual"
                && owned.NoAutoUpdate == 0
                && (owned.ExcludeWUDriversInQualityUpdate == 1) == receipt.ExcludeDrivers;
            return ("manual", byLauncher ? "Manual-Only" : "Manual-Only (set outside the launcher)", byLauncher, false);
        }

        if (owned.NoAutoUpdate is null && owned.AUOptions is null && owned.NoAutoRebootWithLoggedOnUsers is null
            && owned.ExcludeWUDriversInQualityUpdate is null && !wuaDisabled)
        {
            return ("default", "Windows Default", receipt is null || receipt.Mode == "default", false);
        }

        return ("custom", "Custom (set outside the launcher)", false, false);
    }

    private static void ReadPolicyKey(
        RegistryKey hklm64,
        string subKey,
        string shortPath,
        List<WuPolicyEntry> output,
        Action<string, object?> onValue)
    {
        try
        {
            using var key = hklm64.OpenSubKey(subKey, writable: false);
            if (key is null) return;
            foreach (var name in key.GetValueNames().OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(name)) continue;
                var val = key.GetValue(name);
                var kind = key.GetValueKind(name).ToString();
                onValue(name, val);

                var ownedKey = $"{shortPath}\\{name}";
                bool isOwned = OwnedValueKeys.TryGetValue(ownedKey, out var ownedDesc);
                var desc = isOwned
                    ? ownedDesc!
                    : KnownExternalDescriptions.TryGetValue(name, out var extDesc)
                        ? extDesc
                        : "External policy value (managed outside launcher)";

                output.Add(new WuPolicyEntry(
                    KeyPath: $"HKLM\\{subKey}",
                    Name: name,
                    Value: val?.ToString() ?? "",
                    ValueKind: kind,
                    OwnedByLauncher: isOwned,
                    Description: desc));
            }
        }
        catch { }
    }

    private static WuServiceState InspectService(RegistryKey hklm64, string serviceName)
    {
        string status = QueryScmStatus(serviceName);

        int startCode = -1;
        string startType = "Unknown";
        try
        {
            using var key = hklm64.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}", writable: false);
            if (key?.GetValue("Start") is int scVal)
            {
                startCode = scVal;
                startType = scVal switch
                {
                    2 => "Automatic",
                    3 => "Manual",
                    4 => "Disabled",
                    _ => $"Other({scVal})",
                };
            }
        }
        catch { }

        return new WuServiceState(serviceName, status, startType, startCode);
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint dwAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenService(IntPtr hSCManager, string lpServiceName, uint dwDesiredAccess);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatus(IntPtr hService, out SERVICE_STATUS lpServiceStatus);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr hSCObject);

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS
    {
        public uint dwServiceType;
        public uint dwCurrentState;
        public uint dwControlsAccepted;
        public uint dwWin32ExitCode;
        public uint dwServiceSpecificExitCode;
        public uint dwCheckPoint;
        public uint dwWaitHint;
    }

    private static string QueryScmStatus(string serviceName)
    {
        const uint SC_MANAGER_CONNECT = 0x0001;
        const uint SERVICE_QUERY_STATUS = 0x0004;
        var scm = OpenSCManager(null, null, SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return "Unknown";
        try
        {
            var svc = OpenService(scm, serviceName, SERVICE_QUERY_STATUS);
            if (svc == IntPtr.Zero) return "NotFound";
            try
            {
                if (!QueryServiceStatus(svc, out var st)) return "Unknown";
                return st.dwCurrentState switch
                {
                    1 => "Stopped",
                    2 => "StartPending",
                    3 => "StopPending",
                    4 => "Running",
                    5 => "ContinuePending",
                    6 => "PausePending",
                    7 => "Paused",
                    _ => "Unknown",
                };
            }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }

    public static WuRebootState InspectReboot()
    {
        using var hklm64 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        return InspectReboot(hklm64);
    }

    private static WuRebootState InspectReboot(RegistryKey hklm64)
    {
        bool wuReboot = false, cbsPending = false, fileRename = false;
        try
        {
            using var k1 = hklm64.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired", false);
            wuReboot = k1 is not null;
        }
        catch { }
        try
        {
            using var k2 = hklm64.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending", false);
            cbsPending = k2 is not null;
        }
        catch { }
        try
        {
            using var k3 = hklm64.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager", false);
            if (k3?.GetValue("PendingFileRenameOperations") is string[] arr && arr.Length > 0)
                fileRename = true;
        }
        catch { }

        return new WuRebootState(wuReboot, cbsPending, fileRename, wuReboot || cbsPending || fileRename);
    }

    private static List<WuEventEntry> ReadWuEvents(int maxEvents)
    {
        var list = new List<WuEventEntry>();
        try
        {
            const string queryStr =
                "*[System[Provider[@Name='Microsoft-Windows-WindowsUpdateClient'] and (EventID=44 or EventID=43 or EventID=19 or EventID=20)]]";
            var query = new EventLogQuery("System", PathType.LogName, queryStr) { ReverseDirection = true };
            using var reader = new EventLogReader(query);
            for (int i = 0; i < maxEvents; i++)
            {
                using var ev = reader.ReadEvent();
                if (ev is null) break;
                string msg = "";
                try { msg = ev.FormatDescription() ?? ""; } catch { }
                msg = msg.Replace("\r", " ").Replace("\n", " ").Trim();
                if (msg.Length > 240) msg = msg[..237] + "...";
                bool isDefender = msg.Contains("KB2267602", StringComparison.OrdinalIgnoreCase)
                    || msg.Contains("Defender Antivirus", StringComparison.OrdinalIgnoreCase);

                string kind = ev.Id switch
                {
                    44 => "download-started",
                    43 => "install-started",
                    19 => "install-ok",
                    20 => "install-failed",
                    _ => "event",
                };
                var time = ev.TimeCreated?.ToUniversalTime().ToString("O") ?? "";
                list.Add(new WuEventEntry(time, ev.Id, kind, msg, isDefender));
            }
        }
        catch { }
        return list;
    }

    private static string BuildEvidenceLine(IReadOnlyList<WuEventEntry> events, WuShieldReceipt? receipt)
    {
        var nonDefenderDownloads = events.Where(e => e.EventId == 44 && !e.IsDefender).ToList();
        var allDownloads = events.Where(e => e.EventId == 44).ToList();

        if (receipt is not null && receipt.Mode is "manual" or "disable")
        {
            var sinceLock = nonDefenderDownloads
                .Where(e => DateTimeOffset.TryParse(e.TimeIso, out var dt) && dt > receipt.AppliedUtc)
                .ToList();
            if (sinceLock.Count == 0)
                return $"Last automatic non-Defender download: none since lock ({receipt.AppliedUtc.ToLocalTime():yyyy-MM-dd HH:mm}).";
            return $"Last automatic non-Defender download: {FormatEventTime(sinceLock[0].TimeIso)} (after lock).";
        }

        if (nonDefenderDownloads.Count > 0)
            return $"Last non-Defender WU download event (ID 44): {FormatEventTime(nonDefenderDownloads[0].TimeIso)}.";

        if (allDownloads.Count > 0)
        {
            var tag = allDownloads[0].IsDefender ? " (Defender signature)" : "";
            return $"Last WU download event (ID 44): {FormatEventTime(allDownloads[0].TimeIso)}{tag}.";
        }

        return "No recent WindowsUpdateClient download events (ID 44) found.";
    }

    private static string FormatEventTime(string iso) =>
        DateTimeOffset.TryParse(iso, out var dt)
            ? dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : iso;

    // ------------------------------------------------------------------ snapshots & .reg export

    public static WuSnapshot CaptureSnapshot(string targetMode)
    {
        var status = Inspect();
        var wua = status.Services.FirstOrDefault(s => s.Name.Equals("wuauserv", StringComparison.OrdinalIgnoreCase));
        var ts = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

        return new WuSnapshot
        {
            Timestamp = ts,
            CreatedUtc = DateTimeOffset.UtcNow,
            TargetMode = targetMode,
            WuauservStart = wua is not null && wua.StartCode is 2 or 3 or 4 ? wua.StartCode : 3,
            OwnedValues = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase)
            {
                ["WindowsUpdate\\ExcludeWUDriversInQualityUpdate"] = status.OwnedValues.ExcludeWUDriversInQualityUpdate,
                ["WindowsUpdate\\AU\\NoAutoUpdate"] = status.OwnedValues.NoAutoUpdate,
                ["WindowsUpdate\\AU\\AUOptions"] = status.OwnedValues.AUOptions,
                ["WindowsUpdate\\AU\\NoAutoRebootWithLoggedOnUsers"] = status.OwnedValues.NoAutoRebootWithLoggedOnUsers,
            },
        };
    }

    public static string BuildRegContent(WuSnapshot snap)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Windows Registry Editor Version 5.00");
        sb.AppendLine();
        sb.AppendLine($"; Elauncher WU Shield snapshot {snap.Timestamp} (before switching to {snap.TargetMode})");
        sb.AppendLine();

        sb.AppendLine(@"[HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate]");
        AppendRegValue(sb, snap.OwnedValues, "WindowsUpdate\\ExcludeWUDriversInQualityUpdate", "ExcludeWUDriversInQualityUpdate");
        sb.AppendLine();

        sb.AppendLine(@"[HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU]");
        AppendRegValue(sb, snap.OwnedValues, "WindowsUpdate\\AU\\NoAutoUpdate", "NoAutoUpdate");
        AppendRegValue(sb, snap.OwnedValues, "WindowsUpdate\\AU\\AUOptions", "AUOptions");
        AppendRegValue(sb, snap.OwnedValues, "WindowsUpdate\\AU\\NoAutoRebootWithLoggedOnUsers", "NoAutoRebootWithLoggedOnUsers");
        sb.AppendLine();

        // Without this, Windows Update would stay disabled after "Full Disable". Takes effect after a restart.
        sb.AppendLine(@"[HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\wuauserv]");
        sb.AppendLine($"\"Start\"=dword:{snap.WuauservStart:x8}");
        sb.AppendLine();

        return sb.ToString();
    }

    private static void AppendRegValue(StringBuilder sb, IReadOnlyDictionary<string, int?> values, string mapKey, string valueName)
    {
        if (values.TryGetValue(mapKey, out var val) && val.HasValue)
            sb.AppendLine($"\"{valueName}\"=dword:{val.Value:x8}");
        else
            sb.AppendLine($"\"{valueName}\"=-");
    }

    public static bool ValidateSnapshot(WuSnapshot? snap, out string error)
    {
        error = "";
        if (snap is null)
        {
            error = "Snapshot is empty.";
            return false;
        }
        if (!Elevated.IsValidSnapshotTs(snap.Timestamp))
        {
            error = $"Invalid snapshot timestamp '{snap.Timestamp}'.";
            return false;
        }
        if (snap.WuauservStart is not (2 or 3 or 4))
        {
            error = $"Invalid wuauserv start type '{snap.WuauservStart}'.";
            return false;
        }
        if (snap.OwnedValues is null)
        {
            error = "Snapshot missing ownedValues.";
            return false;
        }

        foreach (var (key, val) in snap.OwnedValues)
        {
            if (!OwnedValueKeys.ContainsKey(key))
            {
                error = $"Non-allowlisted registry key '{key}' in snapshot.";
                return false;
            }
            if (!val.HasValue) continue;
            if (key.EndsWith("AUOptions", StringComparison.OrdinalIgnoreCase))
            {
                if (val.Value is < 2 or > 5)
                {
                    error = $"Invalid AUOptions value {val.Value} in snapshot.";
                    return false;
                }
            }
            else if (val.Value is not (0 or 1))
            {
                error = $"Invalid DWORD value {val.Value} for '{key}' in snapshot.";
                return false;
            }
        }
        return true;
    }

    public static (string JsonPath, string RegPath) WriteSnapshotFiles(WuSnapshot snap)
    {
        if (!ValidateSnapshot(snap, out var err))
            throw new InvalidOperationException(err);

        Directory.CreateDirectory(Paths.WuShieldDir);
        var jsonPath = Path.Combine(Paths.WuShieldDir, $"snapshot-{snap.Timestamp}.json");
        var regPath = Path.Combine(Paths.WuShieldDir, $"restore-{snap.Timestamp}.reg");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(snap, StoreJson), new UTF8Encoding(false));
        File.WriteAllText(regPath, BuildRegContent(snap), Encoding.Unicode);
        return (jsonPath, regPath);
    }

    public static List<string> ListSnapshots()
    {
        try
        {
            if (!Directory.Exists(Paths.WuShieldDir)) return new List<string>();
            return Directory.GetFiles(Paths.WuShieldDir, "snapshot-*.json")
                .Select(f => Path.GetFileNameWithoutExtension(f))
                .Select(n => n.StartsWith("snapshot-", StringComparison.OrdinalIgnoreCase) ? n["snapshot-".Length..] : "")
                .Where(Elevated.IsValidSnapshotTs)
                .OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    private static WuShieldReceipt? LoadReceipt()
    {
        try
        {
            var path = Path.Combine(Paths.WuShieldDir, "state.json");
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<WuShieldReceipt>(File.ReadAllText(path), StoreJson);
        }
        catch
        {
            return null;
        }
    }

    private static void SaveReceipt(WuShieldReceipt receipt)
    {
        Directory.CreateDirectory(Paths.WuShieldDir);
        var path = Path.Combine(Paths.WuShieldDir, "state.json");
        File.WriteAllText(path, JsonSerializer.Serialize(receipt, StoreJson), new UTF8Encoding(false));
    }

    // ------------------------------------------------------------------ elevated operations (called ONLY from Elevated.cs)

    public static int ApplySetElevated(string mode, bool noDrivers, Action<string> log)
    {
        var snap = CaptureSnapshot(mode);
        var (jsonPath, regPath) = WriteSnapshotFiles(snap);
        log($"Snapshot saved: {Path.GetFileName(jsonPath)} and {Path.GetFileName(regPath)}");

        if (mode == "default")
        {
            ApplyOwnedValues(new Dictionary<string, int?>
            {
                ["WindowsUpdate\\ExcludeWUDriversInQualityUpdate"] = null,
                ["WindowsUpdate\\AU\\NoAutoUpdate"] = null,
                ["WindowsUpdate\\AU\\AUOptions"] = null,
                ["WindowsUpdate\\AU\\NoAutoRebootWithLoggedOnUsers"] = null,
            });
            SetServiceStartElevated("wuauserv", 3, startService: false, log);
            SaveReceipt(new WuShieldReceipt("default", false, snap.Timestamp, DateTimeOffset.UtcNow));
            log("Restored launcher-owned Windows Update settings to Windows Default.");
            return 0;
        }

        if (mode == "manual")
        {
            var values = new Dictionary<string, int?>
            {
                ["WindowsUpdate\\AU\\NoAutoUpdate"] = 0,
                ["WindowsUpdate\\AU\\AUOptions"] = 2,
                ["WindowsUpdate\\AU\\NoAutoRebootWithLoggedOnUsers"] = 1,
            };
            if (noDrivers)
                values["WindowsUpdate\\ExcludeWUDriversInQualityUpdate"] = 1;

            ApplyOwnedValues(values);
            SetServiceStartElevated("wuauserv", 3, startService: false, log);
            SaveReceipt(new WuShieldReceipt("manual", noDrivers, snap.Timestamp, DateTimeOffset.UtcNow));
            log($"Applied Manual-Only Lock{(noDrivers ? " (excluding drivers)" : "")}.");
            return 0;
        }

        if (mode == "disable")
        {
            ApplyOwnedValues(new Dictionary<string, int?>
            {
                ["WindowsUpdate\\AU\\NoAutoUpdate"] = 1,
            });
            SetServiceStartElevated("wuauserv", 4, startService: false, log);
            StopServiceElevated("wuauserv", log);
            SaveReceipt(new WuShieldReceipt("disable", false, snap.Timestamp, DateTimeOffset.UtcNow));
            log("Applied Full Disable (NoAutoUpdate=1, wuauserv disabled and stopped).");
            return 0;
        }

        return 2;
    }

    public static int ApplyRestoreElevated(string snapshotTs, Action<string> log)
    {
        if (!Elevated.IsValidSnapshotTs(snapshotTs))
        {
            log("Invalid snapshot timestamp.");
            return 2;
        }

        var path = Path.Combine(Paths.WuShieldDir, $"snapshot-{snapshotTs}.json");
        if (!File.Exists(path))
        {
            log($"Snapshot file not found: {path}");
            return 1;
        }

        var snap = JsonSerializer.Deserialize<WuSnapshot>(File.ReadAllText(path), StoreJson);
        if (!ValidateSnapshot(snap, out var err) || snap is null)
        {
            log($"Snapshot validation failed: {err}");
            return 2;
        }

        ApplyOwnedValues(snap.OwnedValues);
        SetServiceStartElevated("wuauserv", snap.WuauservStart, startService: false, log);
        SaveReceipt(new WuShieldReceipt("restored", false, snapshotTs, DateTimeOffset.UtcNow));
        log($"Restored launcher-owned policy values and wuauserv start={snap.WuauservStart} from snapshot {snapshotTs}.");
        return 0;
    }

    public static int ApplyUpdatesElevated(IReadOnlyList<string> kbFilter, Action<string> log)
    {
        var hklm64 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        var wuaBefore = InspectService(hklm64, "wuauserv");
        hklm64.Dispose();

        bool wasDisabled = wuaBefore.StartCode == 4;
        if (wasDisabled)
        {
            log("wuauserv is Disabled; temporarily setting to Manual for this manual update run...");
            SetServiceStartElevated("wuauserv", 3, startService: true, log);
        }

        try
        {
            var sessionType = Type.GetTypeFromProgID("Microsoft.Update.Session");
            if (sessionType is null)
            {
                log("Windows Update Agent COM (Microsoft.Update.Session) is unavailable.");
                return 1;
            }

            dynamic session = Activator.CreateInstance(sessionType)!;
            dynamic searcher = session.CreateUpdateSearcher();
            log("Searching for available Windows updates...");
            dynamic searchResult = searcher.Search("IsInstalled=0 and IsHidden=0");
            dynamic updates = searchResult.Updates;
            int total = (int)updates.Count;

            if (total == 0)
            {
                log("No pending Windows updates found.");
                return 0;
            }

            var collType = Type.GetTypeFromProgID("Microsoft.Update.UpdateColl")!;
            dynamic toInstall = Activator.CreateInstance(collType)!;
            var filterSet = new HashSet<string>(kbFilter, StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < total; i++)
            {
                dynamic u = updates.Item(i);
                string title = u.Title ?? "";
                string updateId = u.Identity?.UpdateID ?? "";
                bool matches = filterSet.Count == 0 || filterSet.Contains(updateId);
                if (!matches)
                {
                    dynamic kbs = u.KBArticleIDs;
                    for (int k = 0; k < (int)kbs.Count; k++)
                    {
                        var kb = "KB" + kbs.Item(k);
                        if (filterSet.Contains(kb) || filterSet.Contains(kbs.Item(k).ToString()))
                        {
                            matches = true;
                            break;
                        }
                    }
                }
                if (matches)
                {
                    if (!(bool)u.EulaAccepted) u.AcceptEula();
                    toInstall.Add(u);
                    log($"Queued: {title}");
                }
            }

            if ((int)toInstall.Count == 0)
            {
                log("No updates matched the requested filter.");
                return 0;
            }

            log($"Downloading {(int)toInstall.Count} update(s)...");
            dynamic downloader = session.CreateUpdateDownloader();
            downloader.Updates = toInstall;
            dynamic dlResult = downloader.Download();
            log($"Download result code: {(int)dlResult.ResultCode}");

            log($"Installing {(int)toInstall.Count} update(s) (auto-reboot is disabled)...");
            dynamic installer = session.CreateUpdateInstaller();
            installer.Updates = toInstall;
            dynamic instResult = installer.Install();
            int resultCode = (int)instResult.ResultCode;
            bool rebootRequired = (bool)instResult.RebootRequired;
            log($"Install completed (ResultCode={resultCode}, RebootRequired={rebootRequired}).");
            return resultCode is 2 or 3 ? 0 : 1;
        }
        finally
        {
            if (wasDisabled)
            {
                log("Restoring wuauserv to Disabled...");
                StopServiceElevated("wuauserv", log);
                SetServiceStartElevated("wuauserv", 4, startService: false, log);
            }
        }
    }

    private static void ApplyOwnedValues(IReadOnlyDictionary<string, int?> values)
    {
        using var hklm64 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var wuKey = hklm64.CreateSubKey(WuPolicySubKey, writable: true);
        using var auKey = hklm64.CreateSubKey(WuAuPolicySubKey, writable: true);

        foreach (var (mapKey, val) in values)
        {
            if (!OwnedValueKeys.ContainsKey(mapKey))
                throw new InvalidOperationException($"Refusing to modify non-owned policy '{mapKey}'.");

            if (mapKey.StartsWith("WindowsUpdate\\AU\\", StringComparison.OrdinalIgnoreCase))
            {
                var name = mapKey["WindowsUpdate\\AU\\".Length..];
                if (val.HasValue) auKey.SetValue(name, val.Value, RegistryValueKind.DWord);
                else auKey.DeleteValue(name, throwOnMissingValue: false);
            }
            else if (mapKey.StartsWith("WindowsUpdate\\", StringComparison.OrdinalIgnoreCase))
            {
                var name = mapKey["WindowsUpdate\\".Length..];
                if (val.HasValue) wuKey.SetValue(name, val.Value, RegistryValueKind.DWord);
                else wuKey.DeleteValue(name, throwOnMissingValue: false);
            }
        }
    }

    private static void SetServiceStartElevated(string serviceName, int startCode, bool startService, Action<string> log)
    {
        string scStart = startCode switch
        {
            2 => "auto",
            3 => "demand",
            4 => "disabled",
            _ => throw new ArgumentOutOfRangeException(nameof(startCode)),
        };

        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add("config");
        psi.ArgumentList.Add(serviceName);
        psi.ArgumentList.Add("start=");
        psi.ArgumentList.Add(scStart);
        using var p = Process.Start(psi);
        p?.WaitForExit(10000);
        log($"sc config {serviceName} start= {scStart} -> exit {p?.ExitCode}");

        if (startService)
        {
            RunSc(new[] { "start", serviceName }, log);
            for (int i = 0; i < 20; i++)
            {
                if (QueryScmStatus(serviceName) == "Running") break;
                Thread.Sleep(250);
            }
        }
    }

    private static void StopServiceElevated(string serviceName, Action<string> log)
    {
        try
        {
            if (QueryScmStatus(serviceName) is "Stopped" or "StopPending")
            {
                log($"{serviceName} already stopped.");
                return;
            }
            RunSc(new[] { "stop", serviceName }, log);
            for (int i = 0; i < 20; i++)
            {
                if (QueryScmStatus(serviceName) == "Stopped") break;
                Thread.Sleep(250);
            }
        }
        catch (Exception ex)
        {
            log($"Note stopping {serviceName}: {ex.Message}");
        }
    }

    private static void RunSc(IReadOnlyList<string> args, Action<string> log)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        p?.WaitForExit(10000);
        log($"sc {string.Join(" ", args)} -> exit {p?.ExitCode}");
    }

    private static async Task<(bool Ok, string Message)> UpdateDefenderSignaturesAsync(CancellationToken ct)
    {
        var mp = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "Windows Defender",
            "MpCmdRun.exe");
        if (!File.Exists(mp))
            return (false, "MpCmdRun.exe not found.");

        var psi = new ProcessStartInfo(mp)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add("-SignatureUpdate");

        using var p = Process.Start(psi);
        if (p is null) return (false, "Failed to start MpCmdRun.exe.");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(60));
        var stdout = await p.StandardOutput.ReadToEndAsync(cts.Token).ConfigureAwait(false);
        var stderr = await p.StandardError.ReadToEndAsync(cts.Token).ConfigureAwait(false);
        await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        var msg = string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;
        return (p.ExitCode == 0, string.IsNullOrWhiteSpace(msg) ? $"MpCmdRun exited {p.ExitCode}" : msg.Trim());
    }
}
