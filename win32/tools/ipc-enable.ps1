param([bool]$Enabled = $false)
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
$response = Send-Request @{ id = 41; command = 'set_fields'; fields = @{ Enabled = $Enabled }; restart = $true }
"set_ok=$($response.ok) restart=$($response.restart_required)"
Start-Sleep -Seconds 2
$status = Send-Request @{ id = 42; command = 'text_status' }
$status.text
