param([switch]$Verificar)

$ErrorActionPreference = 'Stop'
$nomeFila = 'RestôPDV - POS-80 de teste'
$nomePorta = 'RestoPDV_Teste_Loopback_19100'
$nomeDriver = 'POS-80 11.3.0.1'
$endereco = '127.0.0.1'
$numeroPorta = 19100

$node = Get-Command node.exe -ErrorAction SilentlyContinue
if (-not $node) {
    throw 'Instale o Node.js LTS e abra este arquivo novamente.'
}
if (-not (Get-PrinterDriver -Name $nomeDriver -ErrorAction SilentlyContinue)) {
    throw "Instale primeiro o driver Windows '$nomeDriver' fornecido pelo fabricante ou pelo suporte do RestôPDV."
}

$fila = Get-Printer -Name $nomeFila -ErrorAction SilentlyContinue
if ($fila -and ($fila.PortName -ne $nomePorta -or $fila.DriverName -ne $nomeDriver -or $fila.Shared)) {
    throw 'Já existe uma fila com esse nome e outra configuração. Ela foi preservada.'
}

$porta = Get-PrinterPort -Name $nomePorta -ErrorAction SilentlyContinue
if ($porta -and ($porta.PrinterHostAddress -ne $endereco -or $porta.PortNumber -ne $numeroPorta)) {
    throw 'Já existe uma porta com esse nome e outro destino. Ela foi preservada.'
}

if ($Verificar) {
    if (-not $fila -or -not $porta) { throw 'A fila de teste ainda não está instalada.' }
    Write-Output "Fila verificada: $nomeFila -> ${endereco}:$numeroPorta"
    return
}

if (Get-NetTCPConnection -State Listen -LocalPort $numeroPorta -ErrorAction SilentlyContinue) {
    throw 'Já existe um serviço na porta 19100. Use o simulador aberto ou feche-o antes de abrir outro.'
}

try {
    if (-not $porta) {
        Add-PrinterPort -Name $nomePorta -PrinterHostAddress $endereco -PortNumber $numeroPorta
    }
    if (-not $fila) {
        Add-Printer -Name $nomeFila -PortName $nomePorta -DriverName $nomeDriver -Comment 'Fila RestôPDV de teste em loopback'
    }
} catch {
    throw "O Windows não conseguiu configurar a fila de teste. Se a mensagem for de acesso negado, abra o iniciador como administrador. $($_.Exception.Message)"
}

$capturas = Join-Path $PSScriptRoot 'capturas'
Write-Host "Fila de teste: $nomeFila"
Write-Host "Comprovantes: $capturas"
Write-Host 'Mantenha esta janela aberta enquanto imprime pelo App.'
& $node.Source (Join-Path $PSScriptRoot 'simular-pos80.mjs') $capturas
exit $LASTEXITCODE
