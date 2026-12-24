# Elauncher — AI Contributor & Continuation Guide

Universal Windows 10/11 desktop app launcher, PC updater, clean uninstaller, AI hub, and customization deck built with **.NET 10 WPF + WebView2** and vanilla modular **JavaScript / CSS**.

> This repository stays **100% universal and free of personal paths, credentials, or private extensions**. Machine-specific services and private branding belong in external declarative packs (`*.pack.json` imported at runtime), never hardcoded in source. Every markdown/source change must pass `tools\check-universal.ps1`.

---

## Quick Status (`v2.2.0`)

- **Target framework:** `net10.0-windows10.0.19041.0` (`UseWPF`, x64/portable per-user install under `%LOCALAPPDATA%\Programs\Elauncher\`)
- **App data:** `%APPDATA%\Elauncher\` (`config.json` v2 schema, DPAPI `secrets.bin`, `backups\`, `logs\`, `packs\`, `wushield\`, `organise-undo.json`; overrideable via `ELAUNCHER_DATA`)
- **Local state:** `%LOCALAPPDATA%\Elauncher\` (`Shortcuts\`, `Notes\`, `jobs\`, `icons\`, `webview\`)
- **Latest shipped features through `v2.2.0`:**
  - `v2.2.0`: no assumed programs, real program files, evidence-based categories, whole-window size, full screen, multi-selection, background self-update, fast quit. Release notes: `docs/releases/2.2.0.md`
  - `v2.1.1` is a safety release: Clean Uninstall offers only what belongs to the program, and updates no longer close the user's programs. Release notes: `docs/releases/2.1.1.md`
  - Resting in the tray (`docs/memory.md`), complete Arabic UI (`ui/ar.js`), theme-aware window backdrop, live Kinlink tile, and a working workspace builder. Release notes: `docs/releases/2.1.0.md`
  - Taskbar-visible main window + minimize-to-tray default + contextual Spotlight pin (`hideOnBlur` mode)
  - Inline calculator & currency converter (`Core\CurrencyRates.cs`)
  - Setup Updater (`winget`, `choco`, `npm`, `pnpm`, `rustup`, `cargo`, `uv`, `pip`, `scoop`, `Windows Update`) + Startup Apps manager + optional closing of background apps started by installers (`InstallerApps.cs`, off by default) + RestartGuard (`Core\RestartGuard.cs`) + `onedrive`/`python` default blocklist
  - Built-in Clean Uninstaller (`Modules\Scanner\CleanUninstaller.cs`) across Win32, MSI, Inno Setup, Microsoft Store/AppX (`Remove-AppxPackage`), WinGet, and Portable apps, plus allowlisted UAC cleanup (`--elevated clean-uninstall`, bound to the SHA-256 of the approved list) with `.reg` and task backups + Recycle Bin deletion and post-uninstall Scan PC auto-refresh
  - Program Scanner (7 sources: Start Menu, Registry, AppX, WinGet, Games, CLI PATH, Repos) + privacy-gated AI Organizer (opaque `item-N` keys, fields with paths or addresses dropped, username removed) + Windows Update Shield + Feedback modal (`Core\GithubLinks.cs`) + `SHA256SUMS.txt`

---

## Architecture Map

### Root C# (`*.cs`)
- `App.xaml.cs` — single-instance named-pipe routing, `--tray`, `--selftest`, CLI forwarding, `--elevated` worker entry
- `MainWindow.xaml.cs` — WPF host window, WebView2 message dispatch (`mod` / `openCleanUninstall` / settings / feedback), tray icon, global hotkeys, config persistence (`ScheduleSave` / immediate `SaveCatalog` flush)
- `Catalog.cs` — config v1/v2 model & migration, `GetEffectivePathDirs()`, shortcut resolution, app launch
- `MainWindow.Placement.cs` — size, place, maximized and full screen, in real pixels
- `Starter.cs` — the two folders a new catalog starts with. `Upgrade.cs` — the one-time upgrade to 2.2.0 (backup first, `UpgradeRev`)
- `Cli.cs` — headless CLI (`--list`, `--find`, `--launch`, `--scan`, `--updates`, `--wu-status`, `--ai`, `--modules`, `--services`)
- `Updater.cs` — GitHub Releases auto-updater: resumable background download into `updates\`, SHA-256 checked after the download and again before the start, installed on quit or on request
- `Store.cs`, `Launcher.cs`, `Desktop.cs`, `Games.cs`, `Gpu.cs`, `Layout.cs`, `Search.cs`, `Ask.cs`, `Capture.cs`, `SysActions.cs`, `Native.cs` — catalog persistence, process management, tidy desktop shortcuts, Steam/Epic games + GPU busy gate, Everything (`es.exe`) search, quick notes, Recycle Bin P/Invoke

### `Core/`
- `Paths.cs` — canonical `ELAUNCHER_DATA`, `AppData`, `LocalAppData`, `logs`, `jobs`, `secrets.bin` paths
- `ModuleHost.cs` — async module router (`IAsyncModule` / `ILauncherModule`)
- `Elevated.cs` & `Elevation.cs` — allowlisted UAC helper (`WuShieldSet`, `WuShieldRestore`, `WuApply`, `PkgUpdate`, `RestorePoint`, `CleanUninstall`) with strict regex & path guards + NDJSON job logs
- `PathGuard.cs` — the one guard for every path that may be removed (app and administrator helper). `RecycleBin.cs` — refuses what the bin would not keep, stops if Windows would delete for good, never shows a window. `FolderContents.cs` — how many files a folder still holds. `PcEdge.cs` — the registry, folders, Recycle Bin, UAC start and scheduler behind replaceable functions, for tests
- `CatalogImport.cs` — what an imported catalog may never change (update address, packs, AI endpoints, program paths)
- `Packs.cs` & `EditionKey.cs` — SHA-256-verified declarative pack loader and optional edition branding key
- `Secrets.cs` — Windows DPAPI (`DataProtectionScope.CurrentUser`) API key store (`secrets.bin`)
- `RestartGuard.cs` — aborts unwanted pending Windows shutdowns triggered by installers when enabled
- `CurrencyRates.cs`, `GithubLinks.cs`, `KeymapHelper.cs`, `Onboard.cs`, `ProfileBundle.cs`

### `Modules/`
- `Scanner/` — `ProgramScanner.cs`, `Categorizer.cs` + `KnownPrograms.cs` + `Data\known-programs.txt` (the list of known programs: sorted, one per line, add new ones there), `OldCategories.cs` (rules up to 2.1.1, frozen), `RealFile.cs` (the program file behind a shortcut, stub, shim or Store app; never runs anything), `CleanUninstaller.cs`, `Ownership.cs` (does this folder or key belong to the program?), `StartupSwitch.cs` (Task Manager's on/off switch), `Sources\` (`AppxSource`, `CliPathSource`, `GamesSource`, `RegistryUninstallSource`, `ReposSource`, `StartMenuSource`, `WingetSource`)
- `Updater/` — `SetupUpdater.cs`, `TopgradeRunner.cs`, `UpdateModels.cs`, `Sources\` (`Cargo`, `Choco`, `Npm`, `Pip`, `Pnpm`, `Rustup`, `Scoop`, `Uv`, `WindowsUpdate`, `Winget`)
- `Ai/` — `AiHub.cs`, `Organizer.cs`, `Providers\` (`Cli`, `Ollama`, `OpenAiCompatible`, `Pack`)
- `WuShield/` — `WuShield.cs` (edition-aware Windows Update policies + snapshots + `.reg` revert)
- `Services/` — `ServicesModule.cs` (runs pack-defined local services)
- `Onboard/` — runs `kl onboard` for the setup wizard's workspace builder; the questions come from the engine, `ui/wizard.js` only holds the labels
- `Kinlink/` — read-only Home tile. `KinlinkTile.cs` is the only reader of `kl tile` v1 output (typed, bounded, allowlisted). `kinlink.exe --open` is passed only for an allowlisted screen and only after `tile` has answered; approvals and searches stay in Kinlink's window

### `ui/`
Vanilla JS modules loaded inside `ui/index.html`, attached to `window.EL`:
- `app.js` (core state, WebView2 bridge, grid/list/spotlight, context menus, feedback modal)
- `ar.js` (Arabic for built-in names and host messages via `EL.loc`, and counted nouns via `EL.arCount`; other text sits inline as `tr("…", "…")` / `t("…", "…")`)
- `care.js` (file location, missing entries, upgrade note, self-update window), `selection.js` (selecting several entries)
- `themes.js`, `settings.js`, `scanner.js`, `uninstall.js`, `updates.js`, `wushield.js`, `organize.js`, `ai.js`, `apps.js`, `services.js`, `wizard.js`, `kinlink.js`, `style.css`

### `tests/` & `tools/`
- `tests/EmilyLauncher.Tests/` — 440+ xUnit tests. `FakePc.cs` is a pretend PC (own folders, private registry hive, recorder for the Recycle Bin); `NothingReal.cs` blocks real elevation, uninstallers, recycling, task removal and shutdown calls in every test (`AssemblyInfo.cs` disables parallel test execution so `ELAUNCHER_DATA` env overrides never race across suites)
- `tools/verify-v2.ps1` — canonical 9-stage release & CI gate
- `tools/measure-memory.ps1` — RAM, reserved memory, CPU and hotkey time of an isolated copy; `-Gate` is stage 9. Results and what was tried: `docs/memory.md`
- `tools/cdp-smoke.mjs` — Playwright headless WebView2 smoke test & screenshot generator (31+ views across English LTR and Arabic RTL themes). It talks to `tests/fixtures/kl-stub.mjs`, never to an installed Kinlink; `--engine <kl.exe>` runs the workspace builder part against a real engine
- `tools/cdp-window.mjs` — second half of stage 8: first run on an empty profile, the upgrade of a 2.1.1 catalog, window states measured by Windows, selection, sort again, sizes and narrow windows, a self-update with a stand-in installer, quit time
- `tools/contrast-check.mjs` — checks all 64 theme text/background color pairs against WCAG AA (`>= 4.5:1`)
- `tools/check-universal.ps1` — enforces zero personal paths, emails, IPs, or blocked patterns across core code, UI, and docs

---

## Engineering & Security Invariants

Do not weaken any of these:

1. **Zero Shell Interpolation:** Always pass `ProcessStartInfo.ArgumentList` with full System32 paths where appropriate (`sc.exe`, `schtasks.exe`). Never assemble shell strings from user or package input.
2. **Allowlisted UAC (`Core/Elevated.cs`):** Every `--elevated` verb must validate IDs/paths with strict allowlists and regexes. Non-admin direct invocation must exit cleanly (`2` bad args, `3` not admin). `clean-uninstall` only accepts manifests inside `Paths.JobsDir` matching `clean-*.json`, only with the `--sha256` of the exact approved bytes, and removes only what `PathGuard.HelperMayRemoveFolder` and the registry and task allowlists permit. Tools it starts come from `Elevated.HelperTool`, never from PATH.
3. **Resilient PowerShell Execution:** Non-terminating PowerShell cmdlet failures (such as `Remove-AppxPackage`) exit `0` unless wrapped with `-ErrorAction Stop` and `exit 1`. Keep that guard whenever running PowerShell commands programmatically.
4. **AI Privacy Gate (`Modules/Ai/Organizer.cs` & `ProgramScanner.cs`):** Never send local filesystem paths, drive letters (`C:\`), usernames, URLs, or secrets to external AI providers. Keep `Organizer.SanitizeField` + opaque surrogate keys (`item-N`) + `SerializeSafePrompt` intact.
5. **UI Syntax & Contrast:** Every edit to `ui/*.js` must pass `node --check`. Keep Arabic (`language === "ar"`) RTL clean with **Western digits `0-9` only**, and ensure any UI theme token changes pass `node tools\contrast-check.mjs`.
6. **Non-Blocking Saves:** `MainWindow` UI updates can come from background threads; mutate/save config cleanly via Dispatcher / `SaveCatalog`.
7. **Live State Safety:** Isolated tests and CDP smoke scripts MUST override `ELAUNCHER_DATA` to a temporary directory — never mutate `%APPDATA%\Elauncher\config.json` or `secrets.bin` during verification.

8. **Never Remove or Close What Is Not Certain:** Clean Uninstall offers a folder only if `Ownership` can tie it to the program, says what it left alone, ticks nothing while the program is installed, and never ticks AppData, a folder that still holds a file, or a link, startup entry or task that still opens something. Removal stops and shows the new list if anything differs from the list the user saw. After an uninstall it keeps the original target and never searches again. A failed backup stops the removal. The page sends item IDs only; the host checks them against its own last scan. During updates only windowless processes descending from the package manager are asked to close, never by force. New cases go into `CleanUninstallSafetyTests.cs` first.

9. **Resting in the Tray:** A few seconds after hiding, `MainWindow.RestAsync` pauses the page and returns our memory to Windows. `Post` wakes the page first, because it does real work with some messages (auto-tidy adds the catalog entries). Send everything through `Post`, and do not rely on a page timer while hidden. If the page's process ends or it stops answering, `ReplacePage` starts a new one at once and delivers what was posted meanwhile, so a new page must work from `init` alone.

10. **The Catalog Belongs to the User:** Never put a program into a catalog that the scan did not find on this PC. Never remove, move or re-categorize an entry the user added or chose: `AppEntry.AutoCat` says what Elauncher picked, and if `Cat` differs, the user chose it. Changes to many entries need a preview or an undo. An entry from a pack (`Pack`) is not ours to change.

11. **Size and Window:** The size setting is WebView2's `ZoomFactor`, so page sizes are ordinary CSS pixels and the narrowest page is about 190 px wide. Close must stay visible at every width.

---

## Standard Development, Build & Release Workflow

### 1. Run full verification after code or UI changes
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\verify-v2.ps1
```
This runs all 9 gates:
1. `dotnet build -c Release` (`0` warnings, `0` errors)
2. `tools\check-universal.ps1` (`0` personal references)
3. `node --check ui\*.js` + `node tools\contrast-check.mjs` (WCAG AA)
4. `dotnet test tests\EmilyLauncher.Tests\EmilyLauncher.Tests.csproj -c Release`
5. `.\build.ps1 -NoShortcut`
6. Isolated fresh-profile CLI checks (`--selftest`, `--modules`, `--scan`, `--updates`, `--wu-status`, `--ai`, `--elevated` injection gate)
7. Isolated config migration & pack parity checks
8. Playwright CDP UI smoke (`tools\cdp-smoke.mjs` and `tools\cdp-window.mjs`, `0` console/page errors, no English left in the Arabic UI, no see-through screenshots, live config SHA-256 unchanged)
9. Memory budget (`tools\measure-memory.ps1 -Gate`: open, in the tray, and the time to come back)

### 2. Bump version & package installer
Update version strings together before packaging:
- `EmilyLauncher.csproj` (`<Version>`, `<AssemblyVersion>`, `<FileVersion>`)
- `installer\Elauncher.iss` (`AppVersion`, `AppNumericVersion`)
- `Updater.cs`, `README.md`, `ROADMAP.md`, `docs/releases/X.Y.Z.md` (new file)
- `ui\app.js` and `ui\settings.js` (fallback & preview version strings)

Then package:
```powershell
.\build.ps1 -Package -Notes "vX.Y.Z: concise summary"
```
This builds `dist\Elauncher.exe`, compiles `releases\Elauncher-Setup-X.Y.Z.exe` via Inno Setup 6, and writes `releases\latest.json` plus `releases\SHA256SUMS.txt`.

### 3. Publish GitHub Release
- Copy `docs/releases/X.Y.Z.md` to a temp file, add the checksums, and pass it as `--notes-file` to `gh release create` (never inline PowerShell multi-line double-quoted strings).
- Include the exact `SHA-256` checksums from `releases\SHA256SUMS.txt` in the release notes and upload **all three** release assets:
  - `releases\Elauncher-Setup-X.Y.Z.exe`
  - `releases\latest.json`
  - `releases\SHA256SUMS.txt`
- **Local silent installer pitfall (Windows):** Inno Setup's `[Run]` launches `Elauncher.exe --tray`. Calling `Start-Process ... -Wait` inside automation can wait on the tray child handle; trigger via Shell `ShellExecute` and verify `DisplayVersion` in `HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{B7A2D9E4-5C1F-4E6A-9D3B-7E1A0C4F2A11}_is1`.

---

## Good Next Directions (see `ROADMAP.md`)

1. Live interactive smoke test of Clean Uninstall UAC elevation (`HKLM`/`Program Files`), Microsoft Store `Remove-AppxPackage`, and `winget uninstall` on a disposable app.
2. WinGet / Scoop community package manifests.
3. Additional Spotlight extensions (unit converter, audio/brightness quick controls, live window switcher).
4. Sandboxed JSON/script custom plugin hooks.
