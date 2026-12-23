# Elauncher v2 Security Self-Audit (`AUDIT-V2-SECURITY.md`)

This is our own review, not an independent audit. It has two parts: the review of 2.1.0 (2026-12-23), fixed in 2.1.1, and the first one from 2026-12-22.

The first review **did not cover Clean Uninstall, its administrator command, or the closing of apps during updates**. Serious mistakes were in exactly those parts: 2.0.3 to 2.1.0 could remove folders of other programs and close the user's own programs without saving. See [the release notes of 2.1.1](docs/releases/2.1.1.md).

---

## Review of 2.1.0, fixed in 2.1.1

Every fix has a test. Those that could be written against the old code were run there first and failed.

| Area | What was wrong | What holds now | Tests |
|---|---|---|---|
| **Which folder belongs to a program** | The folder of the exe counted as the program's folder (Downloads, `npm`, `.cargo`), and a shared company folder too | `Ownership` needs the uninstall entry, the path or the exact name, and refuses folders that hold another installed program or a `PATH` folder. `PathGuard` protects Windows, shared and personal folders, also behind links, short names and substituted drives | `C1_*` |
| **Which program** | Searched again after the uninstall; part of a name was enough | One target per session, never searched again; exact name or matching path; another name is confirmed first | `C2_*`, `I3_*` |
| **Closing apps during updates** | Everything started since a snapshot was closed, then killed; on by default | Off by default. Only descendants of the package manager without a window, asked politely, never killed | `C3_*` |
| **Administrator helper** | Trusted a file that could change after approval; blocked only exact folders | The approved list is bound by SHA-256 and read once; only program folders in Program Files (up to two levels) and ProgramData (one level); links refused | `I1_*` |
| **Tools run as administrator** | Looked up on the user's `PATH` | System32, the Chocolatey folder and the installed WinGet package only | `I2_*` |
| **Ticked by default** | Everything, even before the uninstall | Nothing until the program is gone; user data and folders that still hold a file never | `I4_*`, `N1_*`, `N3_*` |
| **Undo** | A failed backup was ignored; items could bypass the Recycle Bin; task files were removed behind the scheduler's back | No backup, no removal; what the bin would not keep is refused; tasks are exported and removed through the scheduler | `I5_*` |
| **What the page may ask for** | Any path or key | Only IDs from the host's own last scan; the registry allowlist always applies | `I6_*` |
| **Imported catalogs** | Brought their own update address, approved packs, AI endpoints and program paths | These always stay as they are | `I7_*` |
| **Service packs** | Added shortcuts were not shown; the file was read again after approval; old approvals survived a change | Shortcuts are shown; approval counts only for the content shown; a change clears approved actions | `I8_*` |

### Second look at 2.1.1, before its release

A separate re-check attacked the fixes above and found three gaps and six smaller ones. All were closed before 2.1.1 was published. The tests are in `RecheckTests.cs` and `NewIn211Tests.cs`; they failed on the sources the re-check saw, except where a part did not exist there.

| Finding | What was wrong | What holds now | Tests |
|---|---|---|---|
| **N1** | After an uninstall, the program's folder was ticked although files of the user or of another program were in it. Shortcuts, startup entries and tasks that opened such files were ticked too | Only an empty folder is ticked. Files left in it are counted, hidden ones too, and a few are named. The helper refuses a folder that got more files after the approval. A link is ticked only if what it opens is missing | `N1_*` |
| **N2** | A program installed again while the list was open was removed | Before removing, everything is compared with the list that was shown. If the program is back or a chosen item differs, nothing is removed | `N2_*` |
| **N3** | An updated program, or one with outdated paths in its entry, counted as gone | Not gone while its uninstaller exists, while another entry has the same program, or while Steam or Windows Installer would remove it and it is still listed | `N3_*` |
| **Minor 1** | Apps the user started from an Explorer or browser that an installer had opened counted as the installer's | What starts from Explorer, browsers, terminals, editors and game stores is not followed | `Minor1_*` |
| **Minor 2** | A shortcut's target was remembered until the app restarted | Read again when the file has changed | `Minor2_*` |
| **Minor 3** | For paths over 260 characters, Windows asked whether to delete for good | Refused beforehand. No Windows question can appear, and if Windows would delete anything for good, it is stopped | `Minor3_*` |
| **Minor 4** | Tools run as administrator got the user's variables, such as `ChocolateyInstall` and `PSModulePath` | They get the machine's variables; of the user's, only the usual folders, names and proxy addresses | `Minor4_*` |
| **Minor 5** | The helper accepted some folders of Windows, such as `Windows Kits` and `Hyper-V` | Added to the protected list | `Minor5_*` |
| **Minor 6** | Any pending shutdown was cancelled after an uninstall | Only after exit code 1641, "a restart was started". Windows cannot say who scheduled one, so a user's own could still be cancelled in that single case | `Minor6_*` |

### Not done yet

1. **Updates are not signed.** The installer and its SHA-256 come from the same release, so whoever can publish there can change both. Signing `latest.json` would need:
   - An ECDSA P-256 key pair (built into .NET). The private key stays offline, never on GitHub or in a build service, with a backup in a second place.
   - A second key pair for replacement. Both public keys are built into the app, so a lost or stolen key does not lock everybody out.
   - A separate signature file, `latest.json.sig`, over the exact bytes of `latest.json`, uploaded with each release. `latest.json` already holds the version and the installer's SHA-256, so this covers the installer too.
   - In the app: load both files, check the signature before reading anything, and refuse if it is missing or wrong. The fallback to the GitHub API has no signature and must go. Custom update addresses need a key of their own, or a clear warning.
   - In `build.ps1`: a signing step that the owner runs by hand.
   - The first version that checks signatures still arrives unsigned. Protection starts with the update after it.
2. **The administrator helper is the app itself, in a folder the user can write to.** A program running under the same account can replace it, or set environment variables that .NET reads at start, and gets administrator rights at the next approval. On a PC where the Windows prompt (UAC) is switched off, it needs no approval. This needs a small signed helper under Program Files.
3. **Windows Update Shield with a separate administrator account** stores its snapshots in that account's profile, where the user does not see them. Fixing it means handing the user's folder to the helper and checking it, which belongs with the signed helper.
4. The page has no Content-Security-Policy. No way to run foreign code in it is known.
5. Not tested automatically, because it would change the PC: the real Windows prompt, real uninstallers, real updates, real scheduled task removal, and moving things to the real Recycle Bin (tried by hand with throwaway folders).

---

## First review (2026-12-22)

**Scope:** `Core/Elevation.cs`, `Core/Elevated.cs`, `Modules/WuShield/WuShield.cs`, `Modules/Updater/`, `Core/Packs.cs` (+ `Modules/Services/ServicesModule.cs`), `Modules/Ai/Organizer.cs` (+ `Modules/Ai/AiHub.cs`, `Modules/Ai/Providers/CliProvider.cs`), and `Core/Secrets.cs`. Not covered: Clean Uninstall, the `clean-uninstall` command, closing apps during updates.

## Verified Findings (Proven & Fixed)

### 1. `--services --pack <file>` mutated live `Config.Settings.Packs` in memory (`Cli.cs`)
- **Surface:** `Core/Packs.cs` / `Cli.cs` (`Handle`, `"services"` case)
- **Defect:** When `Cli.Handle` received `{"cmd":"services","pack":"<path>"}`, it constructed a temporary `ModuleHost` backed by the caller's `cfg` reference and called `svc.ApprovePack(packPath, null, mergeSeed: false)`. Even with a no-op `save` callback, `ApprovePack` appended the pack to `cfg.Settings.Packs` in memory. Over the live UI named pipe (`MainWindow.CliRequest` passes `_cfg`), a read-only `--services --pack` CLI probe injected an unconsented pack into `_cfg`, which the next UI save would persist to `config.json`.
- **Repro / Proof:** `SecurityAuditTests.CliHandle_ServicesWithPack_DoesNotMutateLiveConfig` failed before fix (`liveCfg.Settings.Packs` became non-empty) and passes after fix (`Assert.Empty(liveCfg.Settings.Packs)`).
- **Fix:** `Cli.cs` now passes an isolated `new Config()` when `packPath` is specified so transient pack probing never mutates live config.

### 2. Unqualified `sc.exe` and `schtasks.exe` execution in elevated/service contexts (`WuShield.cs`, `ServicesModule.cs`)
- **Surface:** `Modules/WuShield/WuShield.cs` (`SetServiceStartElevated`, `RunSc`), `Modules/Services/ServicesModule.cs` (`ExecuteStepAsync`)
- **Defect:** `ProcessStartInfo("sc.exe")` (invoked under UAC elevation in `WuShield`) and `ProcessStartInfo("schtasks.exe")` relied on `CreateProcess` search order, which checks `AppContext.BaseDirectory` (`%LOCALAPPDATA%\Programs\Elauncher`, user-writable) before `System32`.
- **Fix:** Both now resolve `Path.Combine(Environment.SystemDirectory, "sc.exe")` and `Path.Combine(Environment.SystemDirectory, "schtasks.exe")`.

### 3. `NpmSource` and `PnpmSource` allowed leading hyphens in package names (`NpmSource.cs`, `PnpmSource.cs`)
- **Surface:** `Modules/Updater/Sources/NpmSource.cs`, `PnpmSource.cs`
- **Defect:** `^(?:@[A-Za-z0-9._\-]+/)?[A-Za-z0-9._\-]+$` matched package IDs starting with `-` (e.g., `--ignore-scripts`, `-f`, `@scope/--bad`). In `NpmSource.LookupReleaseNotesAsync`, `pkgName` is passed directly as an argument to `npm view <pkg> repository.url --json`, allowing CLI flag interpretation if an untrusted ID started with `-`.
- **Repro / Proof:** `SecurityAuditTests.NpmAndPnpm_PackageNameRegex_RejectsLeadingHyphensAndMetachars` validates rejection of `--ignore-scripts`, `-f`, `@-bad/pkg`, `@scope/--bad`, `pkg&calc`.
- **Fix:** Tightened both regexes to `^(?:@[A-Za-z0-9][A-Za-z0-9._\-]*/)?[A-Za-z0-9][A-Za-z0-9._\-]*$`.

### 4. `PackLoader.IsInsideVarsRoot` accepted non-rooted var values (`Core/Packs.cs`)
- **Surface:** `Core/Packs.cs` (`IsInsideVarsRoot`)
- **Defect:** Any var value (including relative strings like `"."` or `"fast"`) was passed to `Path.GetFullPath(...)`, resolving relative to `Environment.CurrentDirectory` and treating paths inside the launcher's working directory as eligible for `touch`/`remove` steps.
- **Repro / Proof:** `SecurityAuditTests.PackLoader_IsInsideVarsRoot_RejectsRelativeDotAndTraversal` verifies `"."` and `"fast"` no longer authorize paths under `Environment.CurrentDirectory`, and `..` traversal outside `${root}` is rejected.
- **Fix:** `IsInsideVarsRoot` now skips any expanded var value where `Path.IsPathRooted(expanded)` is `false`.

---

## Verified Boundary Checks (Command Evidence)

| Area | Check / Command | Observed Result |
|---|---|---|
| **Elevation arg validation** | `Elauncher.exe --elevated pkg-update --source winget --ids "x&calc" --job t1` | Exit code `2`, stderr: `Invalid package ID 'x&calc'.` Executed nothing. |
| **Elevation privilege gate** | `Elauncher.exe --elevated wu-shield set manual --job t2` (unelevated) | Exit code `3`, stderr: `Elevation required: this command must run as administrator.` |
| **Elevation test suite** | `dotnet test tests\EmilyLauncher.Tests -c Release --filter ElevatedTests` | Covers valid allowlisted verbs, shell metacharacters (`&`, `;`), disallowed sources (`npm`), path traversal in `--snapshot` and `--job`. |
| **WU Shield ownership & snapshot** | `Elauncher.exe --wu-status --json` + `WuShieldTests` | Reports `EditionId=Core`, `Manual-Only (set outside the launcher)`, `OwnedByLauncher=false` for external policies; `ValidateSnapshot` rejects non-owned keys (`TargetReleaseVersion`), invalid `AUOptions`, invalid `WuauservStart`. |
| **AI payload sanitization & CLI read-only gate** | `Elauncher.exe --ai --json` + `OrganizerTests` + `AiHubAndSecretsTests` | Passive detection leaves all CLI `version=""`; `Organizer.SerializeSafePrompt` blocks `:\`, `\Users\`, `\\` and the username (tightened in 2.1.1: fields with a path or address are dropped as a whole); `CliProvider` refuses execution unless `--help` confirms read-only flags. |
| **DPAPI Secrets & MCP/Skill inventory** | `AiHubAndSecretsTests.Secrets_DpapiRoundTrip_EncryptsAndDeletesCleanly` + `McpParser_*` | `secrets.bin` encrypted with `DataProtectionScope.CurrentUser`; raw bytes contain no plaintext key; MCP parser drops secret-named servers and ignores `env`/`args`. |
| **Full test suite** | `dotnet test tests\EmilyLauncher.Tests -c Release -nologo` | 68 tests at the time of this review; 370+ in 2.1.1. |

## Remaining Notes
- **Elevation execution path (`Verb = "runas"`):** Interactive UAC approval cannot be automated inside non-elevated tests; argument parsing, validation, non-admin refusal (exit `3`), and snapshot/`.reg` generation are all covered by automated tests and direct CLI invocation.
- **No network listeners:** No pre-registered elevated scheduled tasks and `Cli.Serve` binds only to user-ACL `NamedPipeServerStreamAcl`.
