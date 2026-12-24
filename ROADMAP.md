# Elauncher Roadmap

Current release: **v2.2.0** (Universal open-source Windows launcher — built with .NET 10 WPF + WebView2).

## Shipped in v2

| Area | Scope | Status |
|---|---|---|
| **Core & Pack Architecture** | Universal `Paths`, `ModuleHost`, Config v2 + migration, `ServicesModule` with SHA-256-verified declarative packs (`*.pack.json`), generic CLI/HTTP Ask & Capture | **Done** |
| **Setup Wizard & Smart Scanner** | First-run onboarding wizard (`en` / `ar` RTL with Western digits `0-9`) + multi-source app discovery (`Start Menu`, `Registry`, `AppX`, `WinGet`, `Steam/Epic`, `CLI`, `Repos`) | **Done** |
| **Setup Updater & WU Shield** | Unified updater across `winget`, `choco`, `npm`, `pnpm`, `rustup`, `cargo`, `uv`, `pip`, `scoop`, and `Windows Update`, daily/weekly background scan notifications, `onedrive`/`python` default blocklist, Restart guard, optional closing of background apps started by installers, Windows Startup Apps manager, allowlisted UAC elevation broker, and reversible **Manual-Only** / **Full Disable** Windows Update Shield | **Done** |
| **Clean Uninstaller** | Built-in uninstaller & leftover cleaner supporting **Win32**, **MSI**, **Inno Setup**, **Store/AppX** (`Remove-AppxPackage`), **WinGet**, and **Portable** apps, UAC elevated `HKLM`/`Program Files`/Scheduled Tasks cleanup (`--elevated clean-uninstall`) with `.reg` and task backups and Recycle Bin deletion; offers only what belongs to the program (2.1.1) | **Done** |
| **AI Hub & Organizer** | Passive CLI/Ollama/LM Studio discovery, resilient `PATH` lookup, DPAPI-encrypted API secrets, read-only MCP/skill explorer, rule + AI catalog categorization with a privacy gate (`item-N` opaque keys) and batch undo | **Done** |
| **Themes, Shortcuts & Customization** | Taskbar-resident window + minimize-to-tray + contextual Spotlight pin, inline calculator & currency converter, full-page Settings, WCAG AA presets (*Amber Terminal*, *Graphite*, *Paper*, *High Contrast*), keymap conflict detector, saved window layouts, portable `.elprofile.json`, full sidebar customization (`Flat`/`Pills`/`Minimal`, width slider, drag/reorder, rename, hide), built-in GitHub Feedback & ★ Star links | **Done** |
| **Auto-Update & Verification** | GitHub Releases auto-updater with SHA-256 verification, `SHA256SUMS.txt` release integrity manifests, `node --check` + Playwright CDP smoke checks, WCAG contrast audit, security audit ([AUDIT-V2-SECURITY.md](AUDIT-V2-SECURITY.md)), AI onboarding ([AGENTS.md](AGENTS.md)) | **Done** |
| **Low Memory & Complete Arabic (2.1)** | Page paused and memory returned to Windows while in the tray, with a memory budget in the release gate ([docs/memory.md](docs/memory.md)); views, dialogs and tray menu in Arabic, with an automatic check of the main ones; light theme with a matching window backdrop; live Kinlink tile and working workspace builder | **Done** |
| **Made for Any PC (2.2)** | No assumed programs, one-time cleanup of the old starter list with undo, real program files behind every entry, 16 categories decided by evidence, size 80% to 175%, full screen and maximize on every screen, multi-selection, background self-update, fast quit | **Done** |

## Planned / Exploring

0. **Signed updates and a signed administrator helper** — sign `latest.json` with a key kept off GitHub, and install the helper under Program Files. What it needs: [AUDIT-V2-SECURITY.md](AUDIT-V2-SECURITY.md#not-done-yet).
1. **Contextual Spotlight Pin (`#btnKeep`) — Implemented** — automatically hidden in default Taskbar mode and appears dynamically whenever Spotlight click-away mode (`hideOnBlur = true`) is enabled; default updater blocklist protects `onedrive` + `python` and warns on `dev-runtime` packages.
2. **WinGet / Scoop community manifest** — publish Elauncher directly to WinGet & Scoop alongside GitHub Releases.
3. **Expanded Spotlight Extensions** — unit converter, color swatches, Live Window Switcher, Audio/Brightness controls, and File Locksmith-lite.
4. **Custom Plugin Hooks** — lightweight JSON/script action packs with sandboxed timeouts and permission manifests.

## Design Principles

- **Clean Desktop First:** Shortcuts are moved safely into `%LOCALAPPDATA%\Elauncher\Shortcuts` with full undo history, never destroyed.
- **No Silent Telemetry or Bloat:** Everything lives locally in `%APPDATA%\Elauncher`; only explicit AI queries, optional live currency rate refreshes, or GitHub update checks touch the network.
- **Safe by Construction:** Shell inputs are never interpolated, secrets stay DPAPI-encrypted, and UAC actions route through an allowlisted elevation broker.
