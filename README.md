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
- **Unified Setup Updater + Startup Control** — scans `winget`, `choco`, `npm`, `pnpm`, `rustup`, `cargo`, `uv`, `pip`, `scoop`, and Windows Update from a single queue with live per-app progress, **Stop** cancel control, **Blocklist**, **Installer Auto-Launch Guard** (closes pop-ups opened by silent updaters), **Restart Guard**, batch/per-row **Retry / Admin / Interactive WinGet** buttons, and a Windows **Startup Apps** manager.
- **Clean Uninstaller** — inspects Windows Startup hooks, launches user-installed uninstaller commands (with optional launch shortcut to Revo Uninstaller when installed), scans leftover folders/shortcuts/AppData/HKCU keys safely, backs up removed registry keys, and sends deleted files to the Windows Recycle Bin.
- **Program Scanner & Categorizer** — discovers Start Menu, Registry, Store, CLI, Repos, and Games, automatically categorizes programs (`Microsoft`, `Browsers`, `Dev`, `Local AI`, `System`, `Content`, `Network`, `Productivity`, `Games`, `Game tools`, `Emulators`), and supports batched AI organization.
- **Windows Update Shield** — inspect effective Windows Update policies and apply a reversible **Manual-Only Lock** or **Full Disable** via an allowlisted UAC helper with automatic JSON + `.reg` snapshots for one-click revert.
- **Customizable Sidebar & Themes** — **Flat**, **Pills**, or **Minimal** rail styles, adjustable rail width (`156–260px`), drag-to-reorder categories, right-click rename/hide/color coding, 4 WCAG AA-verified presets (*Amber Terminal*, *Graphite*, *Paper*, *High Contrast*), custom accents, Mica/Acrylic/Solid backdrops, and full **English (LTR) / Arabic (RTL)** support with Western digits (`0–9`).
- **Games Shelf & File Search** — Steam & Epic discovery with cover art and Steam playtime, GPU busy warnings before launching heavy AI tools during gaming, and instant Everything file search via bundled `es.exe` (`/` prefix or inline).
- **AI Hub & Smart Catalog Organiser** — passive discovery of Ollama, LM Studio, custom OpenAI-compatible endpoints (DPAPI-encrypted keys), MCP & skill inventories, inline `?` / `??` Ask, and privacy-safe category organization (local paths and usernames stripped before any AI prompt).
- **Kinlink tile & workspace builder** — if you use Kinlink, Home shows who is online and what is waiting for you. The setup wizard can also build an AI workspace folder with Kinlink's help, showing every file before it writes anything. Without Kinlink, neither gets in your way.
- **SHA-256 Verified Auto-Updates** — checks [GitHub Releases](https://github.com/H4z305/Elauncher/releases) automatically on startup and every 6 hours, notifies in the status bar and tray, and verifies installer SHA-256 checksums before updating cleanly in place.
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

1. Download **`Elauncher-Setup-2.1.0.exe`** from the [latest GitHub Release](https://github.com/H4z305/Elauncher/releases/latest).
2. Run the per-user installer (no administrator privileges required, installs to `%LOCALAPPDATA%\Programs\Elauncher`, Start Menu shortcut only — keeps your desktop clean).
3. Prerequisite: **.NET 10 Desktop Runtime (x64)** (the installer prompts if missing).

Your settings and catalog live purely locally in `%APPDATA%\Elauncher` with daily rolling backups (`backups\config-YYYYMMDD.json`) and portable theme/keymap/layout export (`.elprofile.json`, free of machine paths or secrets).

### Verify Your Download (SHA-256)

Every official release publishes checksums in **`SHA256SUMS.txt`** (and **`latest.json`**) on the [GitHub Release page](https://github.com/H4z305/Elauncher/releases/latest) and lists them directly in the release notes so you can verify both the installer before running it and the installed app binary afterward:

```powershell
# 1. Verify the downloaded installer before running
(Get-FileHash "$env:USERPROFILE\Downloads\Elauncher-Setup-2.1.0.exe" -Algorithm SHA256).Hash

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
| `F2` | Edit selected entry |
| `/` or `?` | Search files (`Everything`) or ask AI (`?` / `??`) |

---

## Auto-Updates & Release Feed

- **App self-updater (`Updater.cs`):** Automatically checks `https://github.com/H4z305/Elauncher/releases/latest/download/latest.json` (with GitHub Releases API fallback) at startup and every 6 hours. When a newer release exists, a tray notification and green **`Update vX.Y.Z`** status bar chip appear; installing downloads the `.exe`, verifies its SHA-256 checksum, closes cleanly, swaps files, and relaunches into the tray.
- **Custom feeds:** Override in **Settings → Updates & WU** or set `ELAUNCHER_FEED` to point at an internal file or HTTPS `latest.json` feed.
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
# WCAG contrast audit, 70+ xUnit tests, isolated fresh/migration checks, Playwright CDP UI smoke, memory budget)
powershell -NoProfile -ExecutionPolicy Bypass -File tools\verify-v2.ps1

# Build dist\Elauncher.exe only
.\build.ps1

# Package installer (releases\Elauncher-Setup-<ver>.exe + releases\latest.json)
.\build.ps1 -Package -Notes "Release notes"
```

---

## Security, Privacy & Attribution

See [AUDIT-V2-SECURITY.md](AUDIT-V2-SECURITY.md) for the security design and test coverage, and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) (plus **Settings → Credits & Notices** inside the app) for full third-party attribution:
- No silent UAC elevation (`--elevated` validates an allowlisted verb/source schema before spawning).
- No shell string interpolation (`ProcessStartInfo.ArgumentList` everywhere).
- API keys stored with Windows DPAPI (`CurrentUser`); AI prompt payloads redact paths, usernames, and secrets.
- Declarative service packs (`*.pack.json`) require explicit user approval pinned to file SHA-256.

---

## Feedback, Roadmap & License

- Share feedback or report bugs directly inside Elauncher (**Feedback** in the footer, **Settings → General**, tray menu, or Spotlight search `feedback` / `bug`) or open an issue on [GitHub Issues](https://github.com/H4z305/Elauncher/issues). If Elauncher saves you time, giving the repo a **★ Star** helps others discover it.
- Planned improvements: [ROADMAP.md](ROADMAP.md)
- License: [MIT](LICENSE)
