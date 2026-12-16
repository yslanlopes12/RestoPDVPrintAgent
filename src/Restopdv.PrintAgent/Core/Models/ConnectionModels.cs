using System.Text.Json.Serialization;
namespace Restopdv.PrintAgent.Core.Models;

public sealed class AgentConnection
{
    public string ApiUrl { get; set; } = "";
    public string Token { get; set; } = "";
    public string EstacaoId { get; set; } = "";
    public string RestauranteId { get; set; } = "";
    public string Restaurante { get; set; } = "";
    public string Nome { get; set; } = "";
    public string Funcao { get; set; } = "";
    public DateTimeOffset ExpiraEm { get; set; }
    public DateTimeOffset VinculoExpiraEm { get; set; }
    public string? PendingCredential { get; set; }
    public PendingPrint? Pending { get; set; }
    public DateTimeOffset? LastSentAt { get; set; }
    public string? LastError { get; set; }
    public bool CentralAtiva { get; set; }
    public int VersaoCentral { get; set; }
    public Dictionary<string,string> Destinos { get; set; } = new();
}
public sealed class PendingPrint
{
    public string JobId { get; set; } = "";
    public string Token { get; set; } = "";
    public string Action { get; set; } = "FALHA_ANTES_ENVIO";
    public int VersaoCentral { get; set; }
}
public sealed class AgentJob
{
    public string Id { get; set; } = "";
    [JsonPropertyName("restaurante_id")] public string RestauranteId { get; set; } = "";
    [JsonPropertyName("token_reserva")] public string Token { get; set; } = "";
    [JsonPropertyName("reserva_ate")] public DateTimeOffset ReservaAte { get; set; }
    [JsonPropertyName("central_versao")] public int VersaoCentral { get; set; }
    public string Destino { get; set; } = "";
    public ProductionDocument Documento { get; set; } = new();
}
public sealed class ProductionDocument
{
    public string Restaurante { get; set; } = "";
    public string Origem { get; set; } = "";
    public string Identificador { get; set; } = "";
    public int Numero { get; set; }
    public string Referencia { get; set; } = "";
    public DateTimeOffset CriadoEm { get; set; }
    public string Operador { get; set; } = "";
    public List<ProductionItem> Itens { get; set; } = new();
    public bool Cancelamento { get; set; }
    public bool SegundaVia { get; set; }
    public string? Motivo { get; set; }
    public string? Descricao { get; set; }
    public DeliveryDocument? Entrega { get; set; }
}
public sealed class ProductionItem
{
    public string Nome { get; set; } = "";
    public decimal Quantidade { get; set; }
    public string? Observacao { get; set; }
}
public sealed class DeliveryDocument
{
    public string Destinatario { get; set; } = "";
    public string Endereco { get; set; } = "";
    public string? Referencia { get; set; }
}
public sealed record AgentRuntimeStatus(string Connection, string? Restaurante=null, string? Station=null,
    DateTimeOffset? LastContact=null, DateTimeOffset? LastPrint=null, string? Error=null,string? StationId=null,string? ApiUrl=null);
public sealed record AgentTransition(bool Autorizado, string Estado);
