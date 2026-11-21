namespace Restopdv.PrintAgent.Core.Interfaces;

using Microsoft.Extensions.Logging;
using Restopdv.PrintAgent.Core.Models;

/// <summary>
/// Interface para transporte de impressão
/// </summary>
public interface IPrinterTransport
{
    /// <summary>
    /// Verifica se a impressora está pronta
    /// </summary>
    bool IsReady(string printerName);

    /// <summary>
    /// Imprime uma página de teste
    /// </summary>
    Task<PrintResult> PrintTestPageAsync(string printerName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Obtém informações detalhadas da impressora
    /// </summary>
    PrinterInfo? GetPrinterInfo(string printerName);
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
    /// Atualiza informações de uma impressora específica
    /// </summary>
    PrinterInfo? RefreshPrinter(string printerName);
}

/// <summary>
/// Serviço de configuração persistida
/// </summary>
public interface IConfigurationService
{
    /// <summary>
    /// Carrega as configurações
    /// </summary>
    AgentSettings Load();

    /// <summary>
    /// Salva as configurações
    /// </summary>
    void Save(AgentSettings settings);

    /// <summary>
    /// Caminho do arquivo de configuração
    /// </summary>
    string ConfigPath { get; }
}

/// <summary>
/// Serviço de logs
/// </summary>
public interface ILogService
{
    /// <summary>
    /// Registra uma mensagem de log
    /// </summary>
    void Log(LogLevel level, string message, Exception? exception = null);

    /// <summary>
    /// Obtém as últimas entradas de log
    /// </summary>
    IReadOnlyList<LogEntry> GetRecentLogs(int count = 100);

    /// <summary>
    /// Caminho do arquivo de log atual
    /// </summary>
    string LogFilePath { get; }

    /// <summary>
    /// Limpa logs antigos
    /// </summary>
    void CleanupOldLogs(int retentionDays, int maxSizeMB);
}

/// <summary>
/// Entrada de log
/// </summary>
public class LogEntry
{
    public DateTime Timestamp { get; set; }
    public LogLevel Level { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? Exception { get; set; }
}

/// <summary>
/// Serviço de inicialização automática
/// </summary>
public interface IAutoStartService
{
    /// <summary>
    /// Verifica se o auto-start está habilitado
    /// </summary>
    bool IsEnabled();

    /// <summary>
    /// Verifica se está registrado no Windows
    /// </summary>
    bool IsRegistered();

    /// <summary>
    /// Habilita ou desabilita auto-start
    /// </summary>
    void SetEnabled(bool enabled);

    /// <summary>
    /// Caminho do executável registrado
    /// </summary>
    string RegisteredPath { get; }
}

/// <summary>
/// Gerenciador de instância única
/// </summary>
public interface ISingleInstanceManager
{
    /// <summary>
    /// Tenta adquirir o mutex de instância única
    /// </summary>
    bool TryAcquire();

    /// <summary>
    /// Libera o mutex
    /// </summary>
    void Release();

    /// <summary>
    /// Solicita à instância existente que mostre a janela
    /// </summary>
    bool SignalExistingInstance();

    /// <summary>
    /// Registra callback para quando outra instância tentar iniciar
    /// </summary>
    void OnSecondInstance(Action callback);
}