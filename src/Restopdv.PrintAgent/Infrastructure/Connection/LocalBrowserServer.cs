using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Restopdv.PrintAgent.Core.Interfaces;
namespace Restopdv.PrintAgent.Infrastructure.Connection;

/// <summary>HTTP exclusivamente loopback, dentro do agente existente; sem URL ACL, serviço ou firewall.</summary>
internal sealed class LocalBrowserServer(LocalBrowserConnection connection, ILogService log) : BackgroundService
{
    internal const int Port = 17891;
    internal static WebApplication Create(LocalBrowserConnection connection, int port = Port, Func<string, bool>? restrictOrigin = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders(); // Não registrar headers/segredos/documentos via access log.
        builder.WebHost.ConfigureKestrel(k => { k.AddServerHeader = false; k.Listen(IPAddress.Loopback, port); k.Limits.MaxRequestBodySize = 100000; k.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(5); k.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(10); k.Limits.MaxConcurrentConnections = 16; });
        var app = builder.Build();
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
        app.Run(async context =>
        {
            var req = context.Request; var res = context.Response;
            var expectedHost = "127.0.0.1:" + context.Connection.LocalPort;
            var origin = req.Headers.Origin.ToString();
            res.Headers.CacheControl = "no-store"; res.Headers["X-Content-Type-Options"] = "nosniff";
            if (req.Host.Value != expectedHost || !LocalBrowserConnection.AllowedOrigin(origin) || restrictOrigin?.Invoke(origin) == false) { res.StatusCode = 403; return; }
            res.Headers.AccessControlAllowOrigin = origin; res.Headers.Vary = "Origin";
            if (req.Method == "OPTIONS")
            {
                var headers = req.Headers.AccessControlRequestHeaders.ToString().Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                if (headers.Any(h => !new[] { "authorization", "content-type" }.Contains(h.ToLowerInvariant())) || !new[] { "GET", "POST", "DELETE" }.Contains(req.Headers.AccessControlRequestMethod.ToString())) { res.StatusCode = 403; return; }
                res.Headers.AccessControlAllowMethods = "GET, POST, DELETE"; res.Headers.AccessControlAllowHeaders = "Authorization, Content-Type";
                res.Headers["Access-Control-Allow-Private-Network"] = "true"; res.StatusCode = 204; return;
            }
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(req.HttpContext.RequestAborted);
            deadline.CancelAfter(TimeSpan.FromSeconds(req.Path == "/navegador/conectar" || req.Path=="/central/autorizar" ? 60 : 25));
            try
            {
                if (req.QueryString.HasValue) throw new LocalConnectionException(400, "Parâmetros não permitidos na URL.");
                var token = req.Headers.Authorization.ToString() is var header && header.StartsWith("Bearer ", StringComparison.Ordinal) ? header[7..] : "";
                async Task<T> Body<T>()
                {
                    if (!req.HasJsonContentType()) throw new LocalConnectionException(415, "Utilize JSON.");
                    return await JsonSerializer.DeserializeAsync<T>(req.Body, json, deadline.Token) ?? throw new LocalConnectionException(400, "Solicitação inválida.");
                }
                object result;
                if (req.Path == "/navegador/conectar" && req.Method == "POST") result = await connection.Connect(origin, await Body<LocalConnectRequest>(), deadline.Token);
                else if(req.Path=="/central/instalacao"&&req.Method=="POST")result=connection.CentralInstallation(origin,token,await Body<CentralLocalQuery>());
                else if(req.Path=="/central/autorizar"&&req.Method=="POST")result=await connection.AuthorizeCentral(origin,token,await Body<CentralLocalAuthorization>(),deadline.Token);
                else if (req.Path == "/status" && req.Method == "GET") result = connection.Status(origin, token);
                else if (req.Path == "/sessao" && req.Method == "DELETE") { connection.Revoke(origin, token); result = new { status = "revogada" }; }
                else if (req.Path == "/imprimir" && req.Method == "POST") result = await connection.Print(origin, token, await Body<LocalPrintRequest>(), deadline.Token);
                else throw new LocalConnectionException(404, "Rota local indisponível.");
                await res.WriteAsJsonAsync(result, deadline.Token);
            }
            catch (LocalConnectionException e) { res.StatusCode = e.Status; await res.WriteAsJsonAsync(new { mensagem = e.Message }); }
            catch (JsonException) { res.StatusCode = 400; await res.WriteAsJsonAsync(new { mensagem = "Solicitação JSON inválida." }); }
            catch (BadHttpRequestException) { res.StatusCode = 400; }
            catch (OperationCanceledException) { if (!res.HasStarted) res.StatusCode = 408; }
            catch (Exception) { if (!res.HasStarted) { res.StatusCode = 503; await res.WriteAsJsonAsync(new { mensagem = "Operação local não confirmada. Confira o agente e o papel antes de tentar novamente." }); } }
        });
        return app;
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using var app = Create(connection);
        try { await app.StartAsync(stoppingToken); log.Log(LogLevel.Information, "Conexão local do navegador disponível em loopback."); await app.WaitForShutdownAsync(stoppingToken); }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception) { log.Log(LogLevel.Warning, "Conexão local indisponível. Verifique se a ponte anterior ocupa a porta 17891; nenhum serviço foi encerrado automaticamente."); }
        finally { await app.StopAsync(CancellationToken.None); }
    }
}
