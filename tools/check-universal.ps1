$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

$patterns = @(
    '192\.168\.',
    'C:\\Users\\(?!Alice|Public)[^\\]+',
    '[A-Za-z0-9._%+-]+@(gmail|hotmail|outlook|yahoo)\.com'
)

$extraFile = if ($env:ELAUNCHER_EXTRA_GUARD_FILE) {
    $env:ELAUNCHER_EXTRA_GUARD_FILE
} else {
    Join-Path (Split-Path -Parent (Split-Path -Parent $root)) '.emily\launcher\personal-guard.patterns'
}
if (Test-Path $extraFile) {
    $extra = Get-Content $extraFile | ForEach-Object { $_.Trim() } | Where-Object { $_ -and -not $_.StartsWith('#') }
    $patterns += $extra
}

$regex = ($patterns -join '|')

$files = @()
$files += Get-ChildItem -Path $root -Recurse -File -Include '*.cs' |
    Where-Object { $_.FullName -notmatch '\\(bin|obj|dist|tests|releases)\\' }
$files += Get-ChildItem -Path (Join-Path $root 'ui') -File -Include '*.js', '*.html', '*.css'
$files += Get-ChildItem -Path $root -File -Include '*.md', 'build.ps1'
if (Test-Path (Join-Path $root 'installer')) {
    $files += Get-ChildItem -Path (Join-Path $root 'installer') -File
}

$files = $files | Where-Object { $_.Name -notlike '*.pack.json' }

$hits = @()
foreach ($f in $files) {
    $matches = Select-String -Path $f.FullName -Pattern $regex -CaseSensitive:$false
    foreach ($m in $matches) {
        $rel = $f.FullName.Substring($root.Length).TrimStart('\')
        $hits += "${rel}:$($m.LineNumber): $($m.Line.Trim())"
    }
}

if ($hits.Count -gt 0) {
    Write-Host "FAILED: personal references found in universal product files:" -ForegroundColor Red
    $hits | ForEach-Object { Write-Host "  $_" }
    exit 1
}

Write-Host "OK: 0 personal references across $($files.Count) universal core files."
exit 0
