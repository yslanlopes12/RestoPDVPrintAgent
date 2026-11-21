namespace Restopdv.PrintAgent.Core.Models;

/// <summary>
/// Estados possíveis de um trabalho de impressão (espelha a fila PostgreSQL)
/// </summary>
public enum PrintJobState
{
    Pendente = 0,
    Reservado = 1,
    Enviando = 2,
    Enviado = 3,
    Incerto = 4,
    Falha = 5,
    Anulado = 6,
    FalhaAntesEnvio = 7
}

/// <summary>
/// Tipo de trabalho de impressão
/// </summary>
public enum PrintJobType
{
    Producao = 0,
    Cancelamento = 1,
    SegundaVia = 2
}

/// <summary>
/// Destino da impressão
/// </summary>
public enum PrintDestination
{
    Caixa = 0,
    Cozinha = 1
}

/// <summary>
/// Trabalho de impressão vindo da fila do RestôPDV
/// </summary>
public class PrintJob
{
    public Guid Id { get; set; }
    public Guid RestauranteId { get; set; }
    public Guid OperadorId { get; set; }
    public string ChaveEvento { get; set; } = string.Empty;
    public Guid ReferenciaId { get; set; }
    public PrintJobType Tipo { get; set; }
    public PrintDestination Destino { get; set; }
    public DocumentoProducao Documento { get; set; } = new();
    public Guid? OriginalId { get; set; }
    public string? Motivo { get; set; }
    public PrintJobState Estado { get; set; }
    public int Tentativas { get; set; }
    public Guid? EstacaoId { get; set; }
    public Guid? ReservadoPor { get; set; }
    public Guid? TokenReserva { get; set; }
    public DateTime? ReservaAte { get; set; }
    public DateTime DisponivelEm { get; set; }
    public DateTime CriadoEm { get; set; }
    public DateTime AtualizadoEm { get; set; }
}

/// <summary>
/// Documento de produção para impressão gráfica
/// </summary>
public class DocumentoProducao
{
    public string Restaurante { get; set; } = string.Empty;
    public string Origem { get; set; } = string.Empty;
    public string Identificador { get; set; } = string.Empty;
    public int Numero { get; set; }
    public string Referencia { get; set; } = string.Empty;
    public DateTime CriadoEm { get; set; }
    public string Operador { get; set; } = string.Empty;
    public List<ItemProducao> Itens { get; set; } = new();
    public bool Cancelamento { get; set; }
    public bool SegundaVia { get; set; }
    public string? Motivo { get; set; }
    public EntregaInfo? Entrega { get; set; }
}

/// <summary>
/// Item de produção
/// </summary>
public class ItemProducao
{
    public string Nome { get; set; } = string.Empty;
    public int Quantidade { get; set; }
    public string? Observacao { get; set; }
}

/// <summary>
/// Informações de entrega
/// </summary>
public class EntregaInfo
{
    public string Destinatario { get; set; } = string.Empty;
    public string Endereco { get; set; } = string.Empty;
    public string? Referencia { get; set; }
}

/// <summary>
/// Resultado de uma operação de impressão
/// </summary>
public class PrintResult
{
    public bool Success { get; set; }
    public string? ErrorMessage { get; set; }
    public int BytesSent { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public string PrinterName { get; set; } = string.Empty;

    public static PrintResult Ok(int bytes, string printer) => new()
    {
        Success = true,
        BytesSent = bytes,
        PrinterName = printer
    };

    public static PrintResult Fail(string error, string printer) => new()
    {
        Success = false,
        ErrorMessage = error,
        PrinterName = printer
    };
}

/// <summary>
/// Informações de uma impressora instalada
/// </summary>
public class PrinterInfo
{
    public string Name { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
    public string DriverName { get; set; } = string.Empty;
    public string PortName { get; set; } = string.Empty;
    public bool IsNetwork { get; set; }
    public bool IsShared { get; set; }
    public PaperSizeInfo PaperSize { get; set; } = new();
}

/// <summary>
/// Informações de tamanho de papel
/// </summary>
public class PaperSizeInfo
{
    public string Name { get; set; } = string.Empty;
    public int WidthMicrometers { get; set; }
    public int HeightMicrometers { get; set; }
    public int WidthInches { get; set; }
    public int HeightInches { get; set; }
}

/// <summary>
/// Configuração da estação de impressão
/// </summary>
public class StationConfig
{
    public string StationId { get; set; } = string.Empty;
    public string PrinterName { get; set; } = string.Empty;
    public string ApiBaseUrl { get; set; } = string.Empty;
    public int PollingIntervalSeconds { get; set; } = 10;
    public bool AutoStart { get; set; } = false;
    public DateTime? LastSuccessfulPrint { get; set; }
    public int FailedAttempts { get; set; } = 0;
}