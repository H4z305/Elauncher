using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using EmilyLauncher.Modules.Scanner;
using EmilyLauncher.Modules.WuShield;
using Windows.Management.Deployment;

namespace EmilyLauncher.Core;

public enum ElevatedVerb
{
    WuShieldSet,
    WuShieldRestore,
    WuApply,
    PkgUpdate,
    RestorePoint,
    CleanUninstall,
}

internal sealed record ElevatedCommand(
    ElevatedVerb Verb,
    string JobId,
    string Mode,
    bool NoDrivers,
    string SnapshotTs,
    string PackageSource,
    IReadOnlyList<string> Ids,
    string ManifestPath = "",
    string ManifestSha256 = "");

internal static partial class Elevated
{
    private static readonly JsonSerializerOptions NdjsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9.\-_+]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeIdRegex();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9\-_]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeJobIdRegex();

    [GeneratedRegex(@"^\d{8}-\d{6}(?:-[A-Za-z0-9]{1,8})?$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeSnapshotTsRegex();

    [GeneratedRegex(@"^KB\d{4,10}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SafeKbRegex();

    [GeneratedRegex(@"^clean-[A-Za-z0-9\-_]{1,40}\.json$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeCleanManifestFileRegex();

    [GeneratedRegex(@"^[A-Fa-f0-9]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Sha256Regex();

    public static bool IsValidId(string? value) =>
        !string.IsNullOrWhiteSpace(value) && SafeIdRegex().IsMatch(value);

    public static bool IsValidJobId(string? value) =>
        !string.IsNullOrWhiteSpace(value) && SafeJobIdRegex().IsMatch(value);

    public static bool IsValidSnapshotTs(string? value) =>
        !string.IsNullOrWhiteSpace(value) && SafeSnapshotTsRegex().IsMatch(value);

    public static bool IsValidCleanManifestPath(string? rawPath, out string fullPath)
    {
        fullPath = "";
        if (string.IsNullOrWhiteSpace(rawPath)) return false;
        try
        {
            var jobsRoot = Path.GetFullPath(Paths.JobsDir).TrimEnd('\\') + "\\";
            var candidate = Path.GetFullPath(rawPath);
            var dir = Path.GetDirectoryName(candidate)?.TrimEnd('\\') + "\\";
            if (!string.Equals(dir, jobsRoot, StringComparison.OrdinalIgnoreCase))
                return false;
            var fileName = Path.GetFileName(candidate);
            if (!SafeCleanManifestFileRegex().IsMatch(fileName))
                return false;
            fullPath = candidate;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsAdministrator()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(id);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static bool TryParseArgs(string[] args, out ElevatedCommand? command, out string error)
    {
        command = null;
        error = "";

        int idx = Array.FindIndex(args, a => string.Equals(a, "--elevated", StringComparison.OrdinalIgnoreCase));
        if (idx < 0 || idx + 1 >= args.Length)
        {
            error = "Missing elevated verb.";
            return false;
        }

        var tokens = args[(idx + 1)..];
        string? jobId = null;
        var filtered = new List<string>();
        for (int i = 0; i < tokens.Length; i++)
        {
            if (string.Equals(tokens[i], "--job", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= tokens.Length)
                {
                    error = "--job requires a job ID.";
                    return false;
                }
                jobId = tokens[++i];
                if (!IsValidJobId(jobId))
                {
                    error = $"Invalid job ID '{jobId}'.";
                    return false;
                }
            }
            else
            {
                filtered.Add(tokens[i]);
            }
        }

        if (string.IsNullOrWhiteSpace(jobId))
        {
            error = "--job is required.";
            return false;
        }

        if (filtered.Count == 0)
        {
            error = "Missing elevated verb.";
            return false;
        }

        var verb = filtered[0].ToLowerInvariant();
        switch (verb)
        {
            case "wu-shield":
            {
                if (filtered.Count < 2)
                {
                    error = "wu-shield requires 'set' or 'restore'.";
                    return false;
                }
                var sub = filtered[1].ToLowerInvariant();
                if (sub == "set")
                {
                    if (filtered.Count < 3)
                    {
                        error = "wu-shield set requires <default|manual|disable>.";
                        return false;
                    }
                    var mode = filtered[2].ToLowerInvariant();
                    if (mode is not ("default" or "manual" or "disable"))
                    {
                        error = $"Invalid wu-shield mode '{mode}'.";
                        return false;
                    }
                    bool noDrivers = false;
                    for (int i = 3; i < filtered.Count; i++)
                    {
                        if (string.Equals(filtered[i], "--no-drivers", StringComparison.OrdinalIgnoreCase))
                            noDrivers = true;
                        else
                        {
                            error = $"Unknown argument '{filtered[i]}'.";
                            return false;
                        }
                    }
                    command = new ElevatedCommand(ElevatedVerb.WuShieldSet, jobId, mode, noDrivers, "", "", Array.Empty<string>());
                    return true;
                }
                if (sub == "restore")
                {
                    string ts = "";
                    for (int i = 2; i < filtered.Count; i++)
                    {
                        if (string.Equals(filtered[i], "--snapshot", StringComparison.OrdinalIgnoreCase) && i + 1 < filtered.Count)
                            ts = filtered[++i];
                        else
                        {
                            error = $"Unknown or incomplete argument '{filtered[i]}'.";
                            return false;
                        }
                    }
                    if (!IsValidSnapshotTs(ts))
                    {
                        error = $"Invalid snapshot timestamp '{ts}'.";
                        return false;
                    }
                    command = new ElevatedCommand(ElevatedVerb.WuShieldRestore, jobId, "", false, ts, "", Array.Empty<string>());
                    return true;
                }
                error = $"Unknown wu-shield subcommand '{sub}'.";
                return false;
            }

            case "wu-apply":
            {
                var kbs = new List<string>();
                for (int i = 1; i < filtered.Count; i++)
                {
                    if (string.Equals(filtered[i], "--kb", StringComparison.OrdinalIgnoreCase) && i + 1 < filtered.Count)
                    {
                        var raw = filtered[++i];
                        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        {
                            if (!SafeKbRegex().IsMatch(part) && !IsValidId(part))
                            {
                                error = $"Invalid KB or update ID '{part}'.";
                                return false;
                            }
                            kbs.Add(part);
                        }
                    }
                    else
                    {
                        error = $"Unknown or incomplete argument '{filtered[i]}'.";
                        return false;
                    }
                }
                command = new ElevatedCommand(ElevatedVerb.WuApply, jobId, "", false, "", "", kbs);
                return true;
            }

            case "pkg-update":
            {
                string source = "";
                var ids = new List<string>();
                for (int i = 1; i < filtered.Count; i++)
                {
                    if (string.Equals(filtered[i], "--source", StringComparison.OrdinalIgnoreCase) && i + 1 < filtered.Count)
                        source = filtered[++i].ToLowerInvariant();
                    else if (string.Equals(filtered[i], "--ids", StringComparison.OrdinalIgnoreCase) && i + 1 < filtered.Count)
                    {
                        var raw = filtered[++i];
                        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        {
                            if (!IsValidId(part))
                            {
                                error = $"Invalid package ID '{part}'.";
                                return false;
                            }
                            ids.Add(part);
                        }
                    }
                    else
                    {
                        error = $"Unknown or incomplete argument '{filtered[i]}'.";
                        return false;
                    }
                }

                if (source is not ("winget" or "choco"))
                {
                    error = $"Unsupported elevated package source '{source}'.";
                    return false;
                }
                if (ids.Count == 0)
                {
                    error = "pkg-update requires at least one valid package ID.";
                    return false;
                }
                command = new ElevatedCommand(ElevatedVerb.PkgUpdate, jobId, "", false, "", source, ids);
                return true;
            }

            case "restore-point":
            {
                if (filtered.Count > 1)
                {
                    error = $"Unexpected argument '{filtered[1]}'.";
                    return false;
                }
                command = new ElevatedCommand(ElevatedVerb.RestorePoint, jobId, "", false, "", "", Array.Empty<string>());
                return true;
            }

            case "clean-uninstall":
            {
                string manifest = "", sha256 = "";
                for (int i = 1; i < filtered.Count; i++)
                {
                    if (string.Equals(filtered[i], "--manifest", StringComparison.OrdinalIgnoreCase) && i + 1 < filtered.Count)
                        manifest = filtered[++i];
                    else if (string.Equals(filtered[i], "--sha256", StringComparison.OrdinalIgnoreCase) && i + 1 < filtered.Count)
                        sha256 = filtered[++i];
                    else
                    {
                        error = $"Unknown or incomplete argument '{filtered[i]}'.";
                        return false;
                    }
                }
                if (!IsValidCleanManifestPath(manifest, out var safeManifestPath))
                {
                    error = "Invalid or disallowed clean-uninstall manifest path.";
                    return false;
                }
                if (!Sha256Regex().IsMatch(sha256))
                {
                    error = "clean-uninstall requires the SHA-256 of the approved list.";
                    return false;
                }
                command = new ElevatedCommand(ElevatedVerb.CleanUninstall, jobId, "", false, "", "", Array.Empty<string>(), safeManifestPath, sha256);
                return true;
            }

            default:
                error = $"Unknown elevated verb '{verb}'.";
                return false;
        }
    }

    public static int Run(string[] args)
    {
        if (!TryParseArgs(args, out var cmd, out var parseErr) || cmd is null)
        {
            TryWriteErrorToConsole(parseErr);
            return 2;
        }

        if (!PcEdge.IsAdmin())
        {
            TryWriteErrorToConsole("Elevation required: this command must run as administrator.");
            return 3;
        }

        var jobPath = GetJobPath(cmd.JobId);
        void Emit(string type, string message, bool? ok = null, object? extra = null)
        {
            try
            {
                Directory.CreateDirectory(Paths.JobsDir);
                var line = JsonSerializer.Serialize(new
                {
                    ts = DateTimeOffset.UtcNow.ToString("O"),
                    type,
                    message,
                    ok,
                    extra,
                }, NdjsonOptions);
                using var fs = new FileStream(jobPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                using var sw = new StreamWriter(fs, new UTF8Encoding(false));
                sw.WriteLine(line);
            }
            catch { }
        }

        Emit("start", $"Elevated job {cmd.Verb} started.");
        try
        {
            int code = cmd.Verb switch
            {
                ElevatedVerb.WuShieldSet => WuShieldModule.ApplySetElevated(cmd.Mode, cmd.NoDrivers, msg => Emit("log", msg)),
                ElevatedVerb.WuShieldRestore => WuShieldModule.ApplyRestoreElevated(cmd.SnapshotTs, msg => Emit("log", msg)),
                ElevatedVerb.WuApply => WuShieldModule.ApplyUpdatesElevated(cmd.Ids, msg => Emit("log", msg)),
                ElevatedVerb.PkgUpdate => RunPkgUpdateElevated(cmd.PackageSource, cmd.Ids, msg => Emit("log", msg)),
                ElevatedVerb.RestorePoint => CreateRestorePointElevated(msg => Emit("log", msg)),
                ElevatedVerb.CleanUninstall => RunCleanUninstallElevated(cmd.ManifestPath, cmd.ManifestSha256, Emit),
                _ => 2,
            };

            Emit("done", code == 0 ? "Completed." : $"Exited with code {code}.", ok: code == 0);
            return code;
        }
        catch (Exception ex)
        {
            Emit("error", ex.Message, ok: false);
            return 1;
        }
    }

    public static string GetJobPath(string jobId)
    {
        if (!IsValidJobId(jobId))
            throw new ArgumentException("Invalid job ID.", nameof(jobId));
        return Path.Combine(Paths.JobsDir, $"{jobId}.ndjson");
    }

    /// <summary>
    /// Where a tool really is. Never looked up on PATH: any program of the user can put its own copy there, and the
    /// helper would run it as administrator.
    /// </summary>
    internal static string? HelperTool(string name)
    {
        var system = PcEdge.Folder(Environment.SpecialFolder.System);
        switch (name)
        {
            case "powershell":
                return Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe");
            case "reg" or "shutdown":
                return Path.Combine(system, name + ".exe");
            case "choco":
                // The machine-wide variable can only be set by an administrator; the user's own is ignored.
                var custom = Environment.GetEnvironmentVariable("ChocolateyInstall", EnvironmentVariableTarget.Machine);
                return new[] { Path.Combine(PcEdge.Folder(Environment.SpecialFolder.CommonApplicationData), "chocolatey"), custom }
                    .Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => Path.Combine(d!, "bin", "choco.exe")).FirstOrDefault(File.Exists);
            case "winget":
                // "winget" on PATH is an alias in the user's own folder. This is the program it stands for.
                try
                {
                    var apps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
                    return new PackageManager().FindPackagesForUser("", "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe")
                        .Select(p => Path.Combine(p.InstalledPath, "winget.exe"))
                        .FirstOrDefault(f => PathGuard.IsInside(f, apps) && File.Exists(f));
                }
                catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException) { return null; }
            default:
                return null;
        }
    }

    private static int RunPkgUpdateElevated(string source, IReadOnlyList<string> ids, Action<string> log)
    {
        if (source == "choco")
        {
            var choco = HelperTool("choco");
            if (string.IsNullOrWhiteSpace(choco))
            {
                log("Chocolatey was not found in its usual folder.");
                return 1;
            }
            int worst = 0;
            foreach (var id in ids)
            {
                log($"[ITEM_START:{id}]");
                log($"choco upgrade {id} -y --ignore-detected-reboot");
                int code = RunToolStreaming(choco, new[] { "upgrade", id, "-y", "--no-progress", "--ignore-detected-reboot" }, log);
                if (code == 1641)
                    RestartGuard.TryAbortPendingShutdownWithFallback();
                if (code is 3010 or 1641)
                    log($"[REBOOT_REQUIRED:{id}:{code}] {id} requested a restart (suppressed until you confirm).");
                log($"[ITEM:{id}:{code}]");
                if (code is not (0 or 3010 or 1641)) worst = code;
            }
            return worst == 0 ? 0 : 1;
        }

        if (source == "winget")
        {
            var winget = HelperTool("winget");
            if (string.IsNullOrWhiteSpace(winget))
            {
                log("WinGet was not found among the installed Windows apps.");
                return 1;
            }
            int worst = 0;
            foreach (var id in ids)
            {
                log($"[ITEM_START:{id}]");
                log($"winget upgrade --id {id}");
                int code = RunToolStreaming(
                    winget,
                    new[] { "upgrade", "--id", id, "-e", "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity" },
                    log);
                if (code == 1641)
                    RestartGuard.TryAbortPendingShutdownWithFallback();
                if (code is 3010 or 1641)
                    log($"[REBOOT_REQUIRED:{id}:{code}] {id} requested a restart (suppressed until you confirm).");
                log($"[ITEM:{id}:{code}]");
                if (code is not (0 or 3010 or 1641)) worst = code;
            }
            return worst == 0 ? 0 : 1;
        }

        return 2;
    }

    // Windows sets these for each user. HTTP(S)_PROXY and NO_PROXY hold no path to anything that runs.
    private static readonly HashSet<string> PerUser = new(StringComparer.OrdinalIgnoreCase)
    {
        "ALLUSERSPROFILE", "APPDATA", "CommonProgramFiles", "CommonProgramFiles(x86)", "CommonProgramW6432", "COMPUTERNAME", "HOMEDRIVE", "HOMEPATH",
        "LOCALAPPDATA", "LOGONSERVER", "ProgramData", "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432", "PUBLIC", "SESSIONNAME", "SystemDrive", "SystemRoot",
        "TEMP", "TMP", "USERDOMAIN", "USERDOMAIN_ROAMINGPROFILE", "USERNAME", "USERPROFILE", "HTTP_PROXY", "HTTPS_PROXY", "NO_PROXY",
    };

    /// <summary>
    /// Variables can say where a tool loads code from (PATH, PSModulePath, ChocolateyInstall). A tool that runs as administrator
    /// gets those of the machine, which only an administrator can set, and not what the user or a program of theirs added.
    /// </summary>
    internal static void UseMachineVariables(IDictionary<string, string?> variables)
    {
        foreach (var name in variables.Keys.Where(n => !PerUser.Contains(n)).ToList()) variables.Remove(name);
        foreach (System.Collections.DictionaryEntry v in Environment.GetEnvironmentVariables(EnvironmentVariableTarget.Machine))
            if (!PerUser.Contains((string)v.Key)) variables[(string)v.Key] = (string?)v.Value;
    }

    internal static int RunToolStreaming(string exe, IReadOnlyList<string> args, Action<string> log)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        UseMachineVariables(psi.Environment);

        using var p = Process.Start(psi);
        if (p is null) return 1;

        var segGate = new object();
        int? lastPct = null;
        long lastTick = 0;

        void PumpSegments(StreamReader reader)
        {
            var buf = new char[1024];
            var sb = new StringBuilder();
            while (true)
            {
                int n = reader.Read(buf, 0, buf.Length);
                if (n <= 0) break;
                for (int i = 0; i < n; i++)
                {
                    char c = buf[i];
                    if (c == '\r' || c == '\n')
                    {
                        if (sb.Length > 0)
                        {
                            EmitSeg(sb.ToString());
                            sb.Clear();
                        }
                    }
                    else sb.Append(c);
                }
            }
            if (sb.Length > 0) EmitSeg(sb.ToString());
        }

        void EmitSeg(string raw)
        {
            var clean = EmilyLauncher.Modules.Updater.UpdaterExec.StripAnsi(raw);
            if (EmilyLauncher.Modules.Updater.UpdaterExec.IsSpinnerNoise(clean)) return;
            var prog = EmilyLauncher.Modules.Updater.UpdaterExec.ParseProgressLine(clean);
            if (prog is not null && prog.IsTransientBar)
            {
                lock (segGate)
                {
                    long nowTick = Environment.TickCount64;
                    if (prog.Percent != 100 && (prog.Percent == lastPct || nowTick - lastTick < 150))
                        return;
                    lastPct = prog.Percent;
                    lastTick = nowTick;
                }
            }
            log(clean);
        }

        var t1 = Task.Run(() => PumpSegments(p.StandardOutput));
        var t2 = Task.Run(() => PumpSegments(p.StandardError));
        p.WaitForExit();
        Task.WaitAll(t1, t2);
        log($"Exit code: {p.ExitCode}");
        return p.ExitCode;
    }

    private static int CreateRestorePointElevated(Action<string> log)
    {
        var ps = HelperTool("powershell")!;
        log("Creating System Restore Point (Checkpoint-Computer)...");
        var script = "Checkpoint-Computer -Description 'Elauncher pre-update' -RestorePointType 'APPLICATION_INSTALL' -ErrorAction Stop";
        int code = RunToolStreaming(ps, new[] { "-NoProfile", "-NonInteractive", "-Command", script }, log);
        if (code != 0)
            log("Note: Windows limits restore points to one every 24 hours, or System Restore may be disabled on the system drive.");
        return code == 0 ? 0 : 1;
    }

    private static int RunCleanUninstallElevated(string manifestPath, string sha256, Action<string, string, bool?, object?> emit)
    {
        if (!IsValidCleanManifestPath(manifestPath, out var safePath))
        {
            emit("error", "Invalid clean-uninstall manifest path.", false, null);
            return 2;
        }
        if (!File.Exists(safePath))
        {
            emit("error", "Clean-uninstall manifest file does not exist.", false, null);
            return 1;
        }

        CleanManifest? manifest;
        try
        {
            // Read once: what is checked is what is used. The file lies where other programs can change it.
            var bytes = File.ReadAllBytes(safePath);
            if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(sha256, StringComparison.OrdinalIgnoreCase))
            {
                emit("error", "The list changed after it was approved, so nothing was removed.", false, null);
                return 1;
            }
            manifest = JsonSerializer.Deserialize<CleanManifest>(bytes, NdjsonOptions);
        }
        catch (Exception ex)
        {
            emit("error", $"Failed to parse clean-uninstall manifest: {ex.Message}", false, null);
            return 1;
        }

        if (manifest is null || manifest.Items is null)
        {
            emit("error", "Clean-uninstall manifest is empty or invalid.", false, null);
            return 1;
        }

        var asResidues = manifest.Items
            .Select(i => new ResidueItem(i.Id, i.Kind, i.Label, i.Path, 0, true, true))
            .ToList();
        if (!CleanUninstaller.BackupRegistry(asResidues, manifest.AppName, out var backupError))
        {
            emit("error", "The backup could not be written, so nothing was removed. " + backupError, false, null);
            return 1;
        }

        bool allOk = true;
        foreach (var item in manifest.Items)
        {
            var outcome = CleanUninstaller.ExecuteCleanItemElevated(item, manifest.AppName);
            emit("outcome", outcome.Message, outcome.Ok, outcome);
            if (!outcome.Ok) allOk = false;
        }
        return allOk ? 0 : 1;
    }

    private static void TryWriteErrorToConsole(string msg)
    {
        try { Console.Error.WriteLine(msg); } catch { }
    }
}
