# RestôPDV Print Agent

Aplicativo Windows (.NET 10) para impressão silenciosa em impressoras térmicas POS-80 via driver gráfico do Windows. Executa na bandeja do sistema, sem dependência de QZ Tray ou Web Serial.

## Características

- **Impressão silenciosa** via `System.Drawing.Printing` + `StandardPrintController`
- **Bandeja do sistema** (system tray) com menu contextual
- **Descoberta de impressoras** Windows em background (não bloqueia UI)
- **Duas listas separadas** nas configurações:
  - Impressoras disponíveis no Windows (descoberta automática)
  - Impressoras configuradas no RestôPDV (persistidas pelo usuário)
- **Configuração persistida** em `%LOCALAPPDATA%\Restopdv.PrintAgent\settings.json`
- **Auto-start** com Windows (opcional, via Registry `Run`)
- **Instância única** (EventWaitHandle cross-process)
- **Logs rotativos** em `%LOCALAPPDATA%\Restopdv.PrintAgent\logs\`
- **Diagnósticos** completos (versão, SO, impressoras, config, logs)
- **Identidade visual** RestôPDV (roxo #721276)

## Requisitos

- Windows 10/11 x64
- .NET 10 Runtime (ou self-contained)
- Impressora POS-80 instalada no Windows (driver do fabricante)

## Build

```powershell
cd Restopdv.PrintAgent
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o ./publish
```

Executável gerado: `publish/Restopdv.PrintAgent.exe` (~52 MB)

## Execução

```powershell
cd publish
# Primeira execução pode exigir desbloqueio:
Unblock-File .\Restopdv.PrintAgent.exe
.\Restopdv.PrintAgent.exe
```

- Aparece na bandeja do sistema (ícone roxo "R")
- Duplo clique ou clique direito → "Abrir configurações"
- Fecha a janela → continua rodando em background
- Clique direito na bandeja → "Sair" para encerrar

## Configuração

### Impressoras

1. Abra configurações
2. **Lista esquerda**: Impressoras detectadas no Windows (botão "Atualizar" para redescobrir)
3. Selecione uma → "➕ Adicionar →"
4. **Lista direita**: Impressoras configuradas no RestôPDV
5. Clique direito na lista direita → "Imprimir teste", "⭐ Definir como principal", "🗑 Remover"

### Auto-start

- Checkbox "Ativar inicialização automática com o Windows" nas configurações
- Ou clique direito na bandeja → "Iniciar com Windows"

## Logs

- Local: `%LOCALAPPDATA%\Restopdv.PrintAgent\logs\print-agent-YYYY-MM-DD.log`
- Rotação: 7 dias, máx 5 MB por arquivo
- Abrir pasta: Configurações → "Abrir pasta" ou bandeja → "Abrir pasta de logs"

## Diagnósticos

- Bandeja → "Ver diagnósticos" ou Configurações → "🔍 Diagnóstico"
- Mostra: versão, .NET, OS, RAM, impressoras instaladas, configuração atual, logs recentes

## Arquitetura

```
Restopdv.PrintAgent/
├── App/                    # Entry point, TrayApplicationContext
├── Core/                   # Interfaces, Models
├── Infrastructure/
│   ├── Configuration/      # JsonConfigurationService
│   ├── Logging/            # FileLogService
│   ├── Printing/           # WindowsGraphicsPrinterTransport, WindowsPrinterDiscovery
│   └── Startup/            # WindowsAutoStartService, EventWaitHandleSingleInstanceManager
├── UI/                     # SettingsForm, DiagnosticsForm, AboutForm
└── Tests/                  # Testes de unidade
```

## Smart App Control

O EXE não é assinado. Na primeira execução, o Windows pode bloquear:
1. Clique em "Mais informações"
2. "Executar assim mesmo"
3. Ou execute `Unblock-File .\Restopdv.PrintAgent.exe` antes

**Não desative** Microsoft Defender nem Smart App Control.

## Integração futura (API)

O agente está preparado para consumir a fila de impressão `impressao_trabalhos` via REST polling. A arquitetura usa DI e interfaces (`IPrinterTransport`, `IConfigurationService`) para facilitar a extensão.
## Arquivos locais e Git — 21/11/2026

Configurações reais `.env` e `.env.*`, backups/sidecars, chaves privadas, relatórios de cobertura e temporários de testes/ferramentas ficam fora do Git; `.env.example` e migrations SQL continuam versionáveis. Arquivos gerados previamente versionados foram retirados apenas do índice, preservando as cópias locais. Isso não remove commits antigos do histórico. O `.env` antigo do App contém apenas VITE_API_BASE_URL/VITE_AUTH_URL públicos nos campos verificados; não foi identificada credencial nesses campos. O exemplo da API usa endpoint fictício DEV, sem direcionar ao PROD. Novos bancos/configurações não são criados por esta mudança.
