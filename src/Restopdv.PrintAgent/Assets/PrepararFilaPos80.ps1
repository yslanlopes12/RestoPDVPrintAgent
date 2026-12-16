$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$name = 'RestôPDV - POS-80 de teste'
$driver = 'POS-80 11.3.0.1'
$port = 'RestoPDV_Teste_Loopback_19100'
try {
    if (-not (Get-PrinterDriver -Name $driver -ErrorAction SilentlyContinue)) {
        Write-Output "Instale o driver $driver antes de preparar a fila."
        exit 2
    }
    $queue = Get-Printer -Name $name -ErrorAction SilentlyContinue
    $destination = Get-PrinterPort -Name $port -ErrorAction SilentlyContinue
    if (($queue -and ($queue.DriverName -ne $driver -or $queue.PortName -ne $port -or $queue.Shared)) -or
        ($destination -and ($destination.PrinterHostAddress -ne '127.0.0.1' -or $destination.PortNumber -ne 19100))) {
        Write-Output 'O nome da fila ou da porta de teste está em uso com outra configuração.'
        exit 3
    }
    if (-not $destination) {
        Add-PrinterPort -Name $port -PrinterHostAddress '127.0.0.1' -PortNumber 19100
    }
    if (-not $queue) {
        Add-Printer -Name $name -DriverName $driver -PortName $port -Comment 'Fila RestôPDV de teste em loopback'
    }
    Write-Output 'Fila pronta. Selecione RestôPDV - POS-80 de teste ao conectar o agente no App.'
} catch {
    Write-Output 'O Windows não permitiu preparar a fila. Confira o driver e a permissão de instalação de impressoras.'
    exit 1
}
