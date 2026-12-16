using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;
using Restopdv.PrintAgent.Infrastructure.Configuration;

namespace Restopdv.PrintAgent.Infrastructure.Connection;

internal sealed record LocalConnectRequest(string Escopo, string Restaurante);
internal sealed record LocalPrintRequest(string Id, string Escopo, int Papel, string Bytes);
internal sealed class LocalGrant
{
    public string Hash { get; set; } = "";
    public string Origin { get; set; } = "";
    public string Scope { get; set; } = "";
    public string Printer { get; set; } = "";
    public long Expires { get; set; }
}
internal sealed class LocalJob
{
    public string Key { get; set; } = "";
    public string Content { get; set; } = "";
    public bool Sent { get; set; }
    public DateTimeOffset Created { get; set; }
}
internal sealed class LocalBrowserState
{
    public List<LocalGrant> Grants { get; set; } = [];
    public List<LocalJob> Jobs { get; set; } = [];
}
internal interface ILocalBrowserStore
{
    LocalBrowserState Load();
    void Save(LocalBrowserState state);
}
internal sealed class ProtectedBrowserStore(string? path = null) : ILocalBrowserStore
{
    private readonly string _path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Restopdv.PrintAgent", "browser-connections.bin");
    public LocalBrowserState Load()
    {
        if (!File.Exists(_path)) return new();
        if (new FileInfo(_path).Length > 32 * 1024 * 1024) throw new InvalidDataException("Diário local excede o limite.");
        var bytes = ProtectedConnectionStore.Protect(File.ReadAllBytes(_path), false);
        try { return JsonSerializer.Deserialize<LocalBrowserState>(bytes) ?? throw new InvalidDataException("Autorizações locais inválidas."); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
    public void Save(LocalBrowserState state)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(state);
        try
        {
            var encrypted = ProtectedConnectionStore.Protect(bytes, true);
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            using (var file = new FileStream(_path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None)) { file.Write(encrypted); file.Flush(true); }
            File.Move(_path + ".tmp", _path, true);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
}
internal sealed class LocalConnectionException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}
internal interface ILocalDocumentPrinter
{
    Task<PrintResult> PrintLocalAsync(string printer, IReadOnlyList<ProductionLine> lines, int paper, CancellationToken ct);
}

/// <summary>Autoridade local independente de JWT/Neon. Só concede acesso após consentimento nativo.</summary>
internal sealed class LocalBrowserConnection
{
    private readonly ILocalBrowserStore _store;
    private readonly IPrinterDiscovery _discovery;
    private readonly ILocalDocumentPrinter _printer;
    private readonly Func<string, LocalConnectRequest, CancellationToken, Task<string?>> _approve;
    private readonly IAgentRuntime? _runtime;
    private readonly Func<string,string,CancellationToken,Task<bool>>? _approveCentral;
    private readonly object _sync = new();
    private readonly SemaphoreSlim _pairing = new(1, 1), _printing = new(1, 1);
    private readonly Queue<DateTimeOffset> _attempts = new();
    internal LocalBrowserConnection(ILocalBrowserStore store, IPrinterDiscovery discovery, ILocalDocumentPrinter printer,
        Func<string, LocalConnectRequest, CancellationToken, Task<string?>> approve,IAgentRuntime? runtime=null,
        Func<string,string,CancellationToken,Task<bool>>? approveCentral=null)
    { _store = store; _discovery = discovery; _printer = printer; _approve = approve; _runtime=runtime;_approveCentral=approveCentral; }
    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    internal static bool IsProductionOrigin(string origin) => origin is "https://app.restopdv.com.br" or "https://restopdv.pages.dev";

    internal static bool AllowedOrigin(string origin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var u) || origin != u.GetLeftPart(UriPartial.Authority) || !string.IsNullOrEmpty(u.UserInfo)) return false;
        return IsProductionOrigin(origin) || origin == "https://restopdv-develop.pages.dev"
            || u.Scheme == "http" && new[] { "localhost", "127.0.0.1" }.Contains(u.Host) && u.Port is >= 5173 and <= 5175;
    }
    private static bool ScopeValid(string scope) => scope != null && scope.Length is > 2 and <= 160 && scope.Split(':') is [var restaurant, var user]
        && new[] { restaurant, user }.All(s => s.Length > 0 && s.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'));
    private LocalGrant Authorize(LocalBrowserState state, string origin, string token)
    {
        if (token.Length != 64 || token.Any(c => !Uri.IsHexDigit(c))) throw new LocalConnectionException(401, "Autorize o navegador no Print Agent.");
        return state.Grants.SingleOrDefault(g => g.Origin == origin && g.Hash == Hash(token) && g.Expires > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            ?? throw new LocalConnectionException(401, "Autorização local vencida ou revogada. Conecte novamente.");
    }
    private bool Ready(string name) => _discovery.RefreshPrinter(name) is { IsValid: true, IsVirtual: false };
    public async Task<object> Connect(string origin, LocalConnectRequest request, CancellationToken ct)
    {
        if (!AllowedOrigin(origin) || !ScopeValid(request.Escopo) || string.IsNullOrWhiteSpace(request.Restaurante) || request.Restaurante.Length > 100 || request.Restaurante.Any(char.IsControl))
            throw new LocalConnectionException(400, "Solicitação local inválida.");
        lock (_sync)
        {
            while (_attempts.TryPeek(out var at) && at < DateTimeOffset.UtcNow.AddMinutes(-1)) _attempts.Dequeue();
            if (_attempts.Count >= 5) throw new LocalConnectionException(429, "Aguarde antes de solicitar outra autorização.");
            _attempts.Enqueue(DateTimeOffset.UtcNow);
        }
        if (!await _pairing.WaitAsync(0, ct)) throw new LocalConnectionException(409, "Há uma autorização aguardando no Print Agent.");
        try
        {
            var name = await _approve(origin, request, ct);
            if (name == null) throw new LocalConnectionException(403, "Conexão não autorizada no Print Agent.");
            ct.ThrowIfCancellationRequested();
            if (!Ready(name)) throw new LocalConnectionException(503, "Selecione uma impressora física disponível no Windows.");
            var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            var expires = DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeMilliseconds();
            lock (_sync)
            {
                var state = _store.Load();
                state.Grants.RemoveAll(g => g.Expires <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                // Novo consentimento substitui somente os acessos deste site/conta, não de outros restaurantes.
                state.Grants.RemoveAll(g => g.Origin == origin && g.Scope == request.Escopo);
                if (state.Grants.Count >= 100) throw new LocalConnectionException(409, "Revogue acessos antigos no Print Agent.");
                state.Grants.Add(new() { Hash = Hash(token), Origin = origin, Scope = request.Escopo, Printer = name, Expires = expires });
                _store.Save(state);
            }
            return new { token, expira = expires, impressora = name, conexaoWindows = "windows", aplicativo = "restopdv-print-agent" };
        }
        finally { _pairing.Release(); }
    }
    public object Status(string origin, string token)
    {
        LocalGrant grant;
        lock (_sync) grant = Authorize(_store.Load(), origin, token);
        if (!Ready(grant.Printer)) throw new LocalConnectionException(503, "A impressora autorizada não está disponível no Windows.");
        return new { status = "disponivel", impressora = grant.Printer, conexaoWindows = "windows", aplicativo = "restopdv-print-agent" };
    }
    public void Revoke(string origin, string token)
    {
        lock (_sync)
        {
            var state = _store.Load(); var grant = Authorize(state, origin, token);
            state.Grants.Remove(grant); _store.Save(state);
        }
    }
    public void RevokeAll() { lock (_sync) { var state = _store.Load(); state.Grants.Clear(); _store.Save(state); } }
    private string RestaurantFor(string origin,string token,string scope)
    {
        lock(_sync){var grant=Authorize(_store.Load(),origin,token);if(grant.Scope!=scope)throw new LocalConnectionException(403,"Conta diferente da autorizada neste navegador.");return scope.Split(':')[0];}
    }
    public object CentralInstallation(string origin,string token,CentralLocalQuery request)
    {
        var restaurant=RestaurantFor(origin,token,request.Escopo);
        return new {estacaoId=_runtime?.InstallationFor(restaurant),impressoras=_discovery.GetInstalledPrinters().Where(p=>!p.IsVirtual&&p.Name.Length<=120).Select(p=>new{nome=p.Name,disponivel=p.IsValid}).ToArray()};
    }
    public async Task<object> AuthorizeCentral(string origin,string token,CentralLocalAuthorization request,CancellationToken ct)
    {
        var restaurant=RestaurantFor(origin,token,request.Escopo);
        if(_runtime==null||_approveCentral==null)throw new LocalConnectionException(503,"Atualize o Print Agent para configurar uma central.");
        if(!Guid.TryParse(restaurant,out _)||string.IsNullOrWhiteSpace(request.Restaurante)||request.Restaurante.Length>100||request.Restaurante.Any(char.IsControl)
            ||request.Codigo==null||request.Codigo.Length!=24||request.Codigo.Any(c=>!Uri.IsHexDigit(c)))throw new LocalConnectionException(400,"Autorização de central inválida.");
        var url=CentralBrowserProtocol.ApiFor(origin,request.ApiUrl);
        if(!await _pairing.WaitAsync(0,ct))throw new LocalConnectionException(409,"Há uma autorização aguardando neste computador.");
        try
        {
            if(!await _approveCentral(origin,request.Restaurante,ct))throw new LocalConnectionException(403,"Central não autorizada no Windows.");
            RestaurantFor(origin,token,request.Escopo); // Revalida logout/revogação durante o consentimento.
            var id=await _runtime.AuthorizeCentralAsync(url,request.Codigo,restaurant,ct);
            return new {estacaoId=id}; // A credencial operacional nunca volta ao navegador.
        }
        finally{_pairing.Release();}
    }
    public async Task<object> Print(string origin, string token, LocalPrintRequest request, CancellationToken ct)
    {
        if (!Guid.TryParseExact(request.Id, "D", out _) || !ScopeValid(request.Escopo) || request.Papel is not (58 or 80) || request.Bytes == null || request.Bytes.Length > 87384)
            throw new LocalConnectionException(400, "Documento local inválido.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(request.Bytes); } catch (FormatException) { throw new LocalConnectionException(400, "Documento inválido."); }
        var lines = LocalReceiptParser.Parse(bytes);
        if (!await _printing.WaitAsync(0, ct)) throw new LocalConnectionException(409, "Já há uma impressão local em andamento.");
        try
        {
            string printer, key;
            lock (_sync)
            {
                var state = _store.Load(); var grant = Authorize(state, origin, token); printer = grant.Printer;
                if (grant.Scope != request.Escopo) throw new LocalConnectionException(403, "A impressão não pertence à conta autorizada.");
                key = Hash(origin + "|" + grant.Scope + "|" + request.Id);
                var content = Hash(printer + "|" + request.Papel + "|" + request.Bytes);
                var previous = state.Jobs.SingleOrDefault(j => j.Key == key);
                if (previous != null)
                {
                    if (previous.Content != content) throw new LocalConnectionException(409, "Identificador de envio reutilizado com conteúdo diferente.");
                    if (!previous.Sent) throw new LocalConnectionException(409, "Envio anterior incerto. Confira o papel antes de solicitar outra via.");
                    return new { status = "enviado", envioId = request.Id };
                }
                if (!Ready(printer)) throw new LocalConnectionException(503, "Impressora indisponível no Windows.");
                state.Jobs.RemoveAll(j => j.Created < DateTimeOffset.UtcNow.AddDays(-30));
                if (state.Jobs.Count >= 50000) throw new LocalConnectionException(503, "Diário de impressão cheio; consulte o suporte.");
                state.Jobs.Add(new() { Key = key, Content = content, Created = DateTimeOffset.UtcNow });
                _store.Save(state); // Ambíguo antes do spooler; nunca reenviar após reinício/ACK perdido.
            }
            var result = await _printer.PrintLocalAsync(printer, lines, request.Papel, ct);
            if (!result.Success) throw new LocalConnectionException(503, "Envio não confirmado. Confira o papel antes de solicitar outra via.");
            lock (_sync) { var state = _store.Load(); state.Jobs.Single(j => j.Key == key).Sent = true; _store.Save(state); }
            return new { status = "enviado", envioId = request.Id };
        }
        finally { _printing.Release(); }
    }
}
