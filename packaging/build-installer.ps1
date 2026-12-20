#requires -Version 5.1
param([string]$Version = "")
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $Version) {
    $match = Select-String -Path (Join-Path $root 'Cargo.toml') -Pattern '^version\s*=\s*"([^"]+)"' | Select-Object -First 1
    if ($match) { $Version = $match.Matches[0].Groups[1].Value }
}
if (-not $Version) { throw 'version not found' }
$iscc = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'
if (-not (Test-Path $iscc)) { $iscc = Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe' }
if (-not (Test-Path $iscc)) { throw "ISCC.exe not found: $iscc" }
Push-Location $PSScriptRoot
try {
    & $iscc "/DMyAppVersion=$Version" 'InputLeap.iss'
    if ($LASTEXITCODE -ne 0) { throw 'ISCC failed' }
} finally {
    Pop-Location
}
$out = Join-Path $root "dist\InputLeap-$Version-x64.exe"
if (-not (Test-Path $out)) { throw "installer not found: $out" }
Get-Item $out | Select-Object FullName, Length, LastWriteTime
"sha256: " + (Get-FileHash $out -Algorithm SHA256).Hash.ToLower()
