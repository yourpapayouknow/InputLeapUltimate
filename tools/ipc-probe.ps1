param([string]$Request = '{"id":1,"command":"status"}')
$pipe = [System.IO.Pipes.NamedPipeClientStream]::new('.', 'InputLeapAgent', [System.IO.Pipes.PipeDirection]::InOut)
$pipe.Connect(2000)
$writer = [System.IO.StreamWriter]::new($pipe)
$writer.AutoFlush = $true
$reader = [System.IO.StreamReader]::new($pipe)
$writer.WriteLine($Request)
$reader.ReadLine()
$pipe.Dispose()
