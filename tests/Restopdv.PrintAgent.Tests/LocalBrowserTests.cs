using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Restopdv.PrintAgent.Core.Models;
using Restopdv.PrintAgent.Infrastructure.Connection;
using Restopdv.PrintAgent.UI;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.App;
using Restopdv.PrintAgent.Infrastructure.Printing;

internal static class LocalBrowserTests
{
    private const string Origin = "http://localhost:5173";
    private const string ProductionOrigin = "https://app.restopdv.com.br";
    private static readonly LocalConnectRequest Account = new("restaurant-test:user-test", "Restaurante fictício");
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private sealed class Store : ILocalBrowserStore
    {
        internal LocalBrowserState State = new(); internal bool Fail; internal int Writes; internal int FailOnWrite;
        public LocalBrowserState Load() => JsonSerializer.Deserialize<LocalBrowserState>(JsonSerializer.Serialize(State))!;
        public void Save(LocalBrowserState state) { Writes++; if (Fail || Writes == FailOnWrite) throw new IOException("Disco simulado"); State = JsonSerializer.Deserialize<LocalBrowserState>(JsonSerializer.Serialize(state))!; }
    }
    private sealed class Printer : ILocalDocumentPrinter
    {
        internal int Prints; internal bool Fail; internal TaskCompletionSource<PrintResult>? Pending;
        public Task<PrintResult> PrintLocalAsync(string printer, IReadOnlyList<ProductionLine> lines, int paper, CancellationToken ct) { Prints++; return Pending?.Task ?? Task.FromResult(Fail ? PrintResult.Fail("Simulado") : PrintResult.Ok("simulado", 10)); }
    }
    private sealed class Fixture
    {
        internal readonly Store Store = new(); internal readonly Printer Printer = new();
        internal readonly FakeDiscovery Discovery = new() { Printers = [new() { Name = "POS fictícia", IsValid = true }, new() { Name = "PDF", IsValid = true, IsVirtual = true }] };
        internal int Approvals; internal string? Selected = "POS fictícia";
        internal LocalBrowserConnection Service;
        internal Fixture() { Service = New(); }
        internal LocalBrowserConnection New() => new(Store, Discovery, Printer, (_, _, _) => { Approvals++; return Task.FromResult(Selected); });
        internal async Task<string> Connect() => Token(await Service.Connect(Origin, Account, CancellationToken.None));
    }
    private static string Token(object value) => JsonSerializer.SerializeToElement(value).GetProperty("token").GetString()!;
    private static LocalPrintRequest Document(string? id = null) => new(id ?? Guid.NewGuid().ToString(), Account.Escopo, 80, Convert.ToBase64String([27, 64, 27, 69, 1, 84, 69, 83, 84, 69, 10]));
    private static async Task Reject(Func<Task> action, int status)
    {
        try { await action(); throw new Exception("Operação deveria ser recusada."); } catch (LocalConnectionException e) { Check(e.Status == status, "Status incorreto: " + e.Status); }
    }
    private sealed class Runtime:IAgentRuntime
    {
        public AgentRuntimeStatus Status=>new("Conectado");
        public event Action? Changed { add{} remove{} }
        internal int Links;internal string? Restaurant;internal string Station=Guid.NewGuid().ToString();
        public Task PairAsync(string url,string code,CancellationToken ct)=>throw new NotSupportedException();
        public Task<string> AuthorizeCentralAsync(string url,string code,string restaurant,CancellationToken ct){Links++;Restaurant=restaurant;return Task.FromResult(Station);}
        public string? InstallationFor(string restaurant)=>restaurant==Restaurant?Station:null;
    }
    internal static async Task Run(Func<string, Func<Task>, Task> test)
    {
        await test("central local: autorização nativa adicional não devolve credencial nem URL",async()=>{
            var f=new Fixture();var runtime=new Runtime();var account=new LocalConnectRequest(Guid.NewGuid()+":"+Guid.NewGuid(),"Restaurante fictício");
            var service=new LocalBrowserConnection(f.Store,f.Discovery,f.Printer,(_,_,_)=>Task.FromResult<string?>("POS fictícia"),runtime,(_,_,_)=>Task.FromResult(true));
            var token=Token(await service.Connect(Origin,account,default));var result=JsonSerializer.Serialize(await service.AuthorizeCentral(Origin,token,new(account.Escopo,account.Restaurante,"http://localhost:3000/api/v1",new string('A',24)),default));
            Check(runtime.Links==1&&runtime.Restaurant==account.Escopo.Split(':')[0]&&result.Contains(runtime.Station)&&!result.Contains("http")&&!result.Contains("token"),"Bootstrap expôs credencial ou tenant divergente.");
            service.Revoke(Origin,token);Check(runtime.InstallationFor(runtime.Restaurant!)==runtime.Station,"Logout local cancelou identidade operacional.");
        });
        await test("central local: negar consentimento ou revogar sessão durante autorização impede vínculo",async()=>{
            var f=new Fixture();var runtime=new Runtime();var account=new LocalConnectRequest(Guid.NewGuid()+":"+Guid.NewGuid(),"Restaurante fictício");
            var service=new LocalBrowserConnection(f.Store,f.Discovery,f.Printer,(_,_,_)=>Task.FromResult<string?>("POS fictícia"),runtime,(_,_,_)=>Task.FromResult(false));
            var token=Token(await service.Connect(Origin,account,default));var request=new CentralLocalAuthorization(account.Escopo,account.Restaurante,"http://localhost:3000/api/v1",new string('A',24));
            await Reject(async()=>await service.AuthorizeCentral(Origin,token,request,default),403);Check(runtime.Links==0,"Consentimento negado vinculou.");
            var denied=new LocalBrowserConnection(f.Store,f.Discovery,f.Printer,(_,_,_)=>Task.FromResult<string?>("POS fictícia"),runtime,(_,_,_)=>{service.Revoke(Origin,token);return Task.FromResult(true);});
            await Reject(async()=>await denied.AuthorizeCentral(Origin,token,request,default),401);Check(runtime.Links==0,"Vinculou após revogação.");
        });
        await test("central local: serviço correspondente ao App, sem host arbitrário nem credencial na URL",()=>{
            Check(CentralBrowserProtocol.ApiFor(Origin,"http://localhost:3000/api/v1").StartsWith("http://localhost:3000/"),"DEV local recusado.");
            Check(CentralBrowserProtocol.ApiFor(ProductionOrigin,"https://restopdv-api.onrender.com/api/v1") ==
                "https://restopdv-api.onrender.com/api/v1/", "O App oficial não reconheceu a API de produção.");
            foreach(var url in new[]{"https://example.invalid/api/v1","https://restopdv-api.onrender.com/api/v1","http://localhost:3001/api/v1"})
                try{CentralBrowserProtocol.ApiFor(Origin,url);throw new Exception("Serviço indevido permitido.");}catch(LocalConnectionException){}
            try { CentralBrowserProtocol.ApiFor(ProductionOrigin, "https://restopdv-api-developer.onrender.com/api/v1"); throw new Exception("App oficial aceitou API DEV."); }
            catch (LocalConnectionException) { }
            return Task.CompletedTask;
        });
        await test("navegador: consentimento nativo e impressora explícita, sem API/JWT", async () =>
        {
            var f = new Fixture(); var token = await f.Connect();
            Check(f.Approvals == 1 && f.Store.State.Grants.Count == 1 && f.Printer.Prints == 0, "Autorização ou envio inesperado.");
            Check(token.Length == 64 && !JsonSerializer.Serialize(f.Store.State).Contains(token), "Token persistido em texto puro.");
            Check(JsonSerializer.SerializeToElement(f.Service.Status(Origin, token)).GetProperty("impressora").GetString()=="POS fictícia", "Impressora não identificada.");
        });
        await test("navegador: recusa origens, escopo inválido e cancelamento nativo", async () =>
        {
            var f = new Fixture(); await Reject(async () => await f.Service.Connect("https://malicioso.invalid", Account, default), 400);
            await Reject(async () => await f.Service.Connect(Origin, Account with { Escopo = "invalido" }, default), 400);
            Check(f.Approvals == 0, "Origem inválida abriu janela."); f.Selected = null;
            await Reject(async () => await f.Connect(), 403); Check(f.Store.State.Grants.Count == 0, "Recusa salvou autorização.");
        });
        await test("navegador: fila virtual e indisponível nunca são autorizadas", async () =>
        {
            var f = new Fixture { Selected = "PDF" }; await Reject(async () => await f.Connect(), 503);
            f.Selected = "Não instalada"; await Reject(async () => await f.Connect(), 503); Check(f.Store.State.Grants.Count == 0, "Fila inválida autorizada.");
        });
        await test("navegador: limite de solicitações evita repetição de janelas", async () =>
        {
            var f = new Fixture { Selected = null }; for (int i = 0; i < 5; i++) await Reject(async () => await f.Connect(), 403);
            await Reject(async () => await f.Connect(), 429); Check(f.Approvals == 5, "Limite ignorado.");
        });
        await test("navegador: reinício recupera autorização sem código ou novo consentimento", async () =>
        {
            var f = new Fixture(); var token = await f.Connect(); f.Service = f.New(); f.Service.Status(Origin, token);
            await f.Service.Print(Origin, token, Document(), default); Check(f.Approvals == 1 && f.Printer.Prints == 1, "Reinício mudou autorização.");
        });
        await test("navegador: isolamento por origem e conta, revogação e expiração", async () =>
        {
            var f = new Fixture(); var token = await f.Connect();
            await Reject(async () => await f.Service.Print("http://localhost:5175", token, Document(), default), 401);
            await Reject(async () => await f.Service.Print(Origin, token, Document() with { Escopo = "other:user-test" }, default), 403);
            f.Service.Revoke(Origin, token); await Reject(() => Task.Run(() => f.Service.Status(Origin, token)), 401);
            token = await f.Connect(); f.Store.State.Grants[0].Expires = 1; await Reject(() => Task.Run(() => f.Service.Status(Origin, token)), 401);
            Check(f.Printer.Prints == 0, "Impressão não autorizada.");
        });
        await test("navegador: mesmo envio é idempotente inclusive após reinício", async () =>
        {
            var f = new Fixture(); var token = await f.Connect(); var doc = Document(); await f.Service.Print(Origin, token, doc, default);
            f.Service = f.New(); await f.Service.Print(Origin, token, doc, default); Check(f.Printer.Prints == 1, "Envio duplicado.");
            await Reject(async () => await f.Service.Print(Origin, token, doc with { Papel = 58 }, default), 409);
        });
        await test("navegador: falha serializada permanece incerta e nunca é reenviada", async () =>
        {
            var f = new Fixture(); var token = await f.Connect(); var doc = Document(); f.Printer.Fail = true;
            await Reject(async () => await f.Service.Print(Origin, token, doc, default), 503);
            f.Service = f.New(); f.Printer.Fail = false; await Reject(async () => await f.Service.Print(Origin, token, doc, default), 409);
            Check(f.Printer.Prints == 1, "Resultado incerto foi reenviado.");
        });
        await test("navegador: falha de diário antes do envio impede spooler", async () =>
        {
            var f = new Fixture(); var token = await f.Connect(); f.Store.Fail = true;
            try { await f.Service.Print(Origin, token, Document(), default); throw new Exception("Deveria falhar."); } catch (IOException) { }
            Check(f.Printer.Prints == 0, "Imprimiu sem persistir diário.");
        });
        await test("navegador: falha após envio mantém diário incerto na retomada", async () =>
        {
            var f = new Fixture(); var token = await f.Connect(); var doc = Document(); f.Store.FailOnWrite = f.Store.Writes + 2;
            try { await f.Service.Print(Origin, token, doc, default); throw new Exception("Deveria falhar."); } catch (IOException) { }
            f.Service = f.New(); await Reject(async () => await f.Service.Print(Origin, token, doc, default), 409); Check(f.Printer.Prints == 1, "Perda de ACK duplicou papel.");
        });
        await test("navegador: dois envios simultâneos não entram juntos no spooler", async () =>
        {
            var f = new Fixture(); var token = await f.Connect(); f.Printer.Pending = new(); var first = f.Service.Print(Origin, token, Document(), default);
            await Reject(async () => await f.Service.Print(Origin, token, Document(), default), 409);
            f.Printer.Pending.SetResult(PrintResult.Ok("simulado", 10)); await first; Check(f.Printer.Prints == 1, "Concorrência incorreta.");
        });
        await test("navegador: parser permite apenas texto e formatação conhecida", () =>
        {
            var lines = LocalReceiptParser.Parse([27, 64, 27, 69, 1, 27, 97, 2, 84, 69, 83, 84, 69, 10, 29, 86, 0]);
            Check(lines[0].Text == "TESTE" && lines[0].Bold && lines[0].Right && !lines[0].Center, "Formatação perdida.");
            foreach (var bytes in new byte[][] { [27, 112, 0, 10], [27], [27, 97, 9], [27, 64, 10] })
            { try { LocalReceiptParser.Parse(bytes); throw new Exception("Comando indevido permitido."); } catch (LocalConnectionException) { } }
            return Task.CompletedTask;
        });
        await test("navegador: armazenamento protegido temporário preserva diário e revogação", async () =>
        {
            var path = Path.Combine(Path.GetTempPath(), "restopdv-browser-tests-" + Guid.NewGuid() + ".bin");
            try
            {
                var f = new Fixture(); var store = new ProtectedBrowserStore(path); var service = new LocalBrowserConnection(store, f.Discovery, f.Printer, (_, _, _) => Task.FromResult<string?>("POS fictícia"));
                var token = Token(await service.Connect(Origin, Account, default)); Check(!Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains(token), "Segredo em texto.");
                service.Status(Origin, token); service.RevokeAll(); Check(store.Load().Grants.Count == 0, "Revogação não persistiu.");
            }
            finally { File.Delete(path); File.Delete(path + ".tmp"); }
        });
        await test("navegador: HTTP real loopback exige Host, Origin, token e JSON estrito", async () =>
        {
            var f = new Fixture(); await using var app = LocalBrowserServer.Create(f.Service, 0); await app.StartAsync();
            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) }; client.DefaultRequestHeaders.Add("Origin", Origin);
                using var hostile = new HttpRequestMessage(HttpMethod.Get, "/status"); hostile.Headers.Host = "rebind.invalid";
                Check((await client.SendAsync(hostile)).StatusCode == HttpStatusCode.Forbidden, "Host não validado.");
                Check((await client.GetAsync("/status")).StatusCode == HttpStatusCode.Unauthorized, "Status sem token.");
                var pair = await client.PostAsJsonAsync("/navegador/conectar", Account); pair.EnsureSuccessStatusCode();
                Check(pair.Headers.GetValues("Access-Control-Allow-Origin").Single() == Origin, "CORS incorreto.");
                var token = (await pair.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString(); client.DefaultRequestHeaders.Authorization = new("Bearer", token);
                Check((await client.GetAsync("/status")).IsSuccessStatusCode, "Status autenticado falhou.");
                Check((await client.PostAsJsonAsync("/imprimir", new { id = Guid.NewGuid(), escopo = Account.Escopo, papel = 80, bytes = Document().Bytes, comando = "indevido" })).StatusCode == HttpStatusCode.BadRequest, "Campos extras aceitos.");
                var doc = Document(); Check((await client.PostAsJsonAsync("/imprimir", doc)).IsSuccessStatusCode, "Envio HTTP falhou.");
                Check((await client.PostAsJsonAsync("/imprimir", doc)).IsSuccessStatusCode && f.Printer.Prints == 1, "HTTP duplicou envio.");
                Check((await client.DeleteAsync("/sessao")).IsSuccessStatusCode, "Revogação HTTP falhou.");
                Check((await client.GetAsync("/status")).StatusCode == HttpStatusCode.Unauthorized, "Revogação ignorada.");
            }
            finally { await app.StopAsync(); }
        });
        await test("impressora de teste: fluxo HTTP do App gera duas larguras e não duplica documento", async () =>
        {
            var folder = Path.Combine(Environment.CurrentDirectory, "scratch", "impressora-teste-" + Guid.NewGuid().ToString("N"));
            var printer = new SimulatedPrinter(folder);
            var flow = new LocalBrowserConnection(new Store(), printer, printer, (_, _, _) => Task.FromResult<string?>(SimulatedPrinter.Name));
            await using var app = LocalBrowserServer.Create(flow, 0, PrintSimulation.IsLocalTestOrigin);
            await app.StartAsync();
            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) };
                using var hosted = new HttpRequestMessage(HttpMethod.Get, "/status");
                hosted.Headers.Add("Origin", "https://restopdv.pages.dev");
                Check((await client.SendAsync(hosted)).StatusCode == HttpStatusCode.Forbidden, "O App hospedado alcançou o simulador.");
                client.DefaultRequestHeaders.Add("Origin", Origin);
                using var pair = await client.PostAsJsonAsync("/navegador/conectar", Account);
                pair.EnsureSuccessStatusCode();
                var token = (await pair.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
                client.DefaultRequestHeaders.Authorization = new("Bearer", token);
                Check((await client.GetAsync("/status")).IsSuccessStatusCode, "A impressora de teste não ficou disponível.");
                foreach (var paper in new[] { 58, 80 })
                {
                    var doc = Document() with { Papel = paper };
                    Check((await client.PostAsJsonAsync("/imprimir", doc)).IsSuccessStatusCode, "O envio HTTP de teste falhou.");
                    Check((await client.PostAsJsonAsync("/imprimir", doc)).IsSuccessStatusCode, "A repetição não confirmou o envio anterior.");
                }
                var files = Directory.GetFiles(folder, "*.png", SearchOption.AllDirectories);
                Check(files.Length == 2, "Quantidade de imagens divergente dos envios únicos.");
                var widths = new List<int>();
                foreach (var file in files)
                {
                    using var image = new Bitmap(file);
                    widths.Add(image.Width);
                    var hasInk = Enumerable.Range(0, 55).Any(y => Enumerable.Range(0, image.Width).Any(x => image.GetPixel(x, y).R < 200));
                    Check(hasInk, "A imagem saiu em branco.");
                }
                Check(widths.Order().SequenceEqual([365, 504]), "Larguras de bobina incorretas.");
            }
            finally { await app.StopAsync(); }
        });
        await test("navegador: CORS recusa site desconhecido e libera preflight exato", async () =>
        {
            var f = new Fixture(); await using var app = LocalBrowserServer.Create(f.Service, 0); await app.StartAsync();
            try
            {
                using var client = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
                client.DefaultRequestHeaders.Add("Origin", "https://malicioso.invalid"); Check((await client.GetAsync("/status")).StatusCode == HttpStatusCode.Forbidden, "CORS permissivo.");
                client.DefaultRequestHeaders.Remove("Origin"); client.DefaultRequestHeaders.Add("Origin", Origin);
                using var options = new HttpRequestMessage(HttpMethod.Options, "/navegador/conectar"); options.Headers.Add("Access-Control-Request-Method", "POST"); options.Headers.Add("Access-Control-Request-Headers", "content-type");
                var response = await client.SendAsync(options); Check(response.StatusCode == HttpStatusCode.NoContent && !response.Headers.Contains("Access-Control-Allow-Credentials"), "Preflight inseguro.");
                Check(f.Approvals == 0, "Preflight pediu consentimento.");
            }
            finally { await app.StopAsync(); }
        });
        await test("navegador: domínio oficial passa pelo preflight e ainda exige consentimento", async () =>
        {
            var f = new Fixture();
            f.Selected = null;
            await using var app = LocalBrowserServer.Create(f.Service, 0);
            await app.StartAsync();
            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) };
                foreach (var origin in new[] { ProductionOrigin, "http://app.restopdv.com.br", ProductionOrigin + ":8443", ProductionOrigin + ".invalid" })
                {
                    using var options = new HttpRequestMessage(HttpMethod.Options, "/navegador/conectar");
                    options.Headers.Add("Origin", origin);
                    options.Headers.Add("Access-Control-Request-Method", "POST");
                    options.Headers.Add("Access-Control-Request-Headers", "content-type");
                    using var response = await client.SendAsync(options);
                    Check(origin == ProductionOrigin
                        ? response.StatusCode == HttpStatusCode.NoContent && response.Headers.GetValues("Access-Control-Allow-Origin").Single() == origin
                        : response.StatusCode == HttpStatusCode.Forbidden && !response.Headers.Contains("Access-Control-Allow-Origin"),
                        "O preflight não respeitou exatamente a origem oficial.");
                }
                client.DefaultRequestHeaders.Add("Origin", ProductionOrigin);
                using var denied = await client.PostAsJsonAsync("/navegador/conectar", Account);
                Check(denied.StatusCode == HttpStatusCode.Forbidden && f.Approvals == 1 && f.Store.State.Grants.Count == 0,
                    "A origem oficial ignorou o consentimento local.");
                f.Selected = "POS fictícia";
                using var authorized = await client.PostAsJsonAsync("/navegador/conectar", Account);
                authorized.EnsureSuccessStatusCode();
                Check(f.Store.State.Grants.Single().Origin == ProductionOrigin, "A autorização não ficou restrita à origem oficial.");
            }
            finally { await app.StopAsync(); }
        });
        await test("navegador: janela de aprovação não seleciona principal nem imprime", async () =>
        {
            var f = new Fixture(); using var form = new BrowserApprovalForm(Origin, Account.Restaurante, Account.Escopo, f.Discovery); form.Show();
            for (int i = 0; i < 100 && !Program.Descendants(form).OfType<ComboBox>().Single().Items.Cast<object>().Any(); i++) await Task.Delay(10);
            var list = Program.Descendants(form).OfType<ComboBox>().Single(); Check(list.Items.Count == 1 && list.SelectedIndex == -1, "Fila virtual/default escolhida.");
            list.SelectedIndex = 0; Program.Descendants(form).OfType<Button>().Single(b => b.Text == "Permitir e conectar").PerformClick();
            Check(form.SelectedPrinter == "POS fictícia" && f.Printer.Prints == 0, "Consentimento imprimiu.");
        });
    }
}
