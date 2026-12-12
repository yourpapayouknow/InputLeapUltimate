$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$out = Join-Path $root (Join-Path 'build' 'build-all-out.txt')
$lines = @()
try {
    Get-Process InputLeapUI -ErrorAction SilentlyContinue | Stop-Process -Force
    $lines += '== agent =='
    $lines += (& (Join-Path $root 'build\build-agent.ps1') 2>&1 | ForEach-Object { "$_" })
    $lines += '== ui =='
    $lines += (& cmake --build (Join-Path $root 'build') --target InputLeapUI --config Release 2>&1 | Select-Object -Last 6 | ForEach-Object { "$_" })
    $lines += 'build-all ok'
} catch {
    $lines += ('FAIL: ' + ($_ | Out-String))
}
$lines | Out-File -Encoding utf8 $outr
r