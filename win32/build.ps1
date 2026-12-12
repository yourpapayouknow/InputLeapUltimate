$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $root
try {
    try {
        Get-Process il-agent -IncludeUserName -ErrorAction SilentlyContinue | Where-Object { $_.UserName -notmatch 'SYSTEM' } | Stop-Process -Force
    } catch {
        Get-Process il-agent -ErrorAction SilentlyContinue | Stop-Process -Force
    }
    Get-Process InputLeapUI -ErrorAction SilentlyContinue | Stop-Process -Force
    for ($i = 0; $i -lt 20; $i++) {
        if (-not (Get-Process il-agent -ErrorAction SilentlyContinue)) { break }
        Start-Sleep -Milliseconds 100
    }
    $toolchain = Join-Path $env:USERPROFILE '.rustup\toolchains\stable-x86_64-pc-windows-msvc\bin'
    $rustc = Join-Path $toolchain 'rustc.exe'
    if (-not (Test-Path $rustc)) { throw "Rust stable toolchain not found: $rustc" }
    # The .cargo\bin shims are 0-byte placeholders on this machine; bypass them.
    $env:RUSTC = $rustc
    $env:RUSTDOC = Join-Path $toolchain 'rustdoc.exe'

    rustup run stable cargo test
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    rustup run stable cargo build --release
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    if (-not (Test-Path (Join-Path $root 'third_party\iwmeiUI\reference\core-ui\CMakeLists.txt'))) {
        git submodule update --init --recursive
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }

    $build = Join-Path $root 'build'
    cmake -S $root -B $build -G Ninja -DCMAKE_BUILD_TYPE=Release
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    cmake --build $build
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Copy-Item (Join-Path $root 'target\release\il-agent.exe') (Join-Path $build 'il-agent.exe') -Force
    Write-Host "UI: $(Join-Path $build 'InputLeapUI.exe')"
    Write-Host "Agent: $(Join-Path $build 'il-agent.exe')"
} finally {
    Pop-Location
}
