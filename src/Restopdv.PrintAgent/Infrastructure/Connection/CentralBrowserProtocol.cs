using Restopdv.PrintAgent.Core.Interfaces;
namespace Restopdv.PrintAgent.Infrastructure.Connection;

internal sealed record CentralLocalQuery(string Escopo);
internal sealed record CentralLocalAuthorization(string Escopo,string Restaurante,string ApiUrl,string Codigo);
internal static class CentralBrowserProtocol
{
    internal static string ApiFor(string origin,string value)
    {
        if(string.IsNullOrWhiteSpace(value)||value.Length>500)throw new LocalConnectionException(400,"Configuração do serviço inválida.");
        var uri=AgentApiClient.ValidateUrl(value);var site=new Uri(origin);
        if(uri.AbsolutePath!="/api/v1/")throw new LocalConnectionException(400,"Configuração do serviço incompatível.");
        var local=site.IsLoopback&&site.Scheme=="http";
        var allowed=local&&(uri.IsLoopback&&uri.Scheme=="http"&&uri.Port==3000||uri.Host=="restopdv-api-developer.onrender.com"&&uri.Scheme=="https"&&uri.IsDefaultPort)
            ||LocalBrowserConnection.IsProductionOrigin(origin)&&uri.Host=="restopdv-api.onrender.com"&&uri.Scheme=="https"&&uri.IsDefaultPort
            ||site.Host=="restopdv-develop.pages.dev"&&uri.Host=="restopdv-api-developer.onrender.com"&&uri.Scheme=="https"&&uri.IsDefaultPort;
        if(!allowed)throw new LocalConnectionException(403,"O serviço não corresponde a este App. Consulte o suporte.");
        return uri.AbsoluteUri;
    }
}
