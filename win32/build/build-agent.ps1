$ErrorActionPreference = 'Stop'
$root = 'F:\College\Activ_CodeProjects\CSharpProjects\InputLeapUltimate\win32'
Push-Location $root
try {
    Get-CimInstance Win32_Process -Filter "Name='il-agent.exe'" |
        Where-Object { $_.CommandLine -notmatch '--service|--secure-worker' } |
        ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    Start-Sleep -Milliseconds 800
    $toolchain = Join-Path $env:USERPROFILE '.rustup\toolchains\stable-x86_64-pc-windows-msvc\bin'
    $env:RUSTC = Join-Path $toolchain 'rustc.exe'
    $env:RUSTDOC = Join-Path $toolchain 'rustdoc.exe'
    rustup run stable cargo test 2>&1 | Select-String -Pattern 'test result|error\[|^error' | ForEach-Object { $_.Line }
    if ($LASTEXITCODE -ne 0) { throw "cargo test failed" }
    rustup run stable cargo build --release 2>&1 | Select-String -Pattern 'error\[|^error|warning:|Finished' | ForEach-Object { $_.Line }
    if ($LASTEXITCODE -ne 0) { throw "cargo build failed" }
    Copy-Item (Join-Path $root 'target\release\il-agent.exe') (Join-Path $root 'build\il-agent.exe') -Force
    'agent build ok'
} finally {
    Pop-Location
}
