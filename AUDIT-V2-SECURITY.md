# Elauncher v2 Security Self-Audit (`AUDIT-V2-SECURITY.md`)

**Date:** 2026-12-22
**Scope:** Adversarial (`interrogate`) review of `Core/Elevation.cs`, `Core/Elevated.cs`, `Modules/WuShield/WuShield.cs`, `Modules/Updater/`, `Core/Packs.cs` (+ `Modules/Services/ServicesModule.cs`), `Modules/Ai/Organizer.cs` (+ `Modules/Ai/AiHub.cs`, `Modules/Ai/Providers/CliProvider.cs`), and `Core/Secrets.cs`.
**Intent:** Verify that Elauncher v2 upholds all security & privacy invariants: no silent elevation or command injection, SHA-256-gated pack execution, strictly allowlisted WU registry/service ownership, zero path/username/secret leakage in AI payloads and MCP/skill inventories, and DPAPI-encrypted secret storage.

---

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
| **Elevation arg validation** | `EmilyLauncher.exe --elevated pkg-update --source winget --ids "x&calc" --job t1` | Exit code `2`, stderr: `Invalid package ID 'x&calc'.` Executed nothing. |
| **Elevation privilege gate** | `EmilyLauncher.exe --elevated wu-shield set manual --job t2` (unelevated) | Exit code `3`, stderr: `Elevation required: this command must run as administrator.` |
| **Elevation test suite** | `dotnet test tests\EmilyLauncher.Tests -c Release --filter ElevatedTests` | Covers valid allowlisted verbs, shell metacharacters (`&`, `;`), disallowed sources (`npm`), path traversal in `--snapshot` and `--job`. |
| **WU Shield ownership & snapshot** | `EmilyLauncher.exe --wu-status --json` + `WuShieldTests` | Reports `EditionId=Core`, `Manual-Only (set outside the launcher)`, `OwnedByLauncher=false` for external policies; `ValidateSnapshot` rejects non-owned keys (`TargetReleaseVersion`), invalid `AUOptions`, invalid `WuauservStart`. |
| **AI payload sanitization & CLI read-only gate** | `EmilyLauncher.exe --ai --json` + `OrganizerTests` + `AiHubAndSecretsTests` | Passive detection leaves all CLI `version=""`; `Organizer.SerializeSafePrompt` strips & blocks `:\`, `\Users\`, `\\`, `%ENV%`, and username; `CliProvider` refuses execution unless `--help` confirms read-only flags. |
| **DPAPI Secrets & MCP/Skill inventory** | `AiHubAndSecretsTests.Secrets_DpapiRoundTrip_EncryptsAndDeletesCleanly` + `McpParser_*` | `secrets.bin` encrypted with `DataProtectionScope.CurrentUser`; raw bytes contain no plaintext key; MCP parser drops secret-named servers and ignores `env`/`args`. |
| **Full test suite** | `dotnet test tests\EmilyLauncher.Tests -c Release -nologo` | **68/68 passed** (0 failed, 0 skipped). |

## Remaining Notes
- **Elevation execution path (`Verb = "runas"`):** Interactive UAC approval cannot be automated inside non-elevated tests; argument parsing, validation, non-admin refusal (exit `3`), and snapshot/`.reg` generation are all covered by automated tests and direct CLI invocation.
- **No silent elevation / no network listeners:** Confirmed no pre-registered elevated scheduled tasks and `Cli.Serve` binds only to user-ACL `NamedPipeServerStreamAcl`.
