using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace EmilyLauncher.Core;

public sealed record RestartGuardSnapshot(
    bool Enabled,
    bool IsUpdating,
    bool PromptOpen,
    bool ShieldActive,
    bool IsBlocking,
    int BlockedCount,
    string LastReason,
    bool RestartScheduled,
    DateTimeOffset? ShieldUntilUtc,
    DateTimeOffset? ScheduledUntilUtc);

internal sealed class RestartGuardState
{
    private readonly object _lock = new();
    private bool _enabled = true;
    private bool _isUpdating;
    private bool _promptOpen;
    private bool _userApprovedRestart;
    private int _blockedCount;
    private string _lastReason = "";
    private DateTimeOffset? _shieldUntilUtc;
    private DateTimeOffset? _scheduledUntilUtc;

    public event Action<RestartGuardSnapshot>? StateChanged;
    public event Action<int, string, RestartGuardSnapshot>? ShutdownIntercepted;

    public RestartGuardSnapshot Snapshot(DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (_lock)
        {
            ExpireLocked(now);
            return BuildSnapshotLocked(now);
        }
    }

    public void BeginUpdateBatch(bool preventAutoRestart, DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        RestartGuardSnapshot snap;
        lock (_lock)
        {
            _enabled = preventAutoRestart;
            _isUpdating = true;
            _promptOpen = false;
            _userApprovedRestart = false;
            _blockedCount = 0;
            _lastReason = "";
            _shieldUntilUtc = null;
            _scheduledUntilUtc = null;
            snap = BuildSnapshotLocked(now);
        }
        StateChanged?.Invoke(snap);
    }

    public RestartGuardSnapshot EndUpdateBatch(bool holdAfterUpdate, DateTimeOffset? nowUtc = null, TimeSpan? decisionHold = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        RestartGuardSnapshot snap;
        lock (_lock)
        {
            _isUpdating = false;
            if (_enabled && (holdAfterUpdate || _blockedCount > 0))
            {
                _promptOpen = true;
                _shieldUntilUtc = now.Add(decisionHold ?? TimeSpan.FromMinutes(3));
            }
            else
            {
                _promptOpen = false;
                _shieldUntilUtc = null;
            }
            snap = BuildSnapshotLocked(now);
        }
        StateChanged?.Invoke(snap);
        return snap;
    }

    public bool ShouldBlockOsShutdown(DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        bool expired = false;
        RestartGuardSnapshot? snap = null;
        bool block;
        lock (_lock)
        {
            expired = ExpireLocked(now);
            block = IsBlockingLocked(now);
            if (expired) snap = BuildSnapshotLocked(now);
        }
        if (expired && snap is not null)
            StateChanged?.Invoke(snap);
        return block;
    }

    public RestartGuardSnapshot RecordBlockedAttempt(string source, DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        RestartGuardSnapshot snap;
        int count;
        lock (_lock)
        {
            _blockedCount++;
            _lastReason = string.IsNullOrWhiteSpace(source) ? "Installer restart request" : source.Trim();
            if (_enabled && !_userApprovedRestart)
            {
                _promptOpen = true;
                var minUntil = now.AddMinutes(3);
                if (_shieldUntilUtc is null || _shieldUntilUtc.Value < minUntil)
                    _shieldUntilUtc = minUntil;
            }
            count = _blockedCount;
            snap = BuildSnapshotLocked(now);
        }
        StateChanged?.Invoke(snap);
        ShutdownIntercepted?.Invoke(count, source, snap);
        return snap;
    }

    public RestartGuardSnapshot ChooseLater(DateTimeOffset? nowUtc = null, TimeSpan? postShieldDuration = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        var span = postShieldDuration ?? TimeSpan.FromMinutes(2);
        RestartGuardSnapshot snap;
        lock (_lock)
        {
            _promptOpen = false;
            _userApprovedRestart = false;
            _scheduledUntilUtc = null;
            _shieldUntilUtc = span > TimeSpan.Zero ? now.Add(span) : null;
            snap = BuildSnapshotLocked(now);
        }
        StateChanged?.Invoke(snap);
        return snap;
    }

    public RestartGuardSnapshot ReleaseShield(DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        RestartGuardSnapshot snap;
        lock (_lock)
        {
            _promptOpen = false;
            _shieldUntilUtc = null;
            if (!_isUpdating)
                _userApprovedRestart = false;
            snap = BuildSnapshotLocked(now);
        }
        StateChanged?.Invoke(snap);
        return snap;
    }

    public RestartGuardSnapshot MarkRestartApproved(DateTimeOffset? nowUtc = null, int delaySeconds = 10)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        RestartGuardSnapshot snap;
        lock (_lock)
        {
            _isUpdating = false;
            _promptOpen = false;
            _shieldUntilUtc = null;
            _userApprovedRestart = true;
            _scheduledUntilUtc = delaySeconds > 0 ? now.AddSeconds(delaySeconds) : now.AddSeconds(2);
            snap = BuildSnapshotLocked(now);
        }
        StateChanged?.Invoke(snap);
        return snap;
    }

    public RestartGuardSnapshot CancelScheduledRestart(DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        RestartGuardSnapshot snap;
        lock (_lock)
        {
            _userApprovedRestart = false;
            _scheduledUntilUtc = null;
            snap = BuildSnapshotLocked(now);
        }
        StateChanged?.Invoke(snap);
        return snap;
    }

    private bool ExpireLocked(DateTimeOffset now)
    {
        bool changed = false;
        if (_shieldUntilUtc is not null && now >= _shieldUntilUtc.Value)
        {
            _shieldUntilUtc = null;
            changed = true;
        }
        if (_scheduledUntilUtc is not null && now >= _scheduledUntilUtc.Value)
        {
            _scheduledUntilUtc = null;
            _userApprovedRestart = false;
            changed = true;
        }
        return changed;
    }

    private bool IsBlockingLocked(DateTimeOffset now)
    {
        if (_userApprovedRestart || !_enabled) return false;
        if (_isUpdating) return true;
        return _shieldUntilUtc is not null && now < _shieldUntilUtc.Value;
    }

    private RestartGuardSnapshot BuildSnapshotLocked(DateTimeOffset now)
    {
        bool shield = _enabled && !_userApprovedRestart && _shieldUntilUtc is not null && now < _shieldUntilUtc.Value;
        bool blocking = IsBlockingLocked(now);
        bool scheduled = _userApprovedRestart && _scheduledUntilUtc is not null && now < _scheduledUntilUtc.Value;
        return new RestartGuardSnapshot(
            Enabled: _enabled,
            IsUpdating: _isUpdating,
            PromptOpen: _promptOpen,
            ShieldActive: shield,
            IsBlocking: blocking,
            BlockedCount: _blockedCount,
            LastReason: _lastReason,
            RestartScheduled: scheduled,
            ShieldUntilUtc: _shieldUntilUtc,
            ScheduledUntilUtc: _scheduledUntilUtc);
    }
}

internal static class RestartGuard
{
    public static RestartGuardState Instance { get; } = new();

    private const uint TokenAdjustPrivileges = 0x0020;
    private const uint TokenQuery = 0x0008;
    private const uint SePrivilegeEnabled = 0x00000002;
    private const int ErrorAccessDenied = 5;
    private const int ErrorNoShutdownInProgress = 1116;

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_PRIVILEGES
    {
        public uint PrivilegeCount;
        public LUID Luid;
        public uint Attributes;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool AbortSystemShutdown(string? lpMachineName);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LookupPrivilegeValue(string? lpSystemName, string lpName, out LUID lpLuid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(
        IntPtr TokenHandle, bool DisableAllPrivileges, ref TOKEN_PRIVILEGES NewState,
        uint BufferLength, IntPtr PreviousState, IntPtr ReturnLength);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    private static bool _privAttempted;

    private static void EnsureShutdownPrivilege()
    {
        if (_privAttempted) return;
        _privAttempted = true;
        IntPtr tok = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out tok))
                return;
            if (!LookupPrivilegeValue(null, "SeShutdownPrivilege", out var luid))
                return;
            var tp = new TOKEN_PRIVILEGES
            {
                PrivilegeCount = 1,
                Luid = luid,
                Attributes = SePrivilegeEnabled,
            };
            AdjustTokenPrivileges(tok, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
        }
        catch { }
        finally
        {
            if (tok != IntPtr.Zero) CloseHandle(tok);
        }
    }

    /// <summary>
    /// Fast, process-free Win32 check that aborts any pending OS restart timer.
    /// Returns true only when Windows actually had an active shutdown countdown that was cancelled.
    /// </summary>
    public static bool TryAbortPendingShutdownWin32()
    {
        try
        {
            EnsureShutdownPrivilege();
            if (AbortSystemShutdown(null))
                return true;

            int err = Marshal.GetLastWin32Error();
            if (err == ErrorNoShutdownInProgress)
                return false;

            if (err == ErrorAccessDenied)
                return false;
        }
        catch { }
        return false;
    }

    public static bool TryAbortPendingShutdownWithFallback()
    {
        if (TryAbortPendingShutdownWin32())
            return true;

        try
        {
            using var p = Process.Start(new ProcessStartInfo("shutdown.exe", "/a")
            {
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                UseShellExecute = false,
            });
            if (p is not null)
            {
                p.WaitForExit(3000);
                return p.ExitCode == 0;
            }
        }
        catch { }
        return false;
    }

    public static void HandleOsShutdownAttempt(string source)
    {
        if (!Instance.ShouldBlockOsShutdown())
            return;
        TryAbortPendingShutdownWithFallback();
        Instance.RecordBlockedAttempt(source);
    }

    public static bool PollAbortPendingShutdown()
    {
        if (!Instance.ShouldBlockOsShutdown())
            return false;
        if (!TryAbortPendingShutdownWin32())
            return false;
        Instance.RecordBlockedAttempt("Pending system restart countdown aborted");
        return true;
    }

    public static (bool Ok, string Message) ScheduleUserRestart(int delaySeconds = 10)
    {
        try
        {
            int sec = Math.Clamp(delaySeconds, 5, 300);
            Instance.MarkRestartApproved(delaySeconds: sec);
            Process.Start(new ProcessStartInfo("shutdown.exe", $"/r /t {sec} /c \"Restarting PC as requested after setup updates.\"")
            {
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                UseShellExecute = false,
            })?.Dispose();
            return (true, $"Restarting PC in {sec} s — click Cancel restart to abort.");
        }
        catch (Exception ex)
        {
            Instance.CancelScheduledRestart();
            return (false, ex.Message);
        }
    }

    public static (bool Ok, bool Aborted, string Message) CancelUserRestart()
    {
        bool aborted = TryAbortPendingShutdownWithFallback();
        Instance.CancelScheduledRestart();
        return aborted
            ? (true, true, "Scheduled restart cancelled.")
            : (true, false, "No active restart countdown found (shield disarmed).");
    }
}
