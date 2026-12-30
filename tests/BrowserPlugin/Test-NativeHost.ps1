param(
    [Parameter(Mandatory = $true)]
    [string]$Executable
)

$ErrorActionPreference = 'Stop'
$Executable = (Resolve-Path $Executable).Path

function Read-Exactly {
    param([System.IO.Stream]$Stream, [int]$Count, [System.Threading.CancellationToken]$Token)
    $buffer = [byte[]]::new($Count)
    $offset = 0
    while ($offset -lt $Count) {
        $read = $Stream.ReadAsync($buffer, $offset, $Count - $offset, $Token).WaitAsync($Token).GetAwaiter().GetResult()
        if ($read -eq 0) { throw 'O host encerrou stdout antes de responder ao navegador.' }
        $offset += $read
    }
    return ,$buffer
}

$launches = @(
    @{ Name = 'Chrome origin'; Arguments = @('chrome-extension://jopfffoodicbdojiebodidjpdbjlkojd/') },
    @{ Name = 'Chromium Windows origin'; Arguments = @('chrome-extension://jopfffoodicbdojiebodidjpdbjlkojd/', '--parent-window=0') },
    @{ Name = 'Explicit native flag'; Arguments = @('--native-messaging') }
)

foreach ($launch in $launches) {
    $start = [System.Diagnostics.ProcessStartInfo]::new($Executable)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($argument in $launch.Arguments) { $start.ArgumentList.Add($argument) }
    $process = [System.Diagnostics.Process]::Start($start)
    $timeout = [System.Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds(15))
    try {
        # Use actual redirected Windows pipes and Chromium's binary JSON framing.
        $payload = [System.Text.Encoding]::UTF8.GetBytes('{"operation":"hello","browser":"Chrome"}')
        $inputStream = $process.StandardInput.BaseStream
        $lengthBytes = [BitConverter]::GetBytes($payload.Length)
        $inputStream.Write($lengthBytes, 0, $lengthBytes.Length)
        $inputStream.Write($payload, 0, $payload.Length)
        $inputStream.Flush()

        $outputStream = $process.StandardOutput.BaseStream
        $header = Read-Exactly $outputStream 4 $timeout.Token
        $length = [BitConverter]::ToInt32($header, 0)
        if ($length -le 0 -or $length -gt 1048576) { throw "Resposta nativa com tamanho inválido: $length" }
        $response = [System.Text.Encoding]::UTF8.GetString((Read-Exactly $outputStream $length $timeout.Token)) | ConvertFrom-Json
        if ($response.ok -ne $true) { throw 'O host não confirmou a conexão da extensão.' }
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) { throw 'A conexão da extensão abriu uma janela do JMD.' }
        $process.StandardInput.Close()
        if (-not $process.WaitForExit(5000)) { throw 'O host não encerrou após o navegador fechar stdin.' }
        if ($process.ExitCode -ne 0) { throw "O host encerrou com código $($process.ExitCode)." }
        Write-Host "Passed: $($launch.Name)"
    }
    finally {
        $timeout.Dispose()
        if (-not $process.HasExited) { $process.Kill($true); $process.WaitForExit() }
        $process.Dispose()
    }
}
