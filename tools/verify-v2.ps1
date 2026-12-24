param(
    [string]$PackPath = "",
    [string]$MigrationSourceConfig = "",
    [switch]$SkipCdp
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

function Fail([string]$msg) {
    Write-Host "FAILED: $msg" -ForegroundColor Red
    exit 1
}

function Step([string]$title) {
    Write-Host ""
    Write-Host "==> $title" -ForegroundColor Cyan
}

function Invoke-LauncherCli([string]$ExePath, [string[]]$ArgList, [string]$DataDir) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ExePath
    $quotedArgs = $ArgList | ForEach-Object {
        if ($_ -match '[\s"&|<>^]') {
            '"' + ($_ -replace '"', '\"') + '"'
        } else {
            $_
        }
    }
    $psi.Arguments = ($quotedArgs -join ' ')
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
    $psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8
    if ($DataDir) {
        $psi.EnvironmentVariables["ELAUNCHER_DATA"] = $DataDir
    }
    $p = [System.Diagnostics.Process]::Start($psi)
    $outTask = $p.StandardOutput.ReadToEndAsync()
    $errTask = $p.StandardError.ReadToEndAsync()
    $p.WaitForExit()
    return [pscustomobject]@{
        ExitCode = $p.ExitCode
        Stdout   = $outTask.Result.Trim()
        Stderr   = $errTask.Result.Trim()
    }
}

Push-Location $root
$prevDataEnv = $env:ELAUNCHER_DATA
$liveCfgGuardPath = Join-Path $env:APPDATA 'Elauncher\config.json'
if (-not (Test-Path $liveCfgGuardPath)) {
    $fallbackCfg = Join-Path $env:APPDATA 'EmilyLauncher\config.json'
    if (Test-Path $fallbackCfg) { $liveCfgGuardPath = $fallbackCfg }
}
$liveCfgHashBefore = if (Test-Path $liveCfgGuardPath) { (Get-FileHash $liveCfgGuardPath -Algorithm SHA256).Hash } else { $null }
$tempFresh = Join-Path ([IO.Path]::GetTempPath()) ("el-verify-fresh-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
$tempMig = Join-Path ([IO.Path]::GetTempPath()) ("el-verify-mig-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
$tempMigV1 = Join-Path ([IO.Path]::GetTempPath()) ("el-verify-migv1-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))

try {
    # 1. Release build (0 warnings, 0 errors)
    Step "1/9 Release build (0 warnings, 0 errors)"
    $buildOut = & dotnet build EmilyLauncher.csproj -c Release -nologo -v q /p:TreatWarningsAsErrors=true 2>&1
    $buildEc = $LASTEXITCODE
    if ($buildOut) { $buildOut | ForEach-Object { Write-Host $_ } }
    if ($buildEc -ne 0) { Fail "dotnet build failed with exit code $buildEc" }

    # 2. Universal core check
    Step "2/9 Universal core guard (check-universal.ps1)"
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'tools\check-universal.ps1')
    if ($LASTEXITCODE -ne 0) { Fail "check-universal.ps1 failed" }

    # 3. UI JS syntax & theme contrast check
    Step "3/9 UI JS syntax (node --check) & theme contrast check"
    $uiJsFiles = Get-ChildItem (Join-Path $root 'ui') -Filter *.js
    if (-not $uiJsFiles.Count) { Fail "No UI JS files found under ui/" }
    foreach ($f in $uiJsFiles) {
        & node --check $f.FullName
        if ($LASTEXITCODE -ne 0) { Fail "JS syntax check failed for $($f.Name)" }
    }
    Write-Host "  node --check OK ($($uiJsFiles.Count) ui/*.js files)"
    & node (Join-Path $root 'tools\contrast-check.mjs')
    if ($LASTEXITCODE -ne 0) { Fail "contrast-check.mjs failed" }

    # 4. Unit & integration test suite
    Step "4/9 Test suite (dotnet test -c Release)"
    & dotnet test (Join-Path $root 'tests\EmilyLauncher.Tests') -c Release -nologo
    if ($LASTEXITCODE -ne 0) { Fail "dotnet test failed" }

    # 5. Publish dist without desktop shortcut
    Step "5/9 Publish dist (build.ps1 -NoShortcut)"
    & (Join-Path $root 'build.ps1') -NoShortcut
    if ($LASTEXITCODE -ne 0) { Fail "build.ps1 -NoShortcut failed" }
    $distExe = (Resolve-Path (Join-Path $root 'dist\Elauncher.exe')).Path

    # 6. Isolated fresh-profile CLI & security checks
    Step "6/9 Isolated fresh-profile checks ($tempFresh)"
    New-Item -ItemType Directory -Force -Path $tempFresh | Out-Null

    $stRes = Invoke-LauncherCli $distExe @('--selftest') $tempFresh
    if ($stRes.ExitCode -ne 0) { Fail "--selftest failed (exit $($stRes.ExitCode)): $($stRes.Stderr)" }
    $stPath = Join-Path ([IO.Path]::GetTempPath()) 'elauncher-selftest.json'
    if (-not (Test-Path $stPath)) { Fail "Selftest report missing at $stPath" }
    $stJson = Get-Content $stPath -Raw | ConvertFrom-Json
    if ($stJson.PSObject.Properties['error']) { Fail "Selftest reported error: $($stJson.error)" }
    if ($stJson.setupDone -ne $false) { Fail "Fresh profile expected setupDone=false, got $($stJson.setupDone)" }
    if ($stJson.modules.brandName -ne 'Elauncher') { Fail "Selftest modules.brandName expected Elauncher, got $($stJson.modules.brandName)" }
    Write-Host "  --selftest OK (setupDone=$($stJson.setupDone), brand=$($stJson.modules.brandName), tidy.move=$($stJson.'tidy.move'.movedOk))"

    $modRes = Invoke-LauncherCli $distExe @('--modules', '--json') $tempFresh
    if ($modRes.ExitCode -ne 0) { Fail "--modules --json failed (exit $($modRes.ExitCode))" }
    $modJson = $modRes.Stdout | ConvertFrom-Json
    if ($modJson.brandName -ne 'Elauncher') { Fail "Expected brandName=Elauncher, got '$($modJson.brandName)'" }
    if (@($modJson.packs).Count -ne 0) { Fail "Expected packs=[] on fresh profile, got $(@($modJson.packs).Count)" }
    Write-Host "  --modules --json OK (brandName=$($modJson.brandName), packs=0, modules=$($modJson.modules.Count))"

    # Warm scan benchmark (< 3000 ms)
    $null = Invoke-LauncherCli $distExe @('--scan', '--no-winget', '--json') $tempFresh
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $scanRes = Invoke-LauncherCli $distExe @('--scan', '--no-winget', '--json') $tempFresh
    $sw.Stop()
    if ($scanRes.ExitCode -ne 0) { Fail "--scan --no-winget --json failed (exit $($scanRes.ExitCode))" }
    $scanJson = $scanRes.Stdout | ConvertFrom-Json
    if (-not $scanJson.ok -or $scanJson.total -le 0) { Fail "--scan returned ok=$($scanJson.ok) total=$($scanJson.total)" }
    if ($sw.ElapsedMilliseconds -ge 3000) { Fail "Warm --scan --no-winget exceeded 3000 ms ($($sw.ElapsedMilliseconds) ms)" }
    Write-Host "  --scan --no-winget --json OK ($($scanJson.total) programs in $($sw.ElapsedMilliseconds) ms warm; internal totalMs=$($scanJson.totalMs))"

    $updRes = Invoke-LauncherCli $distExe @('--updates', '--json') $tempFresh
    if ($updRes.ExitCode -ne 0) { Fail "--updates --json failed (exit $($updRes.ExitCode))" }
    $updJson = $updRes.Stdout | ConvertFrom-Json
    if (-not $updJson.ok) { Fail "--updates --json returned ok=false" }
    Write-Host "  --updates --json OK ($($updJson.total) pending updates across $($updJson.sources.Count) sources)"

    $wuRes = Invoke-LauncherCli $distExe @('--wu-status', '--json') $tempFresh
    if ($wuRes.ExitCode -ne 0) { Fail "--wu-status --json failed (exit $($wuRes.ExitCode))" }
    $wuJson = $wuRes.Stdout | ConvertFrom-Json
    if (-not $wuJson.ok -or [string]::IsNullOrWhiteSpace($wuJson.status.editionId)) { Fail "--wu-status --json returned invalid status" }
    Write-Host "  --wu-status --json OK (edition=$($wuJson.status.editionId), classification=$($wuJson.status.classification))"

    $aiRes = Invoke-LauncherCli $distExe @('--ai', '--json') $tempFresh
    if ($aiRes.ExitCode -ne 0) { Fail "--ai --json failed (exit $($aiRes.ExitCode))" }
    $aiJson = $aiRes.Stdout | ConvertFrom-Json
    if (-not $aiJson.ok) { Fail "--ai --json returned ok=false" }
    $nonEmptyVers = @($aiJson.providers | Where-Object { -not [string]::IsNullOrEmpty($_.version) })
    if ($nonEmptyVers.Count -gt 0) { Fail "--ai --json executed version probe unexpectedly on: $($nonEmptyVers.id -join ',')" }
    Write-Host "  --ai --json OK ($($aiJson.providers.Count) providers, all version='', mcp=$($aiJson.mcpServers.Count), skills=$($aiJson.skills.Count))"

    $elevRes = Invoke-LauncherCli $distExe @('--elevated', 'pkg-update', '--source', 'winget', '--ids', 'x&calc', '--job', 't1') $tempFresh
    if ($elevRes.ExitCode -notin @(2, 3)) { Fail "--elevated injection test expected exit 2 or 3, got $($elevRes.ExitCode)" }
    Write-Host "  --elevated injection gate OK (exit=$($elevRes.ExitCode), stderr=$($elevRes.Stderr))"

    # 7. Isolated migration & pack parity checks
    Step "7/9 Isolated migration & pack parity checks ($tempMig)"
    New-Item -ItemType Directory -Force -Path $tempMig | Out-Null
    New-Item -ItemType Directory -Force -Path $tempMigV1 | Out-Null

    $srcCfgPath = $MigrationSourceConfig
    if ([string]::IsNullOrWhiteSpace($srcCfgPath)) {
        $liveCfg = Join-Path $env:APPDATA 'Elauncher\config.json'
        if (-not (Test-Path $liveCfg)) { $liveCfg = Join-Path $env:APPDATA 'EmilyLauncher\config.json' }
        if (Test-Path $liveCfg) { $srcCfgPath = $liveCfg }
    }

    if (-not [string]::IsNullOrWhiteSpace($srcCfgPath) -and (Test-Path $srcCfgPath)) {
        Copy-Item $srcCfgPath (Join-Path $tempMig 'config.json') -Force
        $origCfg = Get-Content $srcCfgPath -Raw | ConvertFrom-Json
        $expectedCount = @($origCfg.apps | Where-Object { -not $_.archived }).Count
        $migList = Invoke-LauncherCli $distExe @('--list', '--json') $tempMig
        if ($migList.ExitCode -ne 0) { Fail "Copied config --list --json failed (exit $($migList.ExitCode))" }
        $migJson = $migList.Stdout | ConvertFrom-Json
        if (-not $migJson.ok -or @($migJson.items).Count -ne $expectedCount) {
            Fail "Live config app parity failed: expected $expectedCount, got $(@($migJson.items).Count)"
        }
        if ([int]$origCfg.version -lt 2) {
            if (-not (Test-Path (Join-Path $tempMig 'config.v1-backup.json'))) {
                Fail "Migration did not create config.v1-backup.json"
            }
            Write-Host "  Live v1->v2 migration parity OK ($expectedCount apps, config.v1-backup.json created)"
        } else {
            Write-Host "  Live config app parity OK ($expectedCount apps, source already v$($origCfg.version))"
        }
    }

    # Always verify v1 -> v2 migration + config.v1-backup.json creation in an isolated temp folder
    $syntheticV1 = '{"version":1,"settings":{"askBackend":"local","backdrop":"mica"},"apps":[{"id":"notepad","name":"Notepad","cat":"Productivity","kind":"app","path":"notepad.exe"},{"id":"calc","name":"Calculator","cat":"Apps","kind":"app","path":"calc.exe"}]}'
    [IO.File]::WriteAllText((Join-Path $tempMigV1 'config.json'), $syntheticV1, (New-Object Text.UTF8Encoding $false))
    $v1List = Invoke-LauncherCli $distExe @('--list', '--json') $tempMigV1
    if ($v1List.ExitCode -ne 0) { Fail "v1->v2 migration --list --json failed (exit $($v1List.ExitCode))" }
    $v1Json = $v1List.Stdout | ConvertFrom-Json
    if (-not $v1Json.ok -or @($v1Json.items).Count -ne 2) {
        Fail "v1->v2 migration app parity failed: expected 2, got $(@($v1Json.items).Count)"
    }
    if (-not (Test-Path (Join-Path $tempMigV1 'config.v1-backup.json'))) {
        Fail "v1->v2 migration did not create config.v1-backup.json"
    }
    $upgradedCfg = Get-Content (Join-Path $tempMigV1 'config.json') -Raw | ConvertFrom-Json
    if ([int]$upgradedCfg.version -ne 2) { Fail "Expected upgraded version=2, got $($upgradedCfg.version)" }
    Remove-Item $tempMigV1 -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host "  v1->v2 migration & backup OK (2 apps, config.v1-backup.json created, version=2)"

    $packToTest = $PackPath
    $expectedBrand = ""
    if ([string]::IsNullOrWhiteSpace($packToTest)) {
        $packToTest = Join-Path $tempMig 'sample.pack.json'
        $samplePack = @{
            schema = 'emily-launcher.pack/1'
            id = 'sample'
            name = 'Sample Pack'
            brandName = 'Sample VIP'
            version = '1.0.0'
            vars = @{ root = $tempMig }
            services = @(
                @{ id = 'marker'; name = 'Marker'; group = 'Sample'; probe = @{ fileExists = '${root}\config.json' } }
            )
        } | ConvertTo-Json -Depth 6
        [IO.File]::WriteAllText($packToTest, $samplePack, (New-Object Text.UTF8Encoding $false))
        $expectedBrand = 'Sample VIP'
    } else {
        if (-not (Test-Path $packToTest)) { Fail "Specified PackPath not found: $packToTest" }
        $rawPack = Get-Content $packToTest -Raw | ConvertFrom-Json
        $expectedBrand = $rawPack.brandName
    }

    $svcRes = Invoke-LauncherCli $distExe @('--services', '--pack', $packToTest, '--json') $tempMig
    if ($svcRes.ExitCode -ne 0) { Fail "--services --pack failed (exit $($svcRes.ExitCode))" }
    $svcJson = $svcRes.Stdout | ConvertFrom-Json
    if (-not $svcJson.ok -or -not $svcJson.status.hasPacks) { Fail "--services --pack did not load active pack" }
    if ($expectedBrand -and $svcJson.status.brandName -ne $expectedBrand) {
        Fail "Pack brandName mismatch: expected '$expectedBrand', got '$($svcJson.status.brandName)'"
    }
    Write-Host "  Pack parity OK (brandName=$($svcJson.status.brandName), services=$($svcJson.status.items.Count))"

    # 8. Playwright CDP UI verification & screenshots
    if (-not $SkipCdp) {
        Step "8/9 Playwright CDP UI smoke & screenshots (cdp-smoke.mjs)"
        & node (Join-Path $root 'tools\cdp-smoke.mjs') --exe $distExe --out (Join-Path $root 'tests\artifacts')
        if ($LASTEXITCODE -ne 0) { Fail "cdp-smoke.mjs failed" }
        & node (Join-Path $root 'tools\cdp-window.mjs') --exe $distExe --out (Join-Path $root 'tests\artifacts')
        if ($LASTEXITCODE -ne 0) { Fail "cdp-window.mjs failed" }
    } else {
        Step "8/9 Playwright CDP UI smoke skipped (-SkipCdp)"
    }

    # 9. Memory budget: open, in the tray, and the time to come back
    Step "9/9 Memory budget (measure-memory.ps1 -Gate)"
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'tools\measure-memory.ps1') -Exe $distExe -Gate
    if ($LASTEXITCODE -ne 0) { Fail "Memory budget exceeded" }

    if ($liveCfgHashBefore) {
        if (-not (Test-Path $liveCfgGuardPath)) { Fail "Live config.json disappeared during verification!" }
        $liveCfgHashAfter = (Get-FileHash $liveCfgGuardPath -Algorithm SHA256).Hash
        if ($liveCfgHashAfter -ne $liveCfgHashBefore) {
            Fail "Live config.json was modified during isolated verification (before=$liveCfgHashBefore after=$liveCfgHashAfter)"
        }
        Write-Host "  Live config guard OK (SHA-256 unchanged)"
    }

    Write-Host ""
    Write-Host "ALL VERIFICATION GATES PASSED (v2)." -ForegroundColor Green
    exit 0
}
finally {
    $env:ELAUNCHER_DATA = $prevDataEnv
    Remove-Item $tempFresh -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item $tempMig -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item $tempMigV1 -Recurse -Force -ErrorAction SilentlyContinue
    Pop-Location
}
