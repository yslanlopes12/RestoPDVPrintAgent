# Instalação e primeiro uso

1. Baixe o [instalador da versão mais recente](https://github.com/yslanlopes12/RestoPDVPrintAgent/releases/latest/download/Restopdv.PrintAgent-win-x64.exe) e execute no Windows 10/11 de 64 bits. Mantenha o nome do download.
2. A janela mostra o progresso e confirma quando o agente está em execução. A instalação é por usuário em `%LOCALAPPDATA%\Restopdv.PrintAgent\Aplicativo` e inclui o .NET.
3. No RestôPDV, entre em Configurações → Impressoras → Conectar Print Agent e confira a autorização nativa do Windows.
4. Selecione uma impressora física instalada pelo driver do fabricante. Ative “Iniciar com o Windows” se desejar.
5. Faça uma impressão de teste explícita e confira o papel. O aceite do spooler não comprova a saída física.

## Atualizar aplicativo

- Após iniciar e a cada seis horas, o agente procura a versão estável mais recente no repositório público de downloads. Quando houver uma versão nova, o ícone da bandeja fica amarelo. O menu mostra **Atualizar aplicativo** com a versão disponível. O mesmo menu permite verificar manualmente.
- Termine as impressões em andamento e confirme **Atualizar aplicativo**. A janela mostra o download, a verificação do pacote e a instalação. O agente reinicia e a tela só indica conclusão depois da confirmação de inicialização.
- Para atualizar pelo arquivo baixado, saia do agente anterior pela bandeja → **Sair** e execute o novo EXE. Esse é o caminho para versões antigas que ainda não têm o menu de atualização. A primeira execução do arquivo de release instala ou atualiza a cópia por usuário. O EXE contido no ZIP continua disponível como modo portátil.
- O agente confere tamanho, versão e SHA-256 publicado pelo GitHub antes de executar um download feito pelo menu. Releases de teste ficam fora dessa consulta. As impressoras e autorizações continuam no perfil local. O binário anterior da instalação fica em `Restopdv.PrintAgent.exe.previous` para recuperação pelo suporte.

O instalador ainda não tem assinatura digital. Se a política do computador bloquear o programa, solicite orientação ao suporte. A homologação física da central em vários dispositivos continua pendente.

Não é um driver de impressora nem um serviço Windows. O usuário precisa estar conectado ao Windows e o agente em execução. Não abra o programa de dentro do ZIP nem em pasta temporária.

Para verificar o download manual: `Get-FileHash .\Restopdv.PrintAgent-win-x64.exe -Algorithm SHA256` e compare com `SHA256SUMS.txt` da mesma release.

## Prévia sem impressora

Na bandeja do Windows, abra **Ver diagnósticos → Prévia de impressão**. Escolha bobina de 58 ou 80 mm para conferir um comprovante fictício. A prévia usa o desenho e o ajuste tipográfico do comprovante real em uma imagem local. Driver, margens físicas, corte e comunicação USB exigem uma impressora real. A prévia não cria fila Windows, job no spooler ou confirmação de produção.

O Diagnóstico mantém as ações sempre abaixo dos detalhes roláveis. A primeira linha reúne a prévia e o teste físico. Na segunda ficam **Atualizar dados** e **Copiar tudo**. **Fechar** fica na última linha e também funciona com Esc.

## Validar a impressão a partir do App local

Feche a instância normal pelo menu da bandeja e execute `Restopdv.PrintAgent.exe --impressora-teste` em uma compilação que inclua a simulação. O simulador fica ativo na bandeja do Windows. No App local, entre com uma conta de teste e conecte o Print Agent em Configurações → Impressoras. Autorize no Windows e confira que o destino é **RestôPDV — Impressora de teste**. Envie um comprovante no PDV ou no Histórico pela impressão térmica local.

Abra `%LOCALAPPDATA%\Restopdv.PrintAgent\Simulacao` para conferir os PNGs. Cada envio cria uma pasta com as páginas renderizadas. Um reenvio com o mesmo identificador na mesma sessão não cria outra pasta. A sessão é temporária e exclusiva do App local (localhost nas portas 5173 a 5175). Use dados fictícios, pois os documentos ficam gravados no computador. Para encerrar, clique com o botão direito no ícone do simulador na bandeja e escolha **Sair**.

A simulação passa por HTTP local, autorização, interpretação do documento e renderização de recibo. A fiação USB, a fila central remota, o spooler e a saída física exigem validações próprias.

O ícone da bandeja aparece depois que a porta local estiver disponível. O menu inclui **Abrir pasta dos comprovantes** e **Sair**. Se a bandeja estiver recolhida, abra o menu de ícones ocultos do Windows.

## Validar o Print Agent com uma POS-80 de rede simulada

A fila **RestôPDV - POS-80 de teste** usa o driver POS-80 11.3.0.1 do Windows e uma porta TCP exclusiva em `127.0.0.1:19100`. Nesse ensaio, o Print Agent instalado funciona no modo normal. A impressora fake é um processo separado, iniciado com `node scripts/simular-pos80.mjs <pasta-da-captura>`. Ela grava o trabalho bruto do driver e um BMP quando o trabalho contém raster ESC/POS compatível. Os documentos de teste ficam na pasta escolhida. Use dados fictícios.

Para repetir a preparação em uma máquina com o driver instalado, crie a porta e a fila locais separadas:

```powershell
Add-PrinterPort -Name RestoPDV_Teste_Loopback_19100 -PrinterHostAddress 127.0.0.1 -PortNumber 19100
Add-Printer -Name 'RestôPDV - POS-80 de teste' -DriverName 'POS-80 11.3.0.1' -PortName RestoPDV_Teste_Loopback_19100
```

Confirme que o receptor local está escutando e que a fila usa a porta de loopback antes de enviar. No App local, conecte ao agente normal e selecione a fila de teste na janela do Windows. Abra o comprovante e use **Imprimir**. O teste cobre descoberta, renderização, spooler, driver e entrega TCP. USB, sinalização física, corte e firmware ficam para uma impressora real.

### Usar o kit em outro computador

O ZIP de teste reúne `Iniciar-POS80-de-Teste.cmd`, o script de configuração e os dois módulos do receptor. Extraia tudo em uma pasta gravável. Com o Print Agent, Node.js LTS e driver POS-80 11.3.0.1 instalados, execute o iniciador. Ele cria apenas a fila e a porta dedicadas se faltarem, valida os nomes já existentes e grava o resultado na subpasta `capturas`. Os instaladores dos pré-requisitos e a release pública do Print Agent são distribuídos separadamente. A criação inicial em outro Windows deve ser verificada na primeira execução.

### Ver no próprio Print Agent

Na compilação com o receptor integrado, abra **Ver diagnósticos → POS-80 de teste**. Clique em **Preparar fila no Windows** uma vez, com o driver POS-80 11.3.0.1 instalado. Mantenha a janela aberta, conecte o App à fila **RestôPDV - POS-80 de teste** e envie um comprovante fictício. A janela mostra a última imagem formada pelas faixas raster do driver e a contagem de trabalhos. A imagem fica em memória e é liberada ao fechar.

O receptor integrado usa a mesma porta de loopback `127.0.0.1:19100` do kit externo. Encerre o receptor externo antes de abrir a janela integrada. Para este modo não é necessário Node.js. O driver continua sendo um pré-requisito.

O instalador `Restopdv.PrintAgent-win-x64.exe` inclui a POS-80 de teste e a janela de progresso. Saia da versão em execução pela bandeja antes de abrir o instalador manual. No Diagnóstico, quando a prévia estiver desconectada, feche o receptor externo e use **Tentar novamente**. Mantenha a janela da POS-80 de teste aberta. No App, use **Trocar impressora** para autorizar a fila de teste, mesmo que uma impressora já esteja definida como principal no Windows. O comprovante do Histórico mostra a fila que aceitou o envio.

### Conectar pelo domínio oficial

O Print Agent 1.2.2 reconhece `https://app.restopdv.com.br` ao conectar o navegador e autorizar a Central. Quando o App é aberto no domínio oficial pela primeira vez, escolha a impressora na janela de autorização do Windows. A autorização fica associada ao domínio e à conta.
