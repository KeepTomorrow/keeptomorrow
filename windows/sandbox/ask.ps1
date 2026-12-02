# Sends one request to the KeepTomorrow service, the way the app does, and returns its JSON answer.
function Ask($request) {
    $pipe = New-Object IO.Pipes.NamedPipeClientStream('.', 'KeepTomorrow', [IO.Pipes.PipeDirection]::InOut)
    $pipe.Connect(5000)
    $writer = New-Object IO.StreamWriter($pipe, (New-Object Text.UTF8Encoding($false)))
    $writer.AutoFlush = $true
    $writer.WriteLine(($request | ConvertTo-Json -Compress))
    $answer = (New-Object IO.StreamReader($pipe)).ReadLine()
    $pipe.Dispose()
    $answer
}
