$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path))
Push-Location $root
try {
    $env:CARGO_HOME = Join-Path $root 'toolchain\.cargo'
    cargo build --release --offline 2>&1 | Select-Object -Last 12
    exit $LASTEXITCODE
} finally {
    Pop-Location
}
