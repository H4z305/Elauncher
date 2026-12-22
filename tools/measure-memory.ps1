<#
Measures what Elauncher costs, on an isolated copy that never touches the real profile.

  tools\measure-memory.ps1                       every state, 3 copies side by side, about 13 minutes
  tools\measure-memory.ps1 -Gate                 what verify-v2.ps1 runs: open and tray only, about a minute, fails over the limits
  tools\measure-memory.ps1 -TrayMinutes 0       leaves out the 10 minutes in the tray

The whole process tree is counted: Elauncher and the WebView2 processes it started, found by parent PID.
  workingSet  private memory held in RAM right now (what Task Manager shows)
  commit      private memory reserved in total, in RAM or in the page file
Raw numbers of every sample are written to -Out as JSON.
#>
param(
    [string]$Exe = "",
    [int]$Runs = 3,
    [int]$TraySeconds = 60,
    [double]$TrayMinutes = 10,
    [switch]$SkipScan,
    [string]$Out = "",
    [string]$Label = "",
    [string]$BrowserArgs = "",
    [int]$Reopens = 5,
    [switch]$Gate,
    # Limits for -Gate, in MB and ms, against the median. docs/memory.md has the results they come from.
    [int]$MaxOpenRam = 180,
    [int]$MaxTrayRam = 60,
    [int]$MaxTrayCommit = 380,
    [int]$MaxReopenMs = 250
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $Exe) { $Exe = Join-Path $root 'dist\Elauncher.exe' }
$Exe = (Resolve-Path $Exe).Path
if (-not $Out) { $Out = Join-Path $root 'tests\artifacts\memory.json' }
$OpenSeconds = 20
if ($Gate) { $SkipScan = $true; $TrayMinutes = 0; $TraySeconds = 15; $OpenSeconds = 10; $Reopens = 2 }

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class ElProbe
{
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);

    public static IntPtr Find(int pid)
    {
        IntPtr hit = IntPtr.Zero;
        EnumWindows((h, l) =>
        {
            uint p; GetWindowThreadProcessId(h, out p);
            if (p != pid) return true;
            var s = new StringBuilder(64); GetWindowText(h, s, 64);
            if (s.ToString() == "Elauncher") { hit = h; return false; }
            return true;
        }, IntPtr.Zero);
        return hit;
    }

    public static bool OnScreen(IntPtr h)
    {
        RECT r;
        return IsWindowVisible(h) && GetWindowRect(h, out r) && r.L > -20000 && r.T > -20000 && r.R - r.L > 100;
    }

    public static void Close(IntPtr h) { PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero); }

    // True once the page has drawn something: over 1% of a sample grid differs from the most common colour.
    public static bool Painted(IntPtr h)
    {
        RECT r; if (!GetWindowRect(h, out r)) return false;
        int w = r.R - r.L, ht = r.B - r.T;
        if (w < 100 || ht < 100) return false;
        using (var bmp = new Bitmap(w, ht, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                var dc = g.GetHdc();
                bool ok = PrintWindow(h, dc, 2);
                g.ReleaseHdc(dc);
                if (!ok) return false;
            }
            var d = bmp.LockBits(new Rectangle(0, 0, w, ht), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var px = new int[w * ht];
            Marshal.Copy(d.Scan0, px, 0, px.Length);
            bmp.UnlockBits(d);
            var seen = new Dictionary<int, int>(); int n = 0, top = 0;
            for (int y = 8; y < ht - 8; y += 3)
                for (int x = 8; x < w - 8; x += 3)
                {
                    int c = px[y * w + x] & 0xF0F0F0, k; seen.TryGetValue(c, out k); seen[c] = ++k;
                    if (k > top) top = k; n++;
                }
            return n - top > n / 100;
        }
    }

    // Sends the launcher the same message Windows sends for its global hotkey.
    // Returns ms until the window is on screen and ms until its page is drawn (-1 = never within 10 s).
    public static double[] Hotkey(IntPtr h)
    {
        double shown = -1, drawn = -1;
        var sw = Stopwatch.StartNew();
        PostMessage(h, 0x0312, (IntPtr)0x4D31, IntPtr.Zero);
        while (sw.ElapsedMilliseconds < 10000)
        {
            if (shown < 0 && OnScreen(h)) shown = sw.Elapsed.TotalMilliseconds;
            if (shown >= 0 && Painted(h)) { drawn = sw.Elapsed.TotalMilliseconds; break; }
            Thread.Sleep(1);
        }
        return new[] { shown, drawn };
    }
}
'@

function Get-Tree([int]$RootPid) {
    $all = @(Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId, Name, CreationDate)
    $first = $all | Where-Object { $_.ProcessId -eq $RootPid }
    if (-not $first) { return @() }
    $tree = New-Object System.Collections.ArrayList
    [void]$tree.Add($first)
    for ($i = 0; $i -lt $tree.Count; $i++) {
        $parent = $tree[$i]
        # A PID can be reused, so a child must be younger than its parent.
        $all | Where-Object { $_.ParentProcessId -eq $parent.ProcessId -and $_.ProcessId -ne $parent.ProcessId -and $_.CreationDate -ge $parent.CreationDate } |
            ForEach-Object { [void]$tree.Add($_) }
    }
    return $tree
}

function Read-Tree([int]$RootPid) {
    $tree = Get-Tree $RootPid
    $filter = ($tree | ForEach-Object { "IDProcess=$($_.ProcessId)" }) -join ' OR '
    $perf = @{}
    Get-CimInstance Win32_PerfRawData_PerfProc_Process -Filter $filter | ForEach-Object { $perf[[int]$_.IDProcess] = $_ }
    $procs = foreach ($p in $tree) {
        $m = $perf[[int]$p.ProcessId]
        if ($m) {
            [pscustomobject]@{
                id         = [int]$p.ProcessId
                name       = $p.Name -replace '\.exe$', ''
                workingSet = [math]::Round($m.WorkingSetPrivate / 1MB, 1)
                commit     = [math]::Round($m.PrivateBytes / 1MB, 1)
                cpuMs      = [math]::Round(($m.PercentPrivilegedTime + $m.PercentUserTime) / 10000)
            }
        }
    }
    [pscustomobject]@{
        workingSet = [math]::Round(($procs | Measure-Object workingSet -Sum).Sum, 1)
        commit     = [math]::Round(($procs | Measure-Object commit -Sum).Sum, 1)
        processes  = @($procs)
    }
}

function Get-Median($values) {
    $s = @($values | Sort-Object)
    if (-not $s.Count) { return $null }
    $m = [int][math]::Floor($s.Count / 2)
    if ($s.Count % 2) { return $s[$m] }
    return [math]::Round(($s[$m - 1] + $s[$m]) / 2, 1)
}

# Runs one expression in the page and returns its value. The connection closes again, so it is not measured.
function Invoke-Page([int]$Port, [string]$Js) {
    $page = (Invoke-RestMethod "http://127.0.0.1:$Port/json/list" -TimeoutSec 5) | Where-Object { $_.url -like 'https://elauncher.local/*' } | Select-Object -First 1
    if (-not $page) { throw "The launcher page is not open" }
    $ws = New-Object Net.WebSockets.ClientWebSocket
    $none = [Threading.CancellationToken]::None
    try {
        $ws.ConnectAsync([uri]$page.webSocketDebuggerUrl, $none).Wait()
        $body = @{ id = 1; method = 'Runtime.evaluate'; params = @{ expression = $Js; returnByValue = $true; awaitPromise = $true } } | ConvertTo-Json -Depth 5 -Compress
        $bytes = [Text.Encoding]::UTF8.GetBytes($body)
        $ws.SendAsync([ArraySegment[byte]]::new($bytes), 'Text', $true, $none).Wait()
        $buf = New-Object byte[] 65536
        $text = New-Object Text.StringBuilder
        do {
            $r = $ws.ReceiveAsync([ArraySegment[byte]]::new($buf), $none).Result
            [void]$text.Append([Text.Encoding]::UTF8.GetString($buf, 0, $r.Count))
        } until ($r.EndOfMessage)
        return ($text.ToString() | ConvertFrom-Json).result.result.value
    } finally { $ws.Dispose() }
}

function Wait-Page([int]$Port, [string]$Js, [int]$Seconds, [string]$What) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.Elapsed.TotalSeconds -lt $Seconds) {
        try { if (Invoke-Page $Port $Js) { return } } catch { }
        Start-Sleep -Milliseconds 300
    }
    throw "Timed out after $Seconds s waiting for: $What"
}

function New-Profile([string]$Dir) {
    New-Item -ItemType Directory -Force $Dir | Out-Null
    # A mid-size catalog made of programs every Windows has.
    $exes = 'notepad', 'cmd', 'mspaint', 'charmap', 'regedit', 'taskmgr', 'control', 'mstsc', 'cleanmgr', 'dxdiag', 'msinfo32', 'magnify', 'osk', 'winver', 'write', 'calc'
    $cats = 'Dev', 'System', 'Productivity', 'Apps'
    $apps = for ($i = 0; $i -lt 48; $i++) {
        $n = $exes[$i % $exes.Count]
        @{ id = "app-$i"; name = "$n $i"; cat = $cats[$i % 4]; kind = 'app'; path = "$n.exe"; pinned = ($i -lt 16) }
    }
    $cfg = @{
        version = 2; apps = @($apps)
        settings = @{
            setupDone = $true; autoUpdate = $false; watchDesktop = $false; x = 200; y = 120; w = 1100; h = 760
            hotkey = 'Ctrl+Alt+Shift+F22'; captureHotkey = 'Ctrl+Alt+Shift+F23'
            updater = @{ cadence = 'manual' }
            # An empty folder, so the Kinlink tile never looks at a real one.
            modules = @{ kinlink = @{ enabled = $false; values = @{ home = $Dir; cliPath = (Join-Path $Dir 'none.exe') } } }
        }
    } | ConvertTo-Json -Depth 6
    [IO.File]::WriteAllText((Join-Path $Dir 'config.json'), $cfg, (New-Object Text.UTF8Encoding $false))
}

$samples = New-Object System.Collections.ArrayList
$opens = New-Object System.Collections.ArrayList

function Add-Sample([string]$State, [switch]$Quiet) {
    foreach ($c in $copies) {
        $now = Read-Tree $c.process.Id
        # Per process, so a helper that has exited (nvidia-smi, winget) never counts as negative time.
        $cpu = 0
        foreach ($p in $now.processes) { $cpu += [math]::Max(0, $p.cpuMs - [double]$c.cpu[$p.id]) }
        $c.cpu = @{}
        foreach ($p in $now.processes) { $c.cpu[$p.id] = $p.cpuMs }
        if ($Quiet) { continue }
        [void]$samples.Add([pscustomobject]@{ run = $c.run; state = $State; workingSet = $now.workingSet; commit = $now.commit; cpuMs = $cpu; processes = @($now.processes | Select-Object name, workingSet, commit, cpuMs) })
        Write-Host ("  run {0}  {1,-14} RAM {2,7:N1} MB   commit {3,7:N1} MB   CPU {4,6:N0} ms   {5} processes" -f $c.run, $State, $now.workingSet, $now.commit, $cpu, $now.processes.Count)
    }
}

# One copy at a time, so the timings do not disturb each other.
function Add-Open([string]$After) {
    foreach ($c in $copies) {
        $t = [ElProbe]::Hotkey($c.hwnd)
        [void]$opens.Add([pscustomobject]@{ run = $c.run; after = $After; visibleMs = [math]::Round($t[0]); drawnMs = [math]::Round($t[1]) })
        Write-Host ("  run {0}  hotkey after {1,-12} visible {2,5:N0} ms   drawn {3,5:N0} ms" -f $c.run, $After, $t[0], $t[1])
    }
}

function Hide-Windows {
    foreach ($c in $copies) { [ElProbe]::Close($c.hwnd) }
    foreach ($c in $copies) {
        for ($i = 0; $i -lt 50 -and [ElProbe]::OnScreen($c.hwnd); $i++) { Start-Sleep -Milliseconds 50 }
        if ([ElProbe]::OnScreen($c.hwnd)) { throw 'The window did not hide to the tray' }
    }
}

function Start-Copy([int]$Run) {
    $data = Join-Path ([IO.Path]::GetTempPath()) ('el-mem-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Profile $data
    $listener = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback), 0
    $listener.Start(); $port = $listener.LocalEndpoint.Port; $listener.Stop()
    $psi = New-Object Diagnostics.ProcessStartInfo $Exe
    $psi.UseShellExecute = $false
    $psi.EnvironmentVariables['ELAUNCHER_DATA'] = $data
    $psi.EnvironmentVariables['WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS'] = "--remote-debugging-port=$port $BrowserArgs".Trim()
    [pscustomobject]@{ run = $Run; data = $data; port = $port; process = [Diagnostics.Process]::Start($psi); hwnd = [IntPtr]::Zero; cpu = @{} }
}

function Stop-Copy($Copy) {
    # Only this copy's own processes, by PID.
    foreach ($c in @(Get-Tree $Copy.process.Id)) { Stop-Process -Id $c.ProcessId -Force -ErrorAction SilentlyContinue }
    [void]$Copy.process.WaitForExit(5000)
    for ($i = 0; $i -lt 10 -and (Test-Path $Copy.data); $i++) {
        Start-Sleep -Milliseconds 300
        Remove-Item $Copy.data -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# The copies go through the states side by side, so the long waits are shared.
$copies = New-Object System.Collections.ArrayList
try {
    for ($r = 1; $r -le $Runs; $r++) {
        $c = Start-Copy $r
        [void]$copies.Add($c)
        Wait-Page $c.port '!!(window.EL && EL.state && EL.state.cfg.apps.length && document.querySelector("#main .card"))' 40 'the first page'
        $c.hwnd = [ElProbe]::Find($c.process.Id)
        if ($c.hwnd -eq [IntPtr]::Zero) { throw 'Launcher window not found' }
    }
    Add-Sample 'opened'
    Start-Sleep -Seconds $OpenSeconds
    Add-Sample 'open-idle'

    for ($i = 0; $i -lt $Reopens; $i++) {
        Hide-Windows
        Start-Sleep -Seconds 2
        Add-Open 'a moment'
        Start-Sleep -Milliseconds 700
    }
    Hide-Windows
    Add-Sample '' -Quiet
    Start-Sleep -Seconds $TraySeconds
    Add-Sample 'tray'
    if ($TrayMinutes -gt 0) {
        Start-Sleep -Seconds ([int][math]::Max(0, 60 * $TrayMinutes - $TraySeconds))
        Add-Sample "tray-$($TrayMinutes)min"
    }
    Add-Open 'the tray wait'
    Start-Sleep -Seconds 5
    Add-Sample 'reopened'

    if (-not $SkipScan) {
        foreach ($c in $copies) {
            Wait-Page $c.port '!!(window.EL && document.querySelector("#rail .tab"))' 20 'the page after reopening'
            [void](Invoke-Page $c.port '(() => { window.__scans = 0; const v = EL.views.scanner, f = v.onMessage; v.onMessage = (d) => { const e = d && d.data ? d.data : d; if (e && e.event === "scanDone") window.__scans += e.includeWinget ? 10 : 1; return f(d); }; document.querySelector("#rail .tab[data-view=scanner]").click(); return true; })()')
        }
        Add-Sample 'scanning'
        foreach ($c in $copies) { Wait-Page $c.port 'window.__scans >= 10' 120 'the program scan' }
        Start-Sleep -Seconds 3
        Add-Sample 'scanned'
        Hide-Windows
        Start-Sleep -Seconds $TraySeconds
        Add-Sample 'tray-scanned'
        Add-Open 'a scan'
    }
} finally {
    foreach ($c in $copies) { Stop-Copy $c }
}

$medians = $samples | Group-Object state | ForEach-Object {
    [pscustomobject]@{ state = $_.Name; workingSet = Get-Median $_.Group.workingSet; commit = Get-Median $_.Group.commit; cpuMs = Get-Median $_.Group.cpuMs }
}
$openMedians = $opens | Group-Object after | ForEach-Object {
    [pscustomobject]@{ after = $_.Name; visibleMs = Get-Median $_.Group.visibleMs; drawnMs = Get-Median $_.Group.drawnMs }
}
New-Item -ItemType Directory -Force (Split-Path $Out) | Out-Null
$report = [ordered]@{
    label = $Label; browserArgs = $BrowserArgs; runs = $Runs; memoryGb = [math]::Round((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1GB)
    medians = @($medians); hotkey = @($openMedians); samples = @($samples); opens = @($opens)
}
[IO.File]::WriteAllText($Out, ($report | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding $false))

Write-Host "  medians of $Runs run(s):"
$medians | ForEach-Object { Write-Host ("    {0,-14} RAM {1,7:N1} MB   commit {2,7:N1} MB   CPU {3,6:N0} ms" -f $_.state, $_.workingSet, $_.commit, $_.cpuMs) }
$openMedians | ForEach-Object { Write-Host ("    hotkey after {0,-12} visible {1,5:N0} ms   drawn {2,5:N0} ms" -f $_.after, $_.visibleMs, $_.drawnMs) }
Write-Host "  raw numbers: $Out"

if ($Gate) {
    $of = { param($list, $key, $name, $value) [double]($list | Where-Object { $_.$key -eq $name }).$value }
    $checks = @(
        @('RAM while open', (& $of $medians 'state' 'open-idle' 'workingSet'), $MaxOpenRam, 'MB'),
        @('RAM in the tray', (& $of $medians 'state' 'tray' 'workingSet'), $MaxTrayRam, 'MB'),
        @('Reserved in the tray', (& $of $medians 'state' 'tray' 'commit'), $MaxTrayCommit, 'MB'),
        @('Hotkey to a drawn window', (& $of $openMedians 'after' 'the tray wait' 'drawnMs'), $MaxReopenMs, 'ms')
    )
    $over = 0
    foreach ($c in $checks) {
        $bad = $c[1] -gt $c[2] -or $c[1] -le 0      # nothing measured is a failure too
        if ($bad) { $over++ }
        Write-Host ("  {0,-26} {1,6:N0} {2}  (limit {3} {2})  {4}" -f $c[0], $c[1], $c[3], $c[2], $(if ($bad) { 'OVER' } else { 'OK' }))
    }
    if ($over) { Write-Host "FAILED: $over memory limit(s) exceeded" -ForegroundColor Red; exit 1 }
}
