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

    # 工具链固定在仓库根 toolchain 目录，禁止写 C 盘用户目录。
    $env:CARGO_HOME = Join-Path $root 'toolchain\.cargo'
    $env:RUSTUP_HOME = Join-Path $root 'toolchain\.rustup'
    $env:CARGO_TARGET_DIR = Join-Path $root 'target'
    $cargoBin = Join-Path $env:CARGO_HOME 'bin'
    if (-not (Test-Path (Join-Path $cargoBin 'cargo.exe'))) { throw "cargo not found: $cargoBin" }
    $env:Path = $cargoBin + ';' + $env:Path

    cargo test
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    cargo build --release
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
