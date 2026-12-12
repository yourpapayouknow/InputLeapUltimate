$ErrorActionPreference = 'Continue'
$root = 'F:\College\Activ_CodeProjects\CSharpProjects\InputLeapUltimate\win32'
$out = Join-Path $root 'build'
$agent = 'C:\Users\yourp\AppData\Roaming\npm\node_modules\agent-desktop\bin\agent-desktop-win32-x64.exe'

function RefOf($json) {
    $value = $json | ConvertFrom-Json
    if ($value.data.match -and $value.data.match.ref_id) { return $value.data.match.ref_id }
    if ($value.data.matches -and $value.data.matches.Count -gt 0) { return $value.data.matches[0].ref }
    if ($value.data.ref) { return $value.data.ref }
    return $null
}

& $agent restore --app 'InputLeap.WinUI.exe' | Out-File (Join-Path $out 'old-settings-restore.json') -Encoding utf8
Start-Sleep -Milliseconds 800

$findTitle = & $agent find --app 'InputLeap.WinUI.exe' --role button --name 'InputLeap' --first
$findTitle | Out-File (Join-Path $out 'old-settings-find-title.json') -Encoding utf8
$titleRef = RefOf $findTitle
if ($titleRef) {
    & $agent click $titleRef | Out-File (Join-Path $out 'old-settings-click-title.json') -Encoding utf8
    Start-Sleep -Milliseconds 800
}

& $agent snapshot --surface menu --compact --timeout-ms 5000 | Out-File (Join-Path $out 'old-settings-menu.json') -Encoding utf8
$findSettings = & $agent find --surface menu --role menuitem --text '修改设置' --first
if ($findSettings -match '"ok":false') { $findSettings = & $agent find --app 'InputLeap.WinUI.exe' --role menuitem --text '修改设置' --first }
$findSettings | Out-File (Join-Path $out 'old-settings-find-settings.json') -Encoding utf8
$settingsRef = RefOf $findSettings
if ($settingsRef) {
    & $agent click $settingsRef | Out-File (Join-Path $out 'old-settings-click-settings.json') -Encoding utf8
    Start-Sleep -Seconds 2
}

& $agent screenshot --app 'InputLeap.WinUI.exe' (Join-Path $out 'old-settings.png') | Out-File (Join-Path $out 'old-settings-shot.json') -Encoding utf8
& $agent snapshot --app 'InputLeap.WinUI.exe' --skeleton -i --compact --timeout-ms 5000 | Out-File (Join-Path $out 'old-settings-snapshot.json') -Encoding utf8

$findCancel = & $agent find --app 'InputLeap.WinUI.exe' --role button --name '取消' --first
$findCancel | Out-File (Join-Path $out 'old-settings-find-cancel.json') -Encoding utf8
$cancelRef = RefOf $findCancel
if ($cancelRef) { & $agent click $cancelRef | Out-File (Join-Path $out 'old-settings-click-cancel.json') -Encoding utf8 }
