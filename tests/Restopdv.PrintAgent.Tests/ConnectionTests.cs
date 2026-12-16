using System.Net;
using System.Text;
using System.Text.Json;
using Restopdv.PrintAgent.App;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;
using Restopdv.PrintAgent.Infrastructure.Configuration;
using Restopdv.PrintAgent.Infrastructure.Connection;

internal static class ConnectionTests
{
    private static void Check(bool b,string message){if(!b)throw new Exception(message);}
    private static AgentConnection Connection()=>new(){ApiUrl="http://localhost:3000/api/v1/",Token="rpa_"+new string('a',43),EstacaoId=Guid.NewGuid().ToString(),RestauranteId=Guid.NewGuid().ToString(),Restaurante="Ensaio",Nome="Estação",Funcao="ambas",CentralAtiva=true,VersaoCentral=1,Destinos=new(){{"caixa","Caixa"},{"cozinha","Cozinha"}},ExpiraEm=DateTimeOffset.UtcNow.AddDays(30),VinculoExpiraEm=DateTimeOffset.UtcNow.AddDays(180)};
    private static ProductionDocument Document()=>new(){Restaurante="Restaurante fictício",Origem="Mesas e Comandas",Identificador="Mesa 12",Numero=12,Referencia=Guid.NewGuid().ToString(),CriadoEm=DateTimeOffset.UtcNow,Operador="Operador fictício",Itens=[new(){Nome="Prato com acentuação",Quantidade=2,Observacao="Sem cebola"}]};
    private sealed class Store:IConnectionStore
    {
        internal AgentConnection? State;
        internal bool Fail;
        public AgentConnection? Load()=>State==null?null:JsonSerializer.Deserialize<AgentConnection>(JsonSerializer.Serialize(State));
        public void Save(AgentConnection c){if(Fail)throw new IOException("Disco simulado");State=JsonSerializer.Deserialize<AgentConnection>(JsonSerializer.Serialize(c));}
    }
    private sealed class Api:IAgentApi
    {
        internal AgentConnection C=Connection();internal AgentJob? Job;internal int Claims,Starts,Reports,Heartbeats,StatusCalls,Reconciles;
        internal bool LoseStart,LoseReport,RefuseStart,FailStatus,MissingReport;internal string? Renewed;internal List<string> Outcomes=new();
        public Task<AgentConnection> PairAsync(string u,string c,CancellationToken ct)=>Task.FromResult(C);
        public Task<AgentConnection> StatusAsync(AgentConnection c,CancellationToken ct){StatusCalls++;if(FailStatus)throw new AgentApiException(HttpStatusCode.Unauthorized);return Task.FromResult(C);}
        public Task<DateTimeOffset> RenewAsync(AgentConnection c,string credential,CancellationToken ct){Renewed=credential;return Task.FromResult(DateTimeOffset.UtcNow.AddDays(30));}
        public Task HeartbeatAsync(AgentConnection c,object[] printers,DateTimeOffset? lastSent,string? error,CancellationToken ct){Heartbeats++;return Task.CompletedTask;}
        public Task<AgentJob?> ClaimAsync(AgentConnection c,string d,CancellationToken ct){Claims++;var j=Job?.Destino==d?Job:null;if(j!=null)Job=null;return Task.FromResult(j);}
        public Task<AgentTransition> TransitionAsync(AgentConnection c,string id,string token,string action,int? size,CancellationToken ct)
        {
            if(action=="INICIAR"){Starts++;if(LoseStart)throw new HttpRequestException("Resposta perdida");return Task.FromResult(new AgentTransition(!RefuseStart,"ENVIANDO"));}
            Reports++;Outcomes.Add(action);if(MissingReport)throw new AgentApiException(HttpStatusCode.NotFound);if(LoseReport)throw new HttpRequestException("ACK perdido");return Task.FromResult(new AgentTransition(false,action));
        }
        public Task ReconcileAsync(AgentConnection c,string id,string token,CancellationToken ct){Reconciles++;return Task.CompletedTask;}
    }
    private sealed class Transport:IJobPrinterTransport
    {
        internal int Sends;internal bool Fail;internal List<string> Targets=new();internal TaskCompletionSource<PrintResult>? Pending;
        public Task<PrintResult> PrintProductionAsync(string p,ProductionDocument d,CancellationToken ct){Sends++;Targets.Add(p);if(Fail)throw new IOException("Spooler simulado");return Pending?.Task??Task.FromResult(PrintResult.Ok("TESTE",100));}
    }
    private sealed class Fixture:IDisposable
    {
        internal Store Store=new();internal Api Api=new();internal Transport Transport=new();internal MemoryConfiguration Config=new();internal MemoryLog Logs=new();
        internal FakeDiscovery Discovery=new(){Printers=[new(){Name="Caixa",IsValid=true},new(){Name="Cozinha",IsValid=true}]};internal AgentWorker Worker;
        internal Fixture(bool bound=true)
        {
            Store.State=bound?Api.C:null;
            Config.Settings=new(){Printers=[new(){Id="cx",Name="Caixa"},new(){Id="cz",Name="Cozinha"}],DestinationStationId=Api.C.EstacaoId,Destinations=new(){{"caixa","cx"},{"cozinha","cz"}}};
            Worker=NewWorker();
        }
        internal AgentWorker NewWorker()=>new(Store,Api,Config,Discovery,Transport,Logs);
        internal void Job(string destination="cozinha"){Api.Job=new(){Id=Guid.NewGuid().ToString(),Token=Guid.NewGuid().ToString(),RestauranteId=Api.C.RestauranteId,Destino=destination,VersaoCentral=1,ReservaAte=DateTimeOffset.UtcNow.AddSeconds(30),Documento=Document()};}
        public void Dispose()=>Worker.Dispose();
    }
    internal static async Task Run(Func<string,Func<Task>,Task> test)
    {
        await test("central: estação autorizada em espera envia heartbeat sem reservar",async()=>{using var f=new Fixture();f.Api.C.CentralAtiva=false;f.Job();await f.Worker.StepAsync(default);Check(f.Api.Heartbeats==1&&f.Api.Claims==0&&f.Transport.Sends==0,"Estação secundária consumiu a fila.");});
        await test("central: versão divergente impede início físico",async()=>{using var f=new Fixture();f.Job();f.Api.Job!.VersaoCentral=2;try{await f.Worker.StepAsync(default);throw new Exception("Deveria recusar a reserva.");}catch(InvalidDataException){}Check(f.Api.Starts==0&&f.Transport.Sends==0,"Versão antiga foi impressa.");});
        await test("central: mapa da API prevalece sobre configuração local antiga",async()=>{using var f=new Fixture();f.Config.Settings.Destinations["cozinha"]="cx";f.Job();await f.Worker.StepAsync(default);Check(f.Transport.Targets.Single()=="Cozinha","Usou a impressora local antiga.");});
        await test("central: bootstrap recusa restaurante diferente antes de persistir credencial",async()=>{using var f=new Fixture(false);try{await f.Worker.AuthorizeCentralAsync(f.Api.C.ApiUrl,"CODIGO",Guid.NewGuid().ToString(),default);throw new Exception("Deveria recusar outro restaurante.");}catch(InvalidDataException){}Check(f.Store.Load()==null,"Persistiu credencial estrangeira.");});
        await test("central: substituir vínculo não apaga diário de envio pendente",async()=>{using var f=new Fixture();f.Store.State!.Pending=new(){JobId=Guid.NewGuid().ToString(),Token=Guid.NewGuid().ToString(),Action="INCERTO",VersaoCentral=1};try{await f.Worker.AuthorizeCentralAsync(f.Api.C.ApiUrl,"CODIGO",f.Api.C.RestauranteId,default);throw new Exception("Deveria preservar diário.");}catch(InvalidOperationException){}Check(f.Store.Load()!.Pending!=null,"Diário apagado.");});
        await test("central: diário preserva versão original ao reiniciar com mapa novo",async()=>{using var f=new Fixture();f.Job();f.Api.LoseReport=true;try{await f.Worker.StepAsync(default);}catch(HttpRequestException){}Check(f.Store.Load()!.Pending?.VersaoCentral==1,"Versão não persistida.");f.Api.C.VersaoCentral=2;f.Api.LoseReport=false;using var restarted=f.NewWorker();await restarted.StepAsync(default);Check(f.Transport.Sends==1&&f.Store.Load()!.Pending==null,"Reinício repetiu papel.");});
        await test("central: reserva invalidada por configuração é conciliada sem travar o diário",async()=>{using var f=new Fixture();f.Store.State!.Pending=new(){JobId=Guid.NewGuid().ToString(),Token=Guid.NewGuid().ToString(),Action="INCERTO",VersaoCentral=1};f.Api.MissingReport=true;f.Api.C.VersaoCentral=2;await f.Worker.StepAsync(default);Check(f.Api.Reconciles==1&&f.Store.Load()!.Pending==null&&f.Transport.Sends==0,"Reserva invalidada repetiu ou travou o envio.");});
        await test("agente: sem vínculo não consulta API; pareamento persiste identidade",async()=>{using var f=new Fixture(false);await f.Worker.StepAsync(default);Check(f.Api.StatusCalls==0,"Consultou sem vínculo.");await f.Worker.PairAsync(f.Api.C.ApiUrl,"CODIGO",default);Check(f.Store.Load()?.EstacaoId==f.Api.C.EstacaoId,"Vínculo não persistido.");});
        await test("agente: processamento independente de navegador, destino explícito e snapshot",async()=>{using var f=new Fixture();f.Job();await f.Worker.StepAsync(default);Check(f.Transport.Sends==1&&f.Transport.Targets.Single()=="Cozinha"&&f.Api.Starts==1&&f.Api.Outcomes.Single()=="ENVIADO","Fluxo divergiu.");Check(f.Store.Load()!.Pending==null,"Diário não conciliado.");});
        await test("agente: reinício recupera vínculo e não reimprime ACK perdido",async()=>{using var f=new Fixture();f.Job();f.Api.LoseReport=true;try{await f.Worker.StepAsync(default);}catch(HttpRequestException){}Check(f.Store.Load()!.Pending?.Action=="ENVIADO","ACK não persistido.");f.Api.LoseReport=false;using var restarted=f.NewWorker();await restarted.StepAsync(default);Check(f.Transport.Sends==1&&f.Store.Load()!.Pending==null,"Reimprimiu no reinício.");});
        await test("agente: início perdido nunca autoriza envio físico",async()=>{using var f=new Fixture();f.Job();f.Api.LoseStart=true;f.Api.LoseReport=true;try{await f.Worker.StepAsync(default);}catch(HttpRequestException){}Check(f.Transport.Sends==0&&f.Store.Load()!.Pending?.Action=="INCERTO","Diário ambíguo não preservado.");f.Api.LoseStart=false;f.Api.LoseReport=false;await f.Worker.StepAsync(default);Check(f.Transport.Sends==0&&f.Api.Outcomes.Contains("INCERTO"),"Resultado ambíguo reenviado.");});
        await test("agente: início recusado não imprime e concilia",async()=>{using var f=new Fixture();f.Job();f.Api.RefuseStart=true;await f.Worker.StepAsync(default);Check(f.Transport.Sends==0&&f.Api.Reconciles==1,"Início recusado imprimiu.");});
        await test("agente: falha de spooler registra incerto sem fallback",async()=>{using var f=new Fixture();f.Job();f.Transport.Fail=true;await f.Worker.StepAsync(default);Check(f.Transport.Sends==1&&f.Api.Outcomes.Single()=="INCERTO","Falha física não conservadora.");await f.Worker.StepAsync(default);Check(f.Transport.Sends==1,"Reenviou físico.");});
        await test("agente: sem mapeamento ou impressora removida não reivindica trabalho",async()=>{using var f=new Fixture();f.Api.C.Destinos.Clear();f.Job();await f.Worker.StepAsync(default);Check(f.Api.Claims==0,"Reservou sem mapa.");f.Api.C.Destinos["cozinha"]="Cozinha";f.Discovery.Printers=[];using var restarted=f.NewWorker();await restarted.StepAsync(default);Check(f.Api.Claims==0&&f.Transport.Sends==0,"Reservou impressora removida.");});
        await test("agente: isolamento do restaurante bloqueia documento estrangeiro",async()=>{using var f=new Fixture();f.Job();f.Api.Job!.RestauranteId=Guid.NewGuid().ToString();try{await f.Worker.StepAsync(default);throw new Exception("Deveria falhar.");}catch(InvalidDataException){}Check(f.Transport.Sends==0,"Imprimiu outro tenant.");});
        await test("agente: novo vínculo não reutiliza mapeamento da estação anterior",async()=>{using var f=new Fixture();f.Config.Settings.DestinationStationId=Guid.NewGuid().ToString();f.Api.C.Destinos.Clear();f.Job();await f.Worker.StepAsync(default);Check(f.Api.Claims==0&&f.Transport.Sends==0,"Reutilizou destino de outro vínculo.");});
        await test("agente: disco indisponível impede início e envio",async()=>{using var f=new Fixture();f.Job();f.Store.Fail=true;try{await f.Worker.StepAsync(default);}catch(IOException){}Check(f.Api.Starts==0&&f.Transport.Sends==0,"Iniciou sem diário durável.");});
        await test("agente: reserva vencida não inicia; falha antes do envio",async()=>{using var f=new Fixture();f.Job();f.Api.Job!.ReservaAte=DateTimeOffset.UtcNow.AddSeconds(-1);await f.Worker.StepAsync(default);Check(f.Api.Starts==0&&f.Transport.Sends==0&&f.Api.Outcomes.Single()=="FALHA_ANTES_ENVIO","Reserva vencida enviou.");});
        await test("agente: concorrência local serializa trabalhos",async()=>{using var f=new Fixture();f.Job();f.Transport.Pending=new();var one=f.Worker.StepAsync(default);while(f.Transport.Sends==0)await Task.Delay(10);var two=f.Worker.StepAsync(default);await Task.Delay(60);Check(f.Api.Starts==1,"Houve segundo início simultâneo.");f.Transport.Pending.SetResult(PrintResult.Ok("TESTE",100));await Task.WhenAll(one,two);Check(f.Transport.Sends==1,"Duplicou trabalho.");});
        await test("agente: renovação persiste segredo novo antes da troca",async()=>{using var f=new Fixture();f.Store.State!.ExpiraEm=DateTimeOffset.UtcNow.AddDays(1);await f.Worker.StepAsync(default);Check(f.Api.Renewed!=null&&f.Store.Load()!.Token==f.Api.Renewed&&f.Store.Load()!.PendingCredential==null,"Renovação não persistida.");});
        await test("agente: prazo absoluto não provoca renovação contínua",async()=>{using var f=new Fixture();f.Store.State!.ExpiraEm=f.Store.State.VinculoExpiraEm=DateTimeOffset.UtcNow.AddDays(2);await f.Worker.StepAsync(default);Check(f.Api.Renewed==null,"Renovou sem poder estender o prazo absoluto.");});
        await test("agente: revogação interrompe autenticações sem bloquear encerramento",async()=>{using var f=new Fixture();f.Api.FailStatus=true;await f.Worker.StartAsync(default);await Task.Delay(150);Check(f.Worker.Status.Connection.Contains("revogado")&&f.Api.StatusCalls==1,"Não parou após 401.");await f.Worker.StopAsync(new CancellationTokenSource(2000).Token);Check(f.Transport.Sends==0,"Revogado imprimiu.");});
        await test("agente: exceção de observador de UI não derruba worker",async()=>{using var f=new Fixture();f.Worker.Changed+=()=>throw new InvalidOperationException("Tela fechada");await f.Worker.StepAsync(default);Check(f.Worker.Status.Connection=="Conectado","UI derrubou conexão.");});
        await test("DPAPI: roundtrip e backup protegido, sem tokens no JSON",()=>{var dir=Path.Combine(Path.GetTempPath(),"rpa-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);try{var path=Path.Combine(dir,"connection.bin");var store=new ProtectedConnectionStore(path);var c=Connection();store.Save(c);Check(store.Load()!.Token==c.Token,"DPAPI falhou.");Check(!Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains(c.Token),"Token em texto puro.");c.EstacaoId=Guid.NewGuid().ToString();store.Save(c);Check(File.Exists(path+".previous"),"Vínculo anterior não protegido.");File.WriteAllText(path,"corrompido");try{store.Load();throw new Exception("Deveria falhar.");}catch(System.ComponentModel.Win32Exception){}Check(File.ReadAllText(path)=="corrompido","Arquivo inválido substituído.");}finally{Directory.Delete(dir,true);}return Task.CompletedTask;});
        await test("HTTPS obrigatório e credenciais fora de URLs",()=>{Check(AgentApiClient.ValidateUrl("http://localhost:3000/api/v1").IsLoopback,"Localhost rejeitado.");foreach(var url in new[]{"http://example.invalid/api/v1","https://usuario:senha@example.invalid/","https://example.invalid/?token=x"}){try{AgentApiClient.ValidateUrl(url);throw new Exception("URL deveria ser rejeitada.");}catch(ArgumentException){}}return Task.CompletedTask;});
        await test("cliente HTTP: contrato estruturado, limite de payload e erro sem vazamento",async()=>{
            var handler=new Handler();using var api=new AgentApiClient(new HttpClient(handler));var c=Connection();handler.Response="{\"autorizado\":true,\"estado\":\"ENVIANDO\"}";
            var r=await api.TransitionAsync(c,Guid.NewGuid().ToString(),Guid.NewGuid().ToString(),"INICIAR",123,default);Check(r.Autorizado&&handler.Url!.EndsWith("/transicao")&&!handler.Url.Contains(c.Token)&&handler.Authorization=="Bearer "+c.Token&&handler.Body!.Contains("INICIAR"),"Contrato HTTP errado.");
            handler.Code=HttpStatusCode.Unauthorized;handler.Response=c.Token;try{await api.StatusAsync(c,default);throw new Exception("Deveria falhar.");}catch(AgentApiException ex){Check(!ex.ToString().Contains(c.Token),"Segredo na exceção.");}
            handler.Code=HttpStatusCode.OK;handler.Response=new string('x',262145);try{await api.StatusAsync(c,default);throw new Exception("Deveria falhar.");}catch(InvalidDataException){}
        });
        await test("produção gráfica: snapshot, acentos, observações, delivery e segunda via",()=>{var d=Document();d.SegundaVia=true;d.Cancelamento=true;d.Motivo="Cancelamento autorizado";d.Entrega=new(){Destinatario="Cliente fictício",Endereco="Endereço fictício"};var lines=ProductionLayout.Lines(d);Check(lines.Any(l=>l.Text.Contains("2x Prato"))&&lines.Any(l=>l.Text=="Sem cebola")&&lines.Any(l=>l.Text.Contains("SEGUNDA VIA"))&&lines.Any(l=>l.Text.Contains("Endereço")),"Conteúdo perdido.");Check(lines.Any(l=>l.Bold&&l.Text.Contains("LOCAL DA ENTREGA"))&&lines.Any(l=>l.Bold&&l.Text.Contains("2x Prato")),"Localização e pedidos precisam estar em negrito.");Check(!lines.Any(l=>l.Text.Contains("TOTAL")),"Inventou valor financeiro.");return Task.CompletedTask;});
        await test("produção gráfica: renderização real em bitmap de 80 mm e paginação de textos longos",()=>{
            var d=Document();d.Itens[0].Observacao=string.Join(" ",Enumerable.Repeat("Observação longa com acentuação",30));var lines=ProductionLayout.Lines(d);
            using var bitmap=new Bitmap(640,400);bitmap.SetResolution(203,203);using var graphics=Graphics.FromImage(bitmap);using var regular=new Font("Segoe UI",10);using var bold=new Font("Segoe UI",11,FontStyle.Bold);
            int index=0,offset=0,pages=0;bool more;
            do{graphics.Clear(Color.White);more=Restopdv.PrintAgent.Infrastructure.Printing.WindowsGraphicsPrinterTransport.RenderProductionPage(graphics,3f,1.8f,lines,regular,bold,ref index,ref offset);Check(++pages<30,"Paginação não progride.");}while(more);
            Check(pages>1&&index==lines.Count,"Texto foi truncado.");return Task.CompletedTask;
        });
        await test("prévia local: desenha o comprovante em 58 e 80 mm sem fila Windows", () =>
        {
            using var form = new Restopdv.PrintAgent.UI.PrintPreviewForm();
            var paper = Program.Descendants(form).OfType<ComboBox>().Single();
            var image = Program.Descendants(form).OfType<PictureBox>().Single();
            var wide = (Bitmap)image.Image!;
            var wideWidth = wide.Width;
            paper.SelectedIndex = 0;
            var narrow = (Bitmap)image.Image!;
            Check(narrow.Width < wideWidth, "A largura do papel não mudou.");
            var hasInk = Enumerable.Range(0, narrow.Width).Any(x =>
                Enumerable.Range(0, narrow.Height).Any(y => narrow.GetPixel(x, y).R < 100));
            Check(hasInk, "O comprovante foi renderizado em branco.");
            paper.SelectedIndex = 1;
            Check(image.Image!.Width == wideWidth, "A largura de 80 mm não foi restaurada.");
            return Task.CompletedTask;
        });
        await test("UI do cliente: não expõe vínculo, destinos ou endereço da API mesmo com runtime",()=>{
            using var f=new Fixture();
            using var form=new Restopdv.PrintAgent.UI.SettingsForm(f.Config,f.Discovery,new FakeTransport(),new FakeAutoStart(),new MemoryLog(),f.Worker);
            var controls=Program.Descendants(form).ToArray();
            Check(!controls.Any(c=>c.Name=="agentConnection"||c.Text.Contains("Vínculo com a API")||c.Text.Contains(f.Api.C.ApiUrl)),"Configuração técnica exposta ao cliente.");
            Check(controls.Any(c=>c.Name=="browserConnectionHint"),"Orientação de conexão local ausente.");
            return Task.CompletedTask;
        });
        await test("UI técnica sem entrada no cliente: status, destinos e layout sem sobreposição",async()=>{
            using var f=new Fixture();await f.Worker.PairAsync(f.Api.C.ApiUrl,"CODIGO",default);
            using var form=new Restopdv.PrintAgent.UI.AgentConnectionForm(f.Worker,f.Config);form.Show();await Task.Delay(150);
            await Task.Run(()=>f.Worker.StepAsync(default));await Task.Delay(50);
            Check(Program.Descendants(form).OfType<Label>().Any(l=>l.Text.Contains("API: Conectado")),"Estado de background não chegou à UI.");
            Check(Program.Descendants(form).OfType<ComboBox>().All(c=>c.Items.Count==3),"Destinos não carregaram impressoras.");
            foreach(var panel in Program.Descendants(form).OfType<TableLayoutPanel>())
            {var children=panel.Controls.Cast<Control>().Where(c=>c.Visible).ToArray();for(var i=0;i<children.Length;i++)for(var j=i+1;j<children.Length;j++)Check(!children[i].Bounds.IntersectsWith(children[j].Bounds),"Campos de vínculo sobrepostos.");}
            var path=Path.Combine(Environment.CurrentDirectory,"scratch","evidencias","print-agent-fase3-20261120");Directory.CreateDirectory(path);
            using var image=new Bitmap(form.Width,form.Height);form.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));image.Save(Path.Combine(path,"vinculo-simulado.png"));form.Close();
        });
    }
    private sealed class Handler:HttpMessageHandler
    {
        internal string Response="{}";internal HttpStatusCode Code=HttpStatusCode.OK;internal string? Url,Body,Authorization;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){Url=request.RequestUri!.ToString();Authorization=request.Headers.Authorization?.ToString();Body=request.Content==null?null:await request.Content.ReadAsStringAsync(ct);return new(Code){Content=new StringContent(Response)};}
    }
}
