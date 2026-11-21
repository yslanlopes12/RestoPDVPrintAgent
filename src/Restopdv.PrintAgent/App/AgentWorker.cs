using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;
using Restopdv.PrintAgent.Infrastructure.Connection;
namespace Restopdv.PrintAgent.App;

public sealed class AgentWorker : BackgroundService,IAgentRuntime
{
    private readonly IConnectionStore _store;
    private readonly IAgentApi _api;
    private readonly IConfigurationService _config;
    private readonly IPrinterDiscovery _discovery;
    private readonly IJobPrinterTransport _transport;
    private readonly ILogService _log;
    private readonly SemaphoreSlim _gate=new(1,1);
    private bool _stoppedAuthorization;
    private DateTimeOffset _heartbeat;
    private DateTimeOffset _printerRefresh;
    private IReadOnlyList<PrinterInfo> _printers = Array.Empty<PrinterInfo>();
    private AgentRuntimeStatus _status=new("Não vinculado");
    public AgentRuntimeStatus Status=>Volatile.Read(ref _status);
    public event Action? Changed;
    public AgentWorker(IConnectionStore store,IAgentApi api,IConfigurationService config,IPrinterDiscovery discovery,IJobPrinterTransport transport,ILogService log)
    { _store=store;_api=api;_config=config;_discovery=discovery;_transport=transport;_log=log; }
    private void Publish(string state,AgentConnection? c=null,string? error=null,bool contact=false,bool sent=false)
    {
        var previous=Status;
        Volatile.Write(ref _status,new(state,c?.Restaurante??previous.Restaurante,c?.Nome??previous.Station,
            contact?DateTimeOffset.UtcNow:previous.LastContact,sent?DateTimeOffset.UtcNow:c?.LastSentAt??previous.LastPrint,error??c?.LastError,c?.EstacaoId??previous.StationId,c?.ApiUrl??previous.ApiUrl));
        if(Changed!=null)foreach(Action observer in Changed.GetInvocationList())
            try {observer();} catch(Exception) {_log.Log(LogLevel.Warning,"Observador de interface indisponível; worker permanece independente.");}
    }
    public async Task PairAsync(string url,string code,CancellationToken ct)
    { await PairCore(url,code,null,ct).ConfigureAwait(false); }
    public Task<string> AuthorizeCentralAsync(string url,string code,string expectedRestaurant,CancellationToken ct)
        => PairCore(url,code,expectedRestaurant,ct);
    public string? InstallationFor(string restaurant)
    {
        var c=_store.Load();return c?.RestauranteId==restaurant?c.EstacaoId:null;
    }
    private async Task<string> PairCore(string url,string code,string? expectedRestaurant,CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if(_store.Load()?.Pending!=null)throw new InvalidOperationException("Há um envio pendente de conciliação. Confira a fila antes de substituir a autorização da estação.");
            var c=await _api.PairAsync(url,code.Trim().Replace(" ","").Replace("-","").ToUpperInvariant(),ct).ConfigureAwait(false);
            if(expectedRestaurant!=null&&c.RestauranteId!=expectedRestaurant)throw new InvalidDataException("A autorização pertence a outro restaurante.");
            _store.Save(c); _stoppedAuthorization=false; _heartbeat=_printerRefresh=default;
            Publish("Vinculado",c,contact:true);
            _log.Log(LogLevel.Information,"Agente vinculado; credencial protegida, sem sessão de navegador.");
            return c.EstacaoId;
        }
        finally { _gate.Release(); }
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var failures=0;
        while(!stoppingToken.IsCancellationRequested)
        {
            var delay=TimeSpan.FromSeconds(10);
            try
            {
                var processed=await StepAsync(stoppingToken).ConfigureAwait(false); failures=0;
                var seconds=Math.Clamp(_config.Load().PollSeconds,5,60);
                delay=processed?TimeSpan.FromMilliseconds(250):TimeSpan.FromSeconds(seconds);
            }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested) { break; }
            catch(AgentApiException ex) when(ex.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                _stoppedAuthorization=true; Publish("Vínculo revogado ou expirado",error:"Vincule novamente nas configurações.");
                _log.Log(LogLevel.Warning,"Autorização da estação recusada; consultas interrompidas até nova vinculação.");
            }
            catch(Exception ex)
            {
                failures=Math.Min(failures+1,6);
                delay=TimeSpan.FromSeconds(Math.Min(60,Math.Pow(2,failures)*2)+Random.Shared.NextDouble()*3);
                Publish(ex is HttpRequestException?"Sem conexão com a API":"Reconectando",error:"Falha de comunicação ou configuração. Nenhum envio físico será repetido automaticamente.");
                // Não incluir mensagem/stack HTTP: o provedor pode inserir dados da requisição.
                _log.Log(LogLevel.Warning,$"Worker: falha {ex.GetType().Name}; próxima tentativa com backoff.");
            }
            try { await Task.Delay(delay,stoppingToken).ConfigureAwait(false); } catch(OperationCanceledException) { break; }
        }
    }
    internal async Task<bool> StepAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if(_stoppedAuthorization) return false;
            var c=_store.Load();
            if(c==null) { Publish("Não vinculado"); return false; }
            Publish("Conectando",c);
            if(c.PendingCredential!=null || c.ExpiraEm<DateTimeOffset.UtcNow.AddDays(7) && c.ExpiraEm<c.VinculoExpiraEm.AddMinutes(-1)) await Renew(c,ct).ConfigureAwait(false);
            var info=await _api.StatusAsync(c,ct).ConfigureAwait(false);
            if(info.EstacaoId!=c.EstacaoId || info.RestauranteId!=c.RestauranteId) throw new InvalidDataException("Identidade divergente.");
            c.Restaurante=info.Restaurante; c.Nome=info.Nome; c.Funcao=info.Funcao;
            if(c.VersaoCentral!=info.VersaoCentral)_heartbeat=_printerRefresh=default;
            c.CentralAtiva=info.CentralAtiva;c.VersaoCentral=info.VersaoCentral;c.Destinos=info.Destinos;
            _store.Save(c);
            Publish("Conectado",c,contact:true);
            // Após reinício, primeiro conciliar o diário; nunca reenviar papel.
            if(c.Pending!=null) { await FinishPending(c,ct).ConfigureAwait(false); return true; }
            if(DateTimeOffset.UtcNow-_printerRefresh>TimeSpan.FromSeconds(30)){_printers=_discovery.GetInstalledPrinters();_printerRefresh=DateTimeOffset.UtcNow;}
            var printers=_printers;
            var destinations=new[]{"caixa","cozinha"}.Where(d=>c.Funcao=="ambas"||c.Funcao==d).ToArray();
            var ready=new List<(string Destination,PrinterConfig Printer)>();
            var statuses=new List<object>();
            foreach(var destination in destinations)
            {
                c.Destinos.TryGetValue(destination,out var name);
                var printer=string.IsNullOrWhiteSpace(name)?null:new PrinterConfig{Name=name,DisplayName=name};
                var installed=printer==null?null:printers.FirstOrDefault(p=>p.Name.Equals(printer.Name,StringComparison.OrdinalIgnoreCase));
                var available=installed is {IsValid:true,IsVirtual:false};
                statuses.Add(new{destino=destination,nome=printer?.Name??"",estado=printer==null?"SEM_MAPEAMENTO":available?"PRONTA":"INDISPONIVEL"});
                if(printer!=null&&available) ready.Add((destination,printer));
            }
            if(DateTimeOffset.UtcNow-_heartbeat>TimeSpan.FromSeconds(30))
            {
                await _api.HeartbeatAsync(c,statuses.ToArray(),c.LastSentAt,c.LastError==null?(ready.Count<destinations.Length?"SEM_IMPRESSORA":null):"CONFERIR_ESTACAO",ct).ConfigureAwait(false); _heartbeat=DateTimeOffset.UtcNow;
            }
            if(!c.CentralAtiva||c.VersaoCentral<1){Publish("Autorizada; aguardando definição como central",c,contact:true);return false;}
            foreach(var (destination,printer) in ready)
            {
                var job=await _api.ClaimAsync(c,destination,ct).ConfigureAwait(false);
                if(job==null) continue;
                if(job.RestauranteId!=c.RestauranteId || job.Destino!=destination || job.VersaoCentral!=c.VersaoCentral || !Guid.TryParse(job.Id,out _) || !Guid.TryParse(job.Token,out _))
                    throw new InvalidDataException("Reserva divergente; envio impedido.");
                c.Pending=new(){JobId=job.Id,Token=job.Token,VersaoCentral=job.VersaoCentral}; _store.Save(c);
                try
                {
                    ProductionLayout.Validate(job.Documento);
                    var current=_discovery.RefreshPrinter(printer.Name);
                    if(current is not {IsValid:true,IsVirtual:false} || job.ReservaAte<=DateTimeOffset.UtcNow.AddSeconds(2))
                    { await FinishPending(c,ct).ConfigureAwait(false); return true; }
                    // Persistir INCERTO ANTES do pedido de início; uma resposta perdida nunca autoriza papel.
                    c.Pending.Action="INCERTO"; _store.Save(c);
                    var start=await _api.TransitionAsync(c,job.Id,job.Token,"INICIAR",JsonSerializer.SerializeToUtf8Bytes(job.Documento).Length,ct).ConfigureAwait(false);
                    if(!start.Autorizado) { await _api.ReconcileAsync(c,job.Id,job.Token,ct).ConfigureAwait(false); c.Pending=null;_store.Save(c);return true; }
                    using var sendLimit=CancellationTokenSource.CreateLinkedTokenSource(ct);sendLimit.CancelAfter(TimeSpan.FromSeconds(90));
                    var result=await _transport.PrintProductionAsync(printer.Name,job.Documento,sendLimit.Token).ConfigureAwait(false);
                    c.Pending.Action=result.Success?"ENVIADO":"INCERTO";
                    if(result.Success){c.LastSentAt=DateTimeOffset.UtcNow;c.LastError=null;}
                    else c.LastError="Resultado incerto. Confira o papel e a Central antes de solicitar outra via.";
                    _store.Save(c);
                    if(result.Success) Publish("Conectado",c,contact:true,sent:true);
                    await FinishPending(c,ct).ConfigureAwait(false);
                    return true;
                }
                catch(AgentApiException) { throw; }
                catch(OperationCanceledException) { throw; }
                catch(Exception ex)
                {
                    _log.Log(LogLevel.Warning,$"Worker: trabalho não confirmado ({ex.GetType().Name}); diário preservado, sem reenvio.");
                    await FinishPending(c,ct).ConfigureAwait(false);return true;
                }
            }
            if(ready.Count<destinations.Length) Publish("Conectado",c,error:"Há destino sem impressora física disponível. Confira os mapeamentos.",contact:true);
            return false;
        }
        finally { _gate.Release(); }
    }
    private async Task Renew(AgentConnection c,CancellationToken ct)
    {
        c.PendingCredential??="rpa_"+Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+','-').Replace('/','_');
        _store.Save(c);
        try { c.ExpiraEm=await _api.RenewAsync(c,c.PendingCredential,ct).ConfigureAwait(false); }
        catch(AgentApiException ex) when(ex.Status==HttpStatusCode.Unauthorized)
        {
            // Recupera somente a credencial de renovação já persistida, nunca um token de usuário.
            var candidate=new AgentConnection{ApiUrl=c.ApiUrl,Token=c.PendingCredential};
            var info=await _api.StatusAsync(candidate,ct).ConfigureAwait(false);
            if(info.EstacaoId!=c.EstacaoId||info.RestauranteId!=c.RestauranteId) throw new InvalidDataException("Renovação divergente.");
            c.ExpiraEm=info.ExpiraEm;
        }
        c.Token=c.PendingCredential; c.PendingCredential=null; _store.Save(c);
    }
    private async Task FinishPending(AgentConnection c,CancellationToken ct)
    {
        var pending=c.Pending!;
        try { var result=await _api.TransitionAsync(c,pending.JobId,pending.Token,pending.Action,null,ct).ConfigureAwait(false);
            if(result.Estado=="INCERTO")c.LastError="Resultado incerto. Confira o papel e a Central antes de solicitar outra via."; }
        catch(AgentApiException ex) when(ex.Status is HttpStatusCode.Conflict or HttpStatusCode.NotFound) { await _api.ReconcileAsync(c,pending.JobId,pending.Token,ct).ConfigureAwait(false);c.LastError="Tentativa conciliada sem reenvio. Confira o resultado na Central."; }
        c.Pending=null; _store.Save(c);
    }
}
