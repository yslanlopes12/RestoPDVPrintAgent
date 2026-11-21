using System.Text.Json;
using System.Text.Json.Serialization;

namespace Restopdv.PrintAgent.Core.Models;

/// <summary>
/// Configuração de uma impressora
/// </summary>
public class PrinterConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString()[..8];
    public string Name { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public bool IsDefault { get; set; } = false;
    public DateTime? LastTestPrint { get; set; }
    public string? LastError { get; set; }
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalData { get; set; }
}

/// <summary>
/// Configuração completa do agente
/// </summary>
public class AgentSettings
{
    public string Version { get; set; } = "1.0.0";
    public bool AutoStart { get; set; } = false;
    public string SelectedPrinterId { get; set; } = string.Empty;
    public List<PrinterConfig> Printers { get; set; } = new();
    public int LogRetentionDays { get; set; } = 7;
    public int MaxLogSizeMB { get; set; } = 5;
    public DateTime? LastTestPrint { get; set; }
    public string? LastTestPrinter { get; set; }
    // Destino da API -> Id local da impressora. Não existe fallback para a principal.
    public Dictionary<string, string> Destinations { get; set; } = new();
    public string? DestinationStationId { get; set; }
    public int PollSeconds { get; set; } = 10;
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalData { get; set; }
}

/// <summary>
/// Informações de uma impressora instalada
/// </summary>
public class PrinterInfo
{
    public string Name { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
    public bool IsValid { get; set; }
    public bool IsVirtual { get; set; }
    public string DriverName { get; set; } = string.Empty;
    public string PaperSize { get; set; } = string.Empty;
    public int DpiX { get; set; }
    public int DpiY { get; set; }
    public List<string> AvailablePaperSizes { get; set; } = new();
}

/// <summary>
/// Resultado de uma operação de impressão
/// </summary>
public class PrintResult
{
    public bool Success { get; set; }
    public string JobId { get; set; } = string.Empty;
    public int BytesSent { get; set; }
    public string Error { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; } = DateTime.Now;

    public static PrintResult Ok(string jobId, int bytes) => new()
    {
        Success = true,
        JobId = jobId,
        BytesSent = bytes
    };

    public static PrintResult Fail(string error) => new()
    {
        Success = false,
        Error = error
    };
}

/// <summary>
/// Informações de diagnóstico do agente
/// </summary>
public class DiagnosticsInfo
{
    public string Version { get; set; } = string.Empty;
    public string OSVersion { get; set; } = string.Empty;
    public string RuntimeVersion { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public string ConfigPath { get; set; } = string.Empty;
    public string LogPath { get; set; } = string.Empty;
    public long MemoryMB { get; set; }
    public bool AutoStartEnabled { get; set; }
    public bool AutoStartRegistered { get; set; }
    public List<PrinterInfo> Printers { get; set; } = new();
    public PrinterConfig? SelectedPrinter { get; set; }
    public DateTime? LastTestPrint { get; set; }
    public string? LastError { get; set; }
    public DateTime StartedAt { get; set; }
}
