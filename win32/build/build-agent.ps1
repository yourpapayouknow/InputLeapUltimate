#requires -Version 7.0
# 构建 Rust 代理：工具链固定在 F 盘，禁止写 C 盘用户目录。
$ErrorActionPreference = 'Stop'
$root = 'F:\College\Activ_CodeProjects\CSharpProjects\InputLeapUltimate\win32'
$env:CARGO_HOME = Join-Path $root 'toolchain\.cargo'
$env:RUSTUP_HOME = Join-Path $root 'toolchain\.rustup'
$env:CARGO_TARGET_DIR = Join-Path $root 'target'
$env:Path = (Join-Path $env:CARGO_HOME 'bin') + ';' + $env:Path
Push-Location $root
try {
    Get-CimInstance Win32_Process -Filter "Name='il-agent.exe'" |
        Where-Object { $_.CommandLine -notmatch '--service|--secure-worker' } |
        ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    Start-Sleep -Milliseconds 800
    & cargo test 2>&1 | Select-String -Pattern 'test result|error\[|^error' | ForEach-Object { $_.Line }
    if ($LASTEXITCODE -ne 0) { throw 'cargo test failed' }
    & cargo build --release 2>&1 | Select-String -Pattern 'error\[|^error|warning:|Finished' | ForEach-Object { $_.Line }
    if ($LASTEXITCODE -ne 0) { throw 'cargo build failed' }
    Copy-Item (Join-Path $root 'target\release\il-agent.exe') (Join-Path $root 'build\il-agent.exe') -Force
    'agent build ok'
} finally {
    Pop-Location
}
