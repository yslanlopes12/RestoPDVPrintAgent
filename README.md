# RestôPDV Print Agent

Agente Windows para impressão silenciosa pelo driver do fabricante. Conecta o navegador local e a Central de Impressão do restaurante com consentimento nativo e autorizações protegidas.

## Download

Versão candidata: **1.2.0-rc.1**, Windows 10/11 x64, self-contained. ZIP, EXE, build-info.json e SHA256SUMS.txt são gerados pela mesma rotina do CI. Não exige instalação do .NET ou Node.js. Veja [uso e atualização](docs/USO.md) e [notas da versão](docs/releases/v1.2.0-rc.1.md).

O código permanece privado. Downloads públicos ficam exclusivamente em [RestoPDVPrintAgent-releases](https://github.com/yslanlopes12/RestoPDVPrintAgent-releases/releases), conforme autorização do responsável. Nenhum fonte ou histórico privado é enviado ao repositório de downloads. A versão candidata não substitui homologação física da central e não é assinada digitalmente.

## Código e histórico

- Fonte atual: src/Restopdv.PrintAgent, proveniente da revisão 1.2.0 validada em tools/print-agent no workspace.
- Testes: tests/Restopdv.PrintAgent.Tests, com 76 cenários simulados Windows.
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

Alterações são preparadas na branch chore/print-agent-release; main não foi atualizada diretamente. Antes de outra versão, ajustar Version/InformationalVersion, notas e tag, mantendo o mesmo empacotamento. Não versionar executáveis, artifacts, bin, obj, logs, tokens, configurações pessoais ou arquivos de conexão.

## Limitações

Aceite do spooler não prova saída de papel. Operação multicanal depende da API compatível e da autorização do restaurante. Os testes automatizados não atestam homologação física ou assinatura digital. Não desativar proteções do Windows em caso de bloqueio.
