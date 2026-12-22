# Elauncher Roadmap

Current release: **v2.0.7** (Universal open-source Windows launcher — built with .NET 10 WPF + WebView2).

## Shipped in v2

| Area | Scope | Status |
|---|---|---|
| **Core & Pack Architecture** | Universal `Paths`, `ModuleHost`, Config v2 + migration, `ServicesModule` with SHA-256-verified declarative packs (`*.pack.json`), generic CLI/HTTP Ask & Capture | **Done** |
| **Setup Wizard & Smart Scanner** | First-run onboarding wizard (`en` / `ar` RTL with Western digits `0-9`) + multi-source app discovery (`Start Menu`, `Registry`, `AppX`, `WinGet`, `Steam/Epic`, `CLI`, `Repos`) | **Done** |
| **Setup Updater & WU Shield** | Unified updater across `winget`, `choco`, `npm`, `pnpm`, `rustup`, `cargo`, `uv`, `pip`, `scoop`, and `Windows Update`, daily/weekly background scan notifications, allowlisted UAC elevation broker, and reversible **Manual-Only** / **Full Disable** Windows Update Shield | **Done** |
| **AI Hub & Organizer** | Passive CLI/Ollama/LM Studio discovery, DPAPI-encrypted API secrets, read-only MCP/skill explorer, rule + AI catalog categorization with path/username sanitization and batch undo | **Done** |
| **Themes, Shortcuts & Customization** | Full-page Settings, WCAG AA presets (*Amber Terminal*, *Graphite*, *Paper*, *High Contrast*), keymap conflict detector, saved window layouts, portable `.elprofile.json`, full sidebar customization (`Flat`/`Pills`/`Minimal`, width slider, drag/reorder, rename, hide) | **Done** |
| **Auto-Update & Verification** | GitHub Releases auto-updater with SHA-256 verification, Release workflow, Playwright CDP smoke checks, WCAG contrast audit, security audit ([AUDIT-V2-SECURITY.md](AUDIT-V2-SECURITY.md)) | **Done** |

## Planned / Exploring

1. **Contextual Spotlight Pin (`#btnKeep`) — Implemented** — automatically hidden in default Taskbar mode and appears dynamically whenever Spotlight click-away mode (`hideOnBlur = true`) is enabled; default updater blocklist protects `onedrive` + `python` and warns on `dev-runtime` packages.
2. **Optional auto-download & staged installer** — pre-verify installer in background when idle so clicking **Update** swaps immediately.
3. **WinGet / Scoop community manifest** — publish Elauncher directly to WinGet & Scoop alongside GitHub Releases.
4. **Expanded Spotlight Extensions** — unit converter, color swatches, Live Window Switcher, Audio/Brightness controls, and File Locksmith-lite.
5. **Custom Plugin Hooks** — lightweight JSON/script action packs with sandboxed timeouts and permission manifests.

## Design Principles

- **Clean Desktop First:** Shortcuts are moved safely into `%LOCALAPPDATA%\Elauncher\Shortcuts` with full undo history, never destroyed.
- **No Silent Telemetry or Bloat:** Everything lives locally in `%APPDATA%\Elauncher`; only explicit AI queries, optional live currency rate refreshes, or GitHub update checks touch the network.
- **Safe by Construction:** Shell inputs are never interpolated, secrets stay DPAPI-encrypted, and UAC actions route through an allowlisted elevation broker.
