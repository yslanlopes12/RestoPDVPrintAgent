using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;
namespace Restopdv.PrintAgent.Infrastructure.Connection;

public sealed class AgentApiException(HttpStatusCode status) : Exception($"A API respondeu HTTP {(int)status}.")
{
    public HttpStatusCode Status { get; }=status;
}
public sealed class AgentApiClient : IAgentApi,IDisposable
{
    private readonly HttpClient _http;
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    public AgentApiClient(HttpClient? client=null) { _http=client??new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}); }
    public static Uri ValidateUrl(string url)
    {
        if (!Uri.TryCreate(url.TrimEnd('/')+"/",UriKind.Absolute,out var uri) || uri.UserInfo.Length>0 || uri.Query.Length>0 || uri.Fragment.Length>0
            || !(uri.Scheme=="https" || uri.Scheme=="http" && uri.IsLoopback)) throw new ArgumentException("Use HTTPS; HTTP é permitido somente em localhost para desenvolvimento.");
        return uri;
    }
    private async Task<T?> Send<T>(AgentConnection c,string path,object? data,CancellationToken ct,bool authenticated=true)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var request=new HttpRequestMessage(data==null?HttpMethod.Get:HttpMethod.Post,new Uri(ValidateUrl(c.ApiUrl),"impressao/agente/"+path));
        if(authenticated) request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",c.Token);
        if(data!=null) request.Content=JsonContent.Create(data,options:Json);
        using var response=await _http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false);
        if(!response.IsSuccessStatusCode) throw new AgentApiException(response.StatusCode);
        if(response.Content.Headers.ContentLength>262144) throw new InvalidDataException("Resposta da API excede o limite.");
        await using var stream=await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var memory=new MemoryStream(); var buffer=new byte[8192]; int read;
        while((read=await stream.ReadAsync(buffer,timeout.Token).ConfigureAwait(false))>0)
        {
            if(memory.Length+read>262144) throw new InvalidDataException("Resposta da API excede o limite.");
            memory.Write(buffer,0,read);
        }
        if(memory.Length==0) return default;
        return JsonSerializer.Deserialize<T>(memory.ToArray(),Json);
    }
    public async Task<AgentConnection> PairAsync(string url,string code,CancellationToken ct)
    {
        var c=await Send<AgentConnection>(new(){ApiUrl=url},"vincular",new{codigo=code},ct,false).ConfigureAwait(false)??throw new InvalidDataException("Vínculo não retornado.");
        if(!Guid.TryParse(c.EstacaoId,out _) || !Guid.TryParse(c.RestauranteId,out _) || !c.Token.StartsWith("rpa_")) throw new InvalidDataException("Vínculo inválido.");
        c.ApiUrl=ValidateUrl(url).AbsoluteUri; return c;
    }
    public async Task<AgentConnection> StatusAsync(AgentConnection c,CancellationToken ct) => await Send<AgentConnection>(c,"me",null,ct).ConfigureAwait(false)??throw new InvalidDataException("Estado não retornado.");
    public async Task<DateTimeOffset> RenewAsync(AgentConnection c,string credential,CancellationToken ct) => (await Send<Renewal>(c,"renovar",new{credencial=credential},ct).ConfigureAwait(false)??throw new InvalidDataException("Renovação não retornada.")).ExpiraEm;
    public async Task HeartbeatAsync(AgentConnection c,object[] printers,DateTimeOffset? lastSent,string? error,CancellationToken ct) { await Send<JsonElement>(c,"heartbeat",new{impressoras=printers,ultimoEnvio=lastSent,erro=error,versaoCentral=c.VersaoCentral},ct).ConfigureAwait(false); }
    public Task<AgentJob?> ClaimAsync(AgentConnection c,string destination,CancellationToken ct) => Send<AgentJob>(c,"reservar",new{destino=destination,versaoCentral=c.VersaoCentral},ct);
    public async Task<AgentTransition> TransitionAsync(AgentConnection c,string id,string token,string action,int? size,CancellationToken ct) =>
        await Send<AgentTransition>(c,$"trabalhos/{Guid.Parse(id)}/transicao",new{token,acao=action,tamanhoDocumento=size,versaoCentral=c.Pending?.VersaoCentral??c.VersaoCentral},ct).ConfigureAwait(false)??throw new InvalidDataException("Transição não retornada.");
    public async Task ReconcileAsync(AgentConnection c,string id,string token,CancellationToken ct) { await Send<JsonElement>(c,$"trabalhos/{Guid.Parse(id)}/reconciliar",new{token,versaoCentral=c.Pending?.VersaoCentral??c.VersaoCentral},ct).ConfigureAwait(false); }
    public void Dispose() { _http.Dispose(); }
    private sealed record Renewal(DateTimeOffset ExpiraEm);
}
