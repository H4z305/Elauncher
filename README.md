# Elauncher

**A fast, keyboard-first, tray-resident app launcher and PC control deck for Windows 10/11.**

One hotkey (`Ctrl + Alt + L`), one search bar, clean desktop, unified package updater, Windows Update Shield, AI Hub, and deep UI customization — built on .NET 10 WPF + WebView2 with zero silent telemetry.

[![Release](https://img.shields.io/github/v/release/H4z305/Elauncher?color=e8a23a&label=latest)](https://github.com/H4z305/Elauncher/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-lightgrey.svg)](#install)

<p align="center">
  <img src="docs/screenshots/home.png" alt="Elauncher Amber Terminal home screen" width="49%" />
  <img src="docs/screenshots/paper.png" alt="Elauncher Paper light theme" width="49%" />
</p>

---

## Why Elauncher

Most Windows launchers only open apps. **Elauncher** replaces desktop clutter, scattered update tools, and forced Windows Update reboots in one lightweight tray app:

- **Spotlight-style launcher & Taskbar Mode (`Ctrl + Alt + L`)** — stays visible in the Windows taskbar while open and minimizes into the system tray (`^`) on Close (`×`) by default (configurable between **Minimize to tray**, **Ask**, **Minimize to taskbar**, or **Exit app**), plus optional click-away Spotlight mode, fuzzy & acronym search (`vsc` → VS Code), `Alt+1…9` quick-launch, **inline calculator & currency converter** (`100 usd to sar`, live cached rates + offline baseline), live running dots, real shell icons, automatic re-linking, and multi-window workspace snapping.
- **Light in the tray** — pauses and hands its memory back to Windows a few seconds after hiding: about 23 MB of RAM after 10 minutes in our tests, down from 167 MB in 2.0.7, and the hotkey still opens it in about a tenth of a second. The memory Windows keeps reserved for it drops less, by about 13%. Method and raw numbers: [docs/memory.md](docs/memory.md).
- **Clean Desktop & Undoable Tidy (`Ctrl + T`)** — moves desktop shortcuts safely into `%LOCALAPPDATA%\Elauncher\Shortcuts` (never deletes them), preserves icons/arguments/run-as-admin flags, groups related shortcuts into one card, and can hide desktop icons with one click.
- **Unified Setup Updater + Startup Control** — scans `winget`, `choco`, `npm`, `pnpm`, `rustup`, `cargo`, `uv`, `pip`, `scoop`, and Windows Update from a single queue with live per-app progress, **Stop** cancel control, **Blocklist**, an optional switch that asks background apps started by an installer to close (off by default; never an app with a window, never by force), **Restart Guard**, batch/per-row **Retry / Admin / Interactive WinGet** buttons, and a Windows **Startup Apps** manager.
- **Clean Uninstaller** — runs a program's own uninstaller, then lists what it left behind. It offers only what is tied to that program by its uninstall entry, its path or its exact name; what it is not sure about it leaves alone, and says why. Things are ticked only once the program is gone. Your data (AppData) and folders that still hold a file never are; you see how many files are left and a few of their names. Files go to the Recycle Bin, and registry entries and scheduled tasks are backed up first; if that is not possible, they are not removed. It cannot find every leftover.
- **Program Scanner & Categorizer** — a new catalog lists only what is on this PC. The scan covers the Start menu, registry, Store, winget, command line tools, project folders and games, finds the real program file behind shortcuts, updater stubs and wrappers without ever starting it, and sorts by known IDs, publishers and exact names into 16 categories. Your own choices are never changed; *Sort again* has a preview and undo.
- **Any size** — 80% to 175% for the whole window (125% at first), full screen with `F11`, maximize and Snap on every screen, and a layout that also works in a narrow window.
- **Select several apps** — check box, `Ctrl`, `Shift`, `Ctrl + A` or a box drawn over empty space, then open, pin, move, group, remove (with undo) or uninstall them together.
- **Windows Update Shield** — inspect effective Windows Update policies and apply a reversible **Manual-Only Lock** or **Full Disable** via an allowlisted UAC helper with a snapshot and a `.reg` file before every change. You can go back to the previous state or to your original settings.
- **Customizable Sidebar & Themes** — **Flat**, **Pills**, or **Minimal** rail styles, adjustable rail width (`156–260px`), drag-to-reorder categories, right-click rename/hide/color coding, 4 WCAG AA-verified presets (*Amber Terminal*, *Graphite*, *Paper*, *High Contrast*), custom accents, Mica/Acrylic/Solid backdrops, and full **English (LTR) / Arabic (RTL)** support with Western digits (`0–9`).
- **Games Shelf & File Search** — Steam & Epic discovery with cover art and Steam playtime, GPU busy warnings before launching heavy AI tools during gaming, and instant Everything file search via bundled `es.exe` (`/` prefix or inline).
- **AI Hub & Smart Catalog Organiser** — passive discovery of Ollama, LM Studio, custom OpenAI-compatible endpoints (DPAPI-encrypted keys), MCP & skill inventories, inline `?` / `??` Ask, and category organization with the AI provider you choose. It sends app names, publishers and categories; a field that contains a path or an address is left out, and your Windows user name is removed.
- **Kinlink tile & workspace builder** — if you use Kinlink, Home shows who is online and what is waiting for you. The setup wizard can also build an AI workspace folder with Kinlink's help, showing every file before it writes anything. Without Kinlink, neither gets in your way.
- **Auto-Updates with SHA-256 Check** — checks [GitHub Releases](https://github.com/H4z305/Elauncher/releases) at startup and every 6 hours, downloads in the background, checks the installer's SHA-256 and installs when you quit or choose *Restart to update*. If that fails, the installed version stays. The checksum comes from the same release page, so it proves a complete download, not who made it; the releases are not signed yet.
- **Built-in Feedback & GitHub Star** — click **Feedback** (or type `feedback` / `bug`) anywhere in the footer, Settings, or tray menu to compose a report with safe system info that pre-fills a GitHub issue in one click, or click **★ Star** to support the repo.

---

## Screenshots

<p align="center">
  <img src="docs/screenshots/sidebar-customize.png" alt="Sidebar customization in Settings" width="32%" />
  <img src="docs/screenshots/wushield.png" alt="Windows Update Shield modal" width="32%" />
  <img src="docs/screenshots/rtl.png" alt="Arabic RTL mode" width="32%" />
</p>

---

## Install

1. Download **`Elauncher-Setup-2.2.0.exe`** from the [latest GitHub Release](https://github.com/H4z305/Elauncher/releases/latest).
2. Run the per-user installer (no administrator privileges required, installs to `%LOCALAPPDATA%\Programs\Elauncher`, Start Menu shortcut only — keeps your desktop clean).
3. Prerequisite: **.NET 10 Desktop Runtime (x64)** (the installer prompts if missing).

Your settings and catalog live purely locally in `%APPDATA%\Elauncher` with daily rolling backups (`backups\config-YYYYMMDD.json`) and portable theme/keymap/layout export (`.elprofile.json`, free of machine paths or secrets).

### Verify Your Download (SHA-256)

Every official release publishes checksums in **`SHA256SUMS.txt`** (and **`latest.json`**) on the [GitHub Release page](https://github.com/H4z305/Elauncher/releases/latest) and lists them directly in the release notes so you can check both the installer before running it and the installed app afterward. This shows that your copy matches the release page. It cannot show that the release page itself was not changed:

```powershell
# 1. Verify the downloaded installer before running
(Get-FileHash "$env:USERPROFILE\Downloads\Elauncher-Setup-2.2.0.exe" -Algorithm SHA256).Hash

# 2. Verify the installed official app binary + core assembly after install
Get-FileHash "$env:LOCALAPPDATA\Programs\Elauncher\Elauncher.exe", "$env:LOCALAPPDATA\Programs\Elauncher\Elauncher.dll" -Algorithm SHA256 | Format-Table Path, Hash

# 3. Compare directly against the official GitHub SHA256SUMS.txt
Invoke-RestMethod "https://github.com/H4z305/Elauncher/releases/latest/download/SHA256SUMS.txt"
```

---

## Keyboard Shortcuts

All global and in-app bindings can be customized (with live conflict detection) in **Settings → Hotkeys & Keys**:

| Shortcut | Action |
|---|---|
| `Ctrl + Alt + L` | Summon / hide launcher (global) |
| `Ctrl + Alt + N` | Quick capture note (global) |
| `Enter` | Launch selected app / open URL or path |
| `Shift + Enter` | Launch as administrator |
| `Ctrl + Enter` | Switch to running window |
| `Alt + 1…9` | Quick-launch first 9 visible items |
| `Tab` / `Shift + Tab` | Cycle sidebar categories |
| `Ctrl + G` | Toggle Cards / List view |
| `Ctrl + M` | Toggle compact 400 px side panel |
| `Ctrl + T` | Tidy desktop shortcuts |
| `Ctrl + ,` | Open / close Settings |
| `F11` | Full screen (`Esc` leaves) |
| `Space` / `Ctrl + A` | Select the marked entry / everything |
| `Delete` | Remove the selected entries (with undo) |
| `Ctrl + Q` | Quit |
| `F2` | Edit selected entry |
| `/` or `?` | Search files (`Everything`) or ask AI (`?` / `??`) |

---

## Auto-Updates & Release Feed

- **App self-updater (`Updater.cs`):** Checks `https://github.com/H4z305/Elauncher/releases/latest/download/latest.json` (with GitHub Releases API fallback) at startup and every 6 hours. A newer release is downloaded in the background (it asks first on a metered connection), goes on after a lost connection, and is checked against its SHA-256. It installs when you quit, or with **Restart to update**.
- **Custom feeds:** Override in **Settings → Updates & WU** or set `ELAUNCHER_FEED` to point at a local file or an `https` `latest.json` feed. Plain `http` is refused.
- **PC package background scan:** Configure **Manual**, **Daily**, or **Weekly** cadence under **Settings → Updates & WU** for list-only background notifications across installed package managers.

---

## CLI Usage

Elauncher includes both pipe-connected commands (`tools\elauncher.cmd`) and headless CLI flags:

```powershell
Elauncher.exe --list
Elauncher.exe --find code
Elauncher.exe --launch "VS Code"
Elauncher.exe --scan [--no-winget] [--json]
Elauncher.exe --updates [--json]
Elauncher.exe --wu-status [--json]
Elauncher.exe --ai [--json]
Elauncher.exe --modules [--json]
```

---

## Build & Verify from Source

Requires **.NET 10 SDK**, **Node.js 20+**, and (for installer packaging) **Inno Setup 6**.

```powershell
# Run the full 9-stage verification gate (Release build, universal privacy guard,
# WCAG contrast audit, 440+ xUnit tests, isolated fresh/migration checks, Playwright CDP UI smoke, memory budget)
powershell -NoProfile -ExecutionPolicy Bypass -File tools\verify-v2.ps1

# Build dist\Elauncher.exe only
.\build.ps1

# Package installer (releases\Elauncher-Setup-<ver>.exe + releases\latest.json)
.\build.ps1 -Package -Notes "Release notes"
```

---

## Security, Privacy & Attribution

See [AUDIT-V2-SECURITY.md](AUDIT-V2-SECURITY.md) for the security design, known limits and test coverage, and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) (plus **Settings → Credits & Notices** inside the app) for full third-party attribution:
- Administrator rights are only requested through the Windows prompt (UAC), for a short list of commands with checked arguments. Elauncher is installed in your user folder, so any program running under your account could replace it, and Windows would then ask you to approve the replaced copy. If you have turned the Windows prompt off, nothing asks you at all. A signed helper is planned.
- Arguments are passed to tools one by one, not pasted into a shell command. There are two exceptions: a program's own uninstall command runs the way that program registered it, and removing a Store app puts the package name into a PowerShell command after checking that it holds only letters, digits, dots, hyphens and underscores.
- API keys stored with Windows DPAPI (`CurrentUser`); AI requests leave out fields that contain paths or addresses, and your user name.
- Declarative service packs (`*.pack.json`) require your approval, which is tied to the exact content you were shown, including the shortcuts they add.

---

## Feedback, Roadmap & License

- Share feedback or report bugs directly inside Elauncher (**Feedback** in the footer, **Settings → General**, tray menu, or Spotlight search `feedback` / `bug`) or open an issue on [GitHub Issues](https://github.com/H4z305/Elauncher/issues). If Elauncher saves you time, giving the repo a **★ Star** helps others discover it.
- Planned improvements: [ROADMAP.md](ROADMAP.md)
- License: [MIT](LICENSE)
