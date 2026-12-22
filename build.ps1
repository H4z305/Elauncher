# Build + install Elauncher.
#   .\build.ps1                publish to .\dist and refresh the Start Menu shortcut
#   .\build.ps1 -Run           ...and start it
#   .\build.ps1 -NoShortcut    publish only
#   .\build.ps1 -Package       build the installer into .\releases and write releases\latest.json
param([switch]$Run, [switch]$NoShortcut, [switch]$Package, [string]$Notes = '')

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$exe  = Join-Path $dist 'Elauncher.exe'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if ($Package) { $NoShortcut = $true }

# Only stop a running copy executing out of $dist so unrelated installed instances are untouched.
Get-Process Elauncher,EmilyLauncher -ErrorAction SilentlyContinue | Where-Object {
    $_.Path -and $_.Path.StartsWith($dist, [StringComparison]::OrdinalIgnoreCase)
} | ForEach-Object {
    $_.CloseMainWindow() | Out-Null
    Start-Sleep -Milliseconds 300
    if (-not $_.HasExited) { $_.Kill() }
}

dotnet publish (Join-Path $root 'EmilyLauncher.csproj') -c Release -o $dist --self-contained false -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "publish failed" }

if ($Package) {
    $ver = ([xml](Get-Content (Join-Path $root 'EmilyLauncher.csproj'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
    $baseVer = ($ver -split '[-+]')[0]
    $parts = $baseVer.Split('.')
    while ($parts.Count -lt 4) { $parts += '0' }
    $numVer = ($parts[0..3] -join '.')

    $iscc = @(
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) { throw "Inno Setup 6 not found (winget install JRSoftware.InnoSetup)" }

    New-Item -ItemType Directory -Force (Join-Path $root 'releases') | Out-Null
    & $iscc "/DAppVersion=$ver" "/DAppNumericVersion=$numVer" "/Qp" (Join-Path $root 'installer\Elauncher.iss')
    if ($LASTEXITCODE -ne 0) { throw "installer build failed" }

    $setup  = Join-Path $root "releases\Elauncher-Setup-$ver.exe"
    $sha    = (Get-FileHash $setup -Algorithm SHA256).Hash
    $exeSha = (Get-FileHash $exe -Algorithm SHA256).Hash
    $dll    = Join-Path $dist 'Elauncher.dll'
    $dllSha = if (Test-Path $dll) { (Get-FileHash $dll -Algorithm SHA256).Hash } else { '' }
    $sums   = @(
        "$($sha.ToLowerInvariant())  $(Split-Path $setup -Leaf)"
        "$($exeSha.ToLowerInvariant())  Elauncher.exe"
    )
    if ($dllSha) { $sums += "$($dllSha.ToLowerInvariant())  Elauncher.dll" }
    $sumsPath = Join-Path $root 'releases\SHA256SUMS.txt'
    [IO.File]::WriteAllText($sumsPath, (($sums -join "`n") + "`n"), (New-Object Text.UTF8Encoding $false))

    $feed  = [ordered]@{ version = $ver; url = (Split-Path $setup -Leaf); sha256 = $sha; exeSha256 = $exeSha; dllSha256 = $dllSha; notes = $Notes; built = (Get-Date).ToString('s') }
    $json  = $feed | ConvertTo-Json
    [IO.File]::WriteAllText((Join-Path $root 'releases\latest.json'), $json, (New-Object Text.UTF8Encoding $false))
    Write-Host ("packaged: {0}  ({1:N1} MB)  sha256 {2}" -f $setup, ((Get-Item $setup).Length / 1MB), $sha.Substring(0, 12))
    Write-Host "feed:     $(Join-Path $root 'releases\latest.json')"
    Write-Host "sums:     $sumsPath"
    return
}

if (-not $NoShortcut) {
    $wsh = New-Object -ComObject WScript.Shell
    $startMenu = Join-Path ([Environment]::GetFolderPath('Programs')) 'Elauncher.lnk'
    $s = $wsh.CreateShortcut($startMenu)
    $s.TargetPath       = $exe
    $s.WorkingDirectory = $dist
    $s.IconLocation     = "$exe,0"
    $s.Description      = 'Elauncher - start any app from one place'
    $s.Save()
    Write-Host "shortcut: $startMenu"
}

Write-Host "built: $exe"
if ($Run) { Start-Process $exe }
