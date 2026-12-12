function Send-Request($request) {
    $pipe = [System.IO.Pipes.NamedPipeClientStream]::new('.', 'InputLeapAgent', [System.IO.Pipes.PipeDirection]::InOut)
    $pipe.Connect(2000)
    $writer = [System.IO.StreamWriter]::new($pipe)
    $writer.AutoFlush = $true
    $reader = [System.IO.StreamReader]::new($pipe)
    $writer.WriteLine(($request | ConvertTo-Json -Compress -Depth 20))
    $response = $reader.ReadLine()
    $pipe.Dispose()
    return $response | ConvertFrom-Json
}

$get = Send-Request @{ id = 21; command = 'get_settings' }
"get_ok=$($get.ok)"
$save = Send-Request @{ id = 22; command = 'save_settings'; settings = $get.settings; restart = $true }
"save_ok=$($save.ok) restart=$($save.restart_required)"
Start-Sleep -Seconds 3
$status = Send-Request @{ id = 23; command = 'status' }
"status_ok=$($status.ok) role=$($status.status.role) connected=$($status.status.connected) ready=$($status.status.ready)"
