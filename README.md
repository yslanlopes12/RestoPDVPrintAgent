# RestôPDV Print Agent

Agente Windows para impressão silenciosa pelo driver do fabricante. Conecta o navegador local e a Central de Impressão do restaurante com consentimento nativo e autorizações protegidas.

## Download

Versão **1.2.1**, Windows 10/11 x64, com .NET incluído. ZIP, EXE instalável, build-info.json e SHA256SUMS.txt são gerados pela mesma rotina do CI. O EXE de release instala por usuário e exibe progresso. O menu da bandeja oferece verificação de atualizações e destaca novas versões estáveis. Veja [uso e atualização](docs/USO.md).

O [link fixo de download](https://github.com/yslanlopes12/RestoPDVPrintAgent/releases/latest/download/Restopdv.PrintAgent-win-x64.exe) aponta para a release estável mais recente no repositório RestoPDVPrintAgent. A publicação distribui os quatro arquivos do pacote. O EXE ainda não tem assinatura digital.

## Código e histórico

- Fonte atual: src/Restopdv.PrintAgent, proveniente da revisão 1.2.0 validada em tools/print-agent no workspace.
- Testes: tests/Restopdv.PrintAgent.Tests, com cenários simulados Windows de impressão, layout e validação do atualizador.
- Legado: legacy/initial preserva a primeira versão do Git; não é compilado nem distribuído pelo CI.
- Os executáveis locais anteriormente instalados não são substituídos ou iniciados pela preparação da release.

## Verificação local

Requer Windows x64, SDK .NET definido em global.json e PowerShell 7.

~~~powershell
dotnet restore Restopdv.PrintAgent.slnx --locked-mode
pwsh -NoProfile -File scripts/verificar.ps1
pwsh -NoProfile -File scripts/empacotar.ps1
~~~

O runner usa mocks, DPAPI temporário, bitmap e HTTP loopback; não imprime papel nem altera impressoras, auto-start ou configurações reais do operador. O pacote fica em artifacts/release. Para reempacotar, use uma saída nova com -OutputDirectory; o script não apaga uma pasta existente.

## GitHub Actions

.github/workflows/print-agent.yml verifica push, pull request e execução manual, em Windows. SDK definido em global.json, restore com lockfiles, build Release, execução do runner, publish self-contained, versão e checksums. Actions oficiais fixadas por SHA; jobs de verificação têm contents: read.

Tags v* precisam corresponder exatamente à Version do projeto. O CI tem somente leitura do código e entrega o pacote aprovado como artifact por 14 dias. Para publicar uma versão, confira o run aprovado, baixe seu artifact, verifique SHA256SUMS.txt e envie apenas os quatro assets ao repositório público de downloads; mantenha o rascunho até concluir os uploads. Tags com sufixo são pré-releases. A publicação é controlada pelo mantenedor; o CI não recebe token com acesso de escrita entre repositórios. Não há deploy da API/PWA.

Para oferecer atualização no aplicativo, publique uma release estável com tag `vMAJOR.MINOR.PATCH` e o asset `Restopdv.PrintAgent-win-x64.exe` com digest SHA-256 disponível na API do GitHub. O canal é fixo e não exige token. O aviso não acompanha pré-releases.

Alterações são preparadas na branch chore/print-agent-release; main não foi atualizada diretamente. Antes de outra versão, ajustar Version/InformationalVersion, notas e tag, mantendo o mesmo empacotamento. Não versionar executáveis, artifacts, bin, obj, logs, tokens, configurações pessoais ou arquivos de conexão.

## Limitações

Aceite do spooler não prova saída de papel. Operação multicanal depende da API compatível e da autorização do restaurante. Os testes automatizados não atestam homologação física ou assinatura digital. Não desativar proteções do Windows em caso de bloqueio.

Comandas/notinhas (03/12/2026): dados de retirada/delivery, descrição e endereço nos documentos, localização e itens em negrito. Snapshot de fechamento no JSON existente, fallback legado da comanda vinculada com tenant conferido. Sem migration, deploy ou atualização do agente instalado. Contrato e limitações na documentação raiz/COMPROVANTES.md.

Validação de logística documental em 03/12/2026: 70 testes direcionados da PWA, 384 testes da API, 28 cenários em PostgreSQL 18 descartável e 76 testes do Print Agent aprovados. Dois testes HTTP locais do agente falharam inicialmente com SocketException 10013 na restrição do sandbox; repetição autorizada fora dessa restrição aprovou 76/76, sem alteração para contornar validações. Builds/typecheck aprovados, lint sem erros (avisos existentes no workspace). Ensaio confirmou snapshot de entrega na venda, fallback histórico, isolamento de tenant e documento da fila com descrição/endereço. Nenhuma impressão física, atualização do agente instalado, deploy, migration ou escrita em Neon nesta tarefa.

A opção **Ver diagnósticos → Prévia de impressão** permite testar em tela um comprovante fictício em bobinas de 58 e 80 mm. O renderizador é compartilhado com o comprovante enviado pelo App. Consulte o [guia de uso](docs/USO.md).

O modo de teste local permite exercitar o envio do App e conferir a saída renderizada em PNG. Consulte [uso e atualização](docs/USO.md).

O ensaio de integração com uma POS-80 fake usa uma fila Windows separada, o driver POS-80 e um receptor TCP de loopback. Consulte [uso e atualização](docs/USO.md) para preparar a fila e ver a captura.

O kit de teste copiável reúne o iniciador de fila Windows e o receptor POS-80. Os pré-requisitos e a configuração estão em [Uso](docs/USO.md).

Em compilações com a janela **POS-80 de teste**, o Diagnóstico recebe e mostra o raster da fila real do Windows. O receptor funciona dentro do agente enquanto a janela está aberta. Veja [Uso](docs/USO.md).

A versão 1.2.1 inclui o instalador com progresso e a POS-80 de teste no mesmo executável. O arquivo avulso de execução direta abre o agente. Para abrir a tela de instalação ou atualização, use o arquivo de distribuição `Restopdv.PrintAgent-win-x64.exe`.
