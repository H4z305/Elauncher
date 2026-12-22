# Memory

Elauncher sits in the tray all day, often on PCs with 8 GB of RAM. This page records what it costs, what was tried, and why the limits in stage 9 of `tools\verify-v2.ps1` are what they are.

## Results

| State | RAM before | RAM after | Reserved before | Reserved after |
|---|---:|---:|---:|---:|
| Just opened | 169 MB | 154 MB | 322 MB | 312 MB |
| Open and idle | 169 MB | 156 MB | 322 MB | 298 MB |
| In the tray, 1 minute | 168 MB | 16 MB | 327 MB | 287 MB |
| In the tray, 10 minutes | 167 MB | 23 MB | 326 MB | 285 MB |
| Reopened | 174 MB | 76 MB | 337 MB | 297 MB |
| During a program scan | 191 MB | 124 MB | 356 MB | 335 MB |
| After the scan | 204 MB | 125 MB | 366 MB | 337 MB |
| In the tray after a scan | 190 MB | 10 MB | 341 MB | 290 MB |

| Hotkey to a drawn window | Before | After |
|---|---:|---:|
| 2 seconds after hiding | 47 ms | 19 ms |
| After 10 minutes in the tray | 54 ms | 102 ms |
| 1 minute after a scan | 47 ms | 53 ms |

CPU time over the ten minutes in the tray: 0.9 s before, 0.0 s after.

"RAM" is private memory held right now, the figure Task Manager shows. "Reserved" also counts private memory that Windows may keep in the page file. "Drawn" is from the hotkey message to a window with content. Every sample is in [`memory-before.json`](memory-before.json) and [`memory-after.json`](memory-after.json).

Measured on a fast desktop PC with 64 GB of RAM and an NVIDIA card, as the median of three copies side by side. Expect longer times on a small laptop, and a different reserved figure with another graphics driver.

## What it does

- **Resting in the tray.** Five seconds after hiding, the page is paused (`TrySuspendAsync`), garbage is collected, and the working sets of Elauncher and its own WebView2 processes are given back to Windows. Everything stays loaded, so opening takes at most about 50 ms longer than before. Any message for the page wakes it first.
- **Software rendering for the WPF window.** WPF only draws an empty frame behind the page. This saves about 12 MB of RAM and 20 MB reserved. The page keeps its GPU rendering.
- **One collection after startup.** Saves about 12 MB while open.

Giving memory back does not make the reserved figure much smaller. On a PC short of RAM, Windows can now use that memory for other programs at once; if it does, the first opening afterwards has to read some of it back from disk.

## Tried and dropped

| Option | Result | Why not |
|---|---|---|
| Closing the page in the tray, reopening on demand | 6 MB RAM, 84 MB reserved | Opening took 1.6 s instead of 0.05 s |
| `TrySuspendAsync` alone | 170 MB RAM | No real change without returning the working sets |
| `MemoryUsageTargetLevel = Low` alone | 164 MB RAM | Only trims the page process |
| `--disable-gpu` | 95 MB less reserved, 10 to 15 MB less RAM | about 60% more CPU while scrolling, and Microsoft advises against browser flags in released apps |
| `--in-process-gpu`, `--disable-gpu-rasterization`, V8 size flags | No gain | |
| Non-concurrent GC | 30 MB more | |
| `GCConserveMemory`, smaller gen 0, no tiered PGO | Within noise | |
| Smaller icon cache, dropping scan results | Not needed | After resting, a finished scan costs nothing extra in the tray |

The .NET side holds about 5 MB of RAM in the tray, so a native helper would not pay for itself.

## Limits in stage 9

Medians of three copies, after 15 seconds in the tray, when Windows has not taken back everything yet.

| Check | Measured | Limit |
|---|---:|---:|
| RAM while open | 153 MB | 180 MB |
| RAM in the tray | 36 MB | 60 MB |
| Reserved in the tray | 295 MB | 380 MB |
| Hotkey to a drawn window | 58 ms | 250 ms |

The version before this work fails the tray limit with 172 MB.

## Measure again

```powershell
tools\measure-memory.ps1                  # every state, about 13 minutes
tools\measure-memory.ps1 -TrayMinutes 0   # without the 10 minutes in the tray
tools\measure-memory.ps1 -Gate            # stage 9: open, tray and hotkey against the limits
```
