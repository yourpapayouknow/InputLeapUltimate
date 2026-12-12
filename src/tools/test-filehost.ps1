#Requires -Version 7.2
# 在非交互会话构建测试宿主，以临时证书验证 OLE、管道和 QUIC 回环。
$ErrorActionPreference = 'Stop'
if ([System.Diagnostics.Process]::GetCurrentProcess().SessionId -ne 0) {
    throw 'Run in Windows session 0 to protect the interactive clipboard.'
}
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$build = Join-Path $root 'build\deferred'
# 工具链固定在 F 盘，禁止写 C 盘用户目录。
$env:CARGO_HOME = Join-Path $root 'toolchain\.cargo'
$env:RUSTUP_HOME = Join-Path $root 'toolchain\.rustup'
$env:Path = (Join-Path $env:CARGO_HOME 'bin') + ';' + $env:Path
$env:CARGO_TARGET_DIR = Join-Path $root 'target\deferred'
$deps = Join-Path $env:CARGO_TARGET_DIR 'debug\deps'
$env:IL_TEST_PEM = Join-Path ([IO.Path]::GetTempPath()) ("il-{0}.pem" -f [guid]::NewGuid())
$env:IL_TEST_ISOLATED = '1'
Push-Location $root
try {
    cmake -S . -B $build -G Ninja -DCMAKE_BUILD_TYPE=Release
    if ($LASTEXITCODE) { throw 'configure failed' }
    cmake --build $build --target InputLeapClipboardProbe
    if ($LASTEXITCODE) { throw 'clipboard helper build failed' }
    New-Item -ItemType Directory -Path $deps -Force | Out-Null
    Copy-Item "$build\InputLeapFileHost.exe","$build\InputLeapClipboardProbe.exe" $deps -Force

    # 自签名身份只用于随机回环端口，不接触应用密钥与信任列表。
    $key = [System.Security.Cryptography.RSA]::Create(2048)
    $request = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new(
        'CN=localhost', $key, [System.Security.Cryptography.HashAlgorithmName]::SHA256,
        [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $now = [DateTimeOffset]::UtcNow
    $cert = $request.CreateSelfSigned($now.AddMinutes(-1), $now.AddMinutes(10))
    Set-Content $env:IL_TEST_PEM -Value @($cert.ExportCertificatePem(), $key.ExportPkcs8PrivateKeyPem())
    cargo test --locked -p il-agent ole_roundtrip -- --ignored --nocapture
    if ($LASTEXITCODE) { throw 'clipboard roundtrip failed' }
} finally {
    if (Test-Path -LiteralPath $env:IL_TEST_PEM) { Remove-Item -LiteralPath $env:IL_TEST_PEM }
    if ($cert) { $cert.Dispose() }
    if ($key) { $key.Dispose() }
    Pop-Location
}r
r