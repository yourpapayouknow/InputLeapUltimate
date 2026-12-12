param([string]$UiArgs = '')
$ErrorActionPreference = 'Continue'
$root = 'F:\College\Activ_CodeProjects\CSharpProjects\InputLeapUltimate\win32'
$log = Join-Path $root 'build\capture-log.txt'
Start-Transcript -Path $log -Force | Out-Null
trap { $_ | Out-File $log -Append -Encoding utf8; Stop-Transcript | Out-Null; exit 1 }
$ui = Join-Path $root 'build\InputLeapUI.exe'
$suffix = switch -Regex ($UiArgs) {
    'server' { '-server' }
    'settings' { '-settings' }
    default { '' }
}
$json = Join-Path $root ('build\ui-snapshot' + $suffix + '.json')
$png = Join-Path $root ('build\ui-shell' + $suffix + '.png')

Get-Process InputLeapUI -ErrorAction SilentlyContinue | Stop-Process -Force
"ui exists=$(Test-Path $ui)"
if ($UiArgs) { Start-Process -FilePath $ui -ArgumentList $UiArgs } else { Start-Process -FilePath $ui }
Start-Sleep -Seconds 3

$agent = (Get-Command agent-desktop -ErrorAction SilentlyContinue).Source
if (-not $agent) { $agent = 'C:\Users\yourp\AppData\Roaming\npm\node_modules\agent-desktop\bin\agent-desktop-win32-x64.exe' }
if (-not (Test-Path $agent)) { 'agent-desktop not found' | Out-File $json -Encoding utf8; exit 1 }

& $agent list-apps | Out-File (Join-Path $root 'build\ui-apps.json') -Encoding utf8
& $agent snapshot --app InputLeapUI --skeleton -i --compact --timeout-ms 5000 | Out-File $json -Encoding utf8
& $agent screenshot --app InputLeapUI $png | Out-File (Join-Path $root 'build\ui-screenshot.json') -Encoding utf8

Get-Process InputLeapUI -ErrorAction SilentlyContinue | Stop-Process -Force

Stop-Transcript | Out-Null
