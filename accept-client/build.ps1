$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $root
try {
    $toolchain = Join-Path $env:USERPROFILE '.rustup\toolchains\stable-x86_64-pc-windows-msvc\bin'
    $env:RUSTC = Join-Path $toolchain 'rustc.exe'
    $env:RUSTDOC = Join-Path $toolchain 'rustdoc.exe'
    rustup run stable cargo build --release --offline 2>&1 | Select-Object -Last 12
    exit $LASTEXITCODE
} finally {
    Pop-Location
}
