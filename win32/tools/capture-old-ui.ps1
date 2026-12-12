$ErrorActionPreference = 'Continue'
$root = 'F:\College\Activ_CodeProjects\CSharpProjects\InputLeapUltimate\win32'
$out = Join-Path $root 'build'
$agent = 'C:\Users\yourp\AppData\Roaming\npm\node_modules\agent-desktop\bin\agent-desktop-win32-x64.exe'

& $agent restore --app 'InputLeap.WinUI.exe' | Out-File (Join-Path $out 'old-restore.json') -Encoding utf8
Start-Sleep -Seconds 1
& $agent list-apps | Out-File (Join-Path $out 'old-apps.json') -Encoding utf8
& $agent snapshot --app 'InputLeap.WinUI.exe' --skeleton -i --compact --timeout-ms 8000 | Out-File (Join-Path $out 'old-main-snapshot.json') -Encoding utf8
& $agent screenshot --app 'InputLeap.WinUI.exe' (Join-Path $out 'old-main.png') | Out-File (Join-Path $out 'old-main-shot.json') -Encoding utf8
