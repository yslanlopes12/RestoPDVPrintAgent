namespace Restopdv.PrintAgent.Core.Interfaces;

using Restopdv.PrintAgent.Core.Models;

/// <summary>
/// Interface para transporte de impressão
/// </summary>
public interface IPrinterTransport
{
    /// <summary>
    /// Verifica se o transporte está pronto para imprimir
    /// </summary>
    bool IsReady();

    /// <summary>
    /// Imprime um documento gráfico
    /// </summary>
    Task<PrintResult> PrintGraphicAsync(PrintJob job, CancellationToken cancellationToken = default);

    /// <summary>
    /// Obtém o nome da impressora configurada
    /// </summary>
    string PrinterName { get; }

    /// <summary>
    /// Testa a impressora com uma página de teste
    /// </summary>
    Task<PrintResult> PrintTestPageAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Serviço para descoberta de impressoras
/// </summary>
public interface IPrinterDiscovery
{
    /// <summary>
    /// Lista todas as impressoras instaladas
    /// </summary>
    IReadOnlyList<PrinterInfo> GetInstalledPrinters();

    /// <summary>
    /// Obtém a impressora padrão do sistema
    /// </summary>
    PrinterInfo? GetDefaultPrinter();

    /// <summary>
    /// Tenta encontrar a POS-80 por nome ou porta USB
    /// </summary>
    PrinterInfo? FindPos80Printer();
}

/// <summary>
/// Cliente da API do RestôPDV
/// </summary>
public interface IRestopdvApiClient
{
    /// <summary>
    /// Define o token de autenticação
    /// </summary>
    void SetAuthToken(string token);

    /// <summary>
    /// Verifica se a fila de impressão está ativa
    /// </summary>
    Task<bool> CheckAvailabilityAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Lista trabalhos pendentes
    /// </summary>
    Task<IReadOnlyList<PrintJob>> ListJobsAsync(string restauranteId, Guid? referenciaId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reserva um trabalho para esta estação
    /// </summary>
    Task<PrintJob?> ReserveJobAsync(string restauranteId, Guid operadorId, Guid estacaoId, PrintDestination funcao, CancellationToken cancellationToken = default);

    /// <summary>
    /// Transiciona o estado de um trabalho
    /// </summary>
    Task<PrintJobTransitionResult> TransitionAsync(string restauranteId, Guid operadorId, Guid trabalhoId, Guid estacaoId, Guid token, PrintTransitionAction acao, int? tamanhoDocumento = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Solicita segunda via
    /// </summary>
    Task<PrintJob?> RequestSecondViaAsync(string restauranteId, Guid operadorId, Guid trabalhoId, string chaveIdempotencia, string motivo, CancellationToken cancellationToken = default);

    /// <summary>
    /// Faz POST genérico para a API
    /// </summary>
    Task<HttpResponseMessage> PostAsync(string endpoint, object? content = null, CancellationToken cancellationToken = default);
}

/// <summary>
/// Resultado de transição de estado
/// </summary>
public class PrintJobTransitionResult
{
    public bool Autorizado { get; set; }
    public PrintJobState Estado { get; set; }
}

/// <summary>
/// Ações de transição
/// </summary>
public enum PrintTransitionAction
{
    Iniciar,
    Enviado,
    Incerto,
    FalhaAntesEnvio
}