using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;
using Restopdv.PrintAgent.Infrastructure.Api;
using Restopdv.PrintAgent.Infrastructure.Configuration;
using Restopdv.PrintAgent.Infrastructure.Printing;
using Restopdv.PrintAgent.Infrastructure.Security;

namespace Restopdv.PrintAgent.App;

/// <summary>
/// Worker principal que processa a fila de impressão
/// </summary>
public class PrintQueueWorker : BackgroundService
{
    private readonly ILogger<PrintQueueWorker> _logger;
    private readonly PrintAgentSettings _settings;
    private readonly IRestopdvApiClient _apiClient;
    private readonly IPrinterTransport _printerTransport;
    private readonly IPrinterDiscovery _printerDiscovery;
    private readonly SecureStorage _secureStorage;

    private Guid? _stationId;
    private Guid? _operatorId;
    private string? _authToken;
    private CancellationTokenSource? _cancellationTokenSource;
    private int _consecutiveFailures = 0;

    public PrintQueueWorker(
        ILogger<PrintQueueWorker> logger,
        IOptions<PrintAgentSettings> settings,
        IRestopdvApiClient apiClient,
        IPrinterTransport printerTransport,
        IPrinterDiscovery printerDiscovery,
        SecureStorage secureStorage)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _settings = settings?.Value ?? throw new ArgumentNullException(nameof(settings));
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _printerTransport = printerTransport ?? throw new ArgumentNullException(nameof(printerTransport));
        _printerDiscovery = printerDiscovery ?? throw new ArgumentNullException(nameof(printerDiscovery));
        _secureStorage = secureStorage ?? throw new ArgumentNullException(nameof(secureStorage));
    }

    public void SetCredentials(Guid stationId, Guid operatorId, string authToken)
    {
        _stationId = stationId;
        _operatorId = operatorId;
        _authToken = authToken;
        _apiClient.SetAuthToken(authToken);
    }

    public void SetStationId(Guid stationId)
    {
        _stationId = stationId;
        _settings.StationId = stationId.ToString();
    }

    public void SetPrinter(string printerName)
    {
        if (_printerTransport is WindowsGraphicsPrinterTransport transport)
        {
            // O transport usa o nome da impressora no construtor
            // Para mudar, precisamos recriar - por simplicidade, logamos
            _logger.LogInformation("Impressora alterada para {Printer} (requer reinício do worker)", printerName);
        }
        _settings.PrinterName = printerName;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _cancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var token = _cancellationTokenSource.Token;

        _logger.LogInformation("Print Queue Worker iniciado. Intervalo: {Interval}s", _settings.PollingIntervalSeconds);

        // Tenta recuperar token salvo
        _authToken = SecureStorage.RetrieveToken();
        if (!string.IsNullOrEmpty(_authToken))
        {
            _apiClient.SetAuthToken(_authToken);
            _logger.LogInformation("Token de autenticação restaurado do armazenamento seguro");
        }

        // Valida impressora
        if (string.IsNullOrEmpty(_settings.PrinterName))
        {
            _logger.LogWarning("Nenhuma impressora configurada. Aguardando configuração...");
        }
        else if (!_printerTransport.IsReady())
        {
            _logger.LogWarning("Impressora configurada ({Printer}) não está disponível", _settings.PrinterName);
        }

        while (!token.IsCancellationRequested)
        {
            try
            {
                await ProcessQueueAsync(token);
                _consecutiveFailures = 0;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _consecutiveFailures++;
                _logger.LogError(ex, "Erro no processamento da fila (tentativa {Count})", _consecutiveFailures);

                if (_consecutiveFailures >= _settings.MaxRetryAttempts)
                {
                    _logger.LogError("Máximo de tentativas atingido. Parando worker.");
                    break;
                }

                // Backoff exponencial
                var delay = TimeSpan.FromSeconds(Math.Min(30 * _consecutiveFailures, 300));
                await Task.Delay(delay, token);
            }

            // Aguarda próximo ciclo
            await Task.Delay(TimeSpan.FromSeconds(_settings.PollingIntervalSeconds), token);
        }

        _logger.LogInformation("Print Queue Worker finalizado");
    }

    private async Task ProcessQueueAsync(CancellationToken cancellationToken)
    {
        if (_stationId == null || _operatorId == null || string.IsNullOrEmpty(_authToken))
        {
            _logger.LogDebug("Credenciais não configuradas. Aguardando...");
            return;
        }

        if (string.IsNullOrEmpty(_settings.PrinterName))
        {
            _logger.LogDebug("Impressora não configurada. Aguardando...");
            return;
        }

        if (!_printerTransport.IsReady())
        {
            _logger.LogWarning("Impressora {Printer} não está pronta", _settings.PrinterName);
            return;
        }

        // Verifica disponibilidade da API
        var available = await _apiClient.CheckAvailabilityAsync(cancellationToken);
        if (!available)
        {
            _logger.LogWarning("API de impressão indisponível");
            return;
        }

        // Lista trabalhos pendentes
        var jobs = await _apiClient.ListJobsAsync(_settings.StationId!, cancellationToken: cancellationToken);
        if (jobs == null || jobs.Count == 0)
        {
            _logger.LogDebug("Nenhum trabalho pendente");
            return;
        }

        _logger.LogInformation("Encontrados {Count} trabalhos pendentes", jobs.Count);

        // Processa cada trabalho
        foreach (var job in jobs)
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            await ProcessJobAsync(job, cancellationToken);
        }
    }

    private async Task ProcessJobAsync(PrintJob job, CancellationToken cancellationToken)
    {
        if (job.Estado != PrintJobState.Pendente)
            return;

        if (job.Tentativas >= 5)
        {
            _logger.LogWarning("Trabalho {JobId} excedeu tentativas máximas", job.Id);
            return;
        }

        _logger.LogInformation("Processando trabalho {JobId} ({Tipo} -> {Destino})", job.Id, job.Tipo, job.Destino);

        // Reserva o trabalho
        if (_stationId == null || _operatorId == null)
        {
            _logger.LogWarning("Estação/Operador não configurados");
            return;
        }

        var reservedJob = await _apiClient.ReserveJobAsync(
            _settings.StationId!,
            _operatorId.Value,
            Guid.Parse(_settings.StationId!),
            job.Destino,
            cancellationToken);

        if (reservedJob == null)
        {
            _logger.LogWarning("Não foi possível reservar trabalho {JobId}", job.Id);
            return;
        }

        _logger.LogInformation("Trabalho {JobId} reservado (token: {Token})", reservedJob.Id, reservedJob.TokenReserva);

        // Verifica impressora antes de processar
        if (!_printerTransport.IsReady())
        {
            _logger.LogWarning("Impressora ficou indisponível durante processamento");
            await _apiClient.TransitionAsync(
                _settings.StationId!,
                _operatorId.Value,
                reservedJob.Id,
                Guid.Parse(_settings.StationId!),
                reservedJob.TokenReserva!.Value,
                PrintTransitionAction.FalhaAntesEnvio,
                cancellationToken: cancellationToken);
            return;
        }

        // Transiciona para ENVIANDO
        var transitionResult = await _apiClient.TransitionAsync(
            _settings.StationId!,
            _operatorId.Value,
            reservedJob.Id,
            Guid.Parse(_settings.StationId!),
            reservedJob.TokenReserva!.Value,
            PrintTransitionAction.Iniciar,
            tamanhoDocumento: EstimateDocumentSize(reservedJob),
            cancellationToken: cancellationToken);

        if (!transitionResult.Autorizado)
        {
            _logger.LogWarning("Transição para ENVIANDO não autorizada: {Estado}", transitionResult.Estado);
            return;
        }

        _logger.LogInformation("Imprimindo trabalho {JobId}", reservedJob.Id);

        // Imprime
        var printResult = await _printerTransport.PrintGraphicAsync(reservedJob, cancellationToken);

        // Transiciona para ENVIADO ou INCERTO
        var finalAction = printResult.Success ? PrintTransitionAction.Enviado : PrintTransitionAction.Incerto;
        await _apiClient.TransitionAsync(
            _settings.StationId!,
            _operatorId.Value,
            reservedJob.Id,
            Guid.Parse(_settings.StationId!),
            reservedJob.TokenReserva!.Value,
            finalAction,
            cancellationToken: cancellationToken);

        if (printResult.Success)
        {
            _logger.LogInformation("Trabalho {JobId} impresso com sucesso", reservedJob.Id);
        }
        else
        {
            _logger.LogError("Falha na impressão do trabalho {JobId}: {Error}", reservedJob.Id, printResult.ErrorMessage);
        }
    }

    private int EstimateDocumentSize(PrintJob job)
    {
        // Estimativa grosseira: ~100 bytes por linha * número de itens + cabeçalho
        var baseSize = 500;
        var itemSize = job.Documento.Itens.Count * 150;
        return baseSize + itemSize;
    }

    public override void Dispose()
    {
        _cancellationTokenSource?.Cancel();
        _cancellationTokenSource?.Dispose();
        base.Dispose();
    }
}