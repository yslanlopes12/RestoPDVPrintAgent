using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;

namespace Restopdv.PrintAgent.Infrastructure.Api;

/// <summary>
/// Cliente HTTP para API do RestôPDV
/// </summary>
public class RestopdvApiClient : IRestopdvApiClient, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<RestopdvApiClient> _logger;

    public RestopdvApiClient(HttpClient httpClient, ILogger<RestopdvApiClient> logger)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public void SetAuthToken(string token)
    {
        _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public async Task<bool> CheckAvailabilityAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _httpClient.GetAsync("/api/v1/impressao/disponibilidade", cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("API disponibilidade retornou {Status}", response.StatusCode);
                return false;
            }

            var result = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            return result.GetProperty("ativa").GetBoolean();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erro ao verificar disponibilidade da API");
            return false;
        }
    }

    public async Task<IReadOnlyList<PrintJob>> ListJobsAsync(string restauranteId, Guid? referenciaId = null, CancellationToken cancellationToken = default)
    {
        try
        {
            var url = $"/api/v1/impressao/trabalhos?restauranteId={restauranteId}";
            if (referenciaId.HasValue)
                url += $"&referenciaId={referenciaId.Value}";

            var response = await _httpClient.GetAsync(url, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Listar trabalhos retornou {Status}", response.StatusCode);
                return Array.Empty<PrintJob>();
            }

            var jobs = await response.Content.ReadFromJsonAsync<List<PrintJob>>(cancellationToken);
            return jobs is { Count: > 0 } ? jobs : Array.Empty<PrintJob>();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erro ao listar trabalhos");
            return Array.Empty<PrintJob>();
        }
    }

    public async Task<PrintJob?> ReserveJobAsync(string restauranteId, Guid operadorId, Guid estacaoId, PrintDestination funcao, CancellationToken cancellationToken = default)
    {
        try
        {
            var request = new
            {
                estacaoId = estacaoId.ToString(),
                funcao = funcao.ToString().ToLowerInvariant()
            };

            var response = await _httpClient.PostAsJsonAsync($"/api/v1/impressao/reservar?restauranteId={restauranteId}", request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                    return null;

                _logger.LogWarning("Reservar trabalho retornou {Status}", response.StatusCode);
                return null;
            }

            var job = await response.Content.ReadFromJsonAsync<PrintJob>(cancellationToken);
            return job;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erro ao reservar trabalho");
            return null;
        }
    }

    public async Task<PrintJobTransitionResult> TransitionAsync(string restauranteId, Guid operadorId, Guid trabalhoId, Guid estacaoId, Guid token, PrintTransitionAction acao, int? tamanhoDocumento = null, CancellationToken cancellationToken = default)
    {
        try
        {
            var request = new
            {
                estacaoId = estacaoId.ToString(),
                token = token.ToString(),
                acao = acao.ToString(),
                tamanhoDocumento
            };

            var response = await _httpClient.PostAsJsonAsync($"/api/v1/impressao/trabalhos/{trabalhoId}/transicao?restauranteId={restauranteId}", request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Transição {Action} retornou {Status}", acao, response.StatusCode);
                return new PrintJobTransitionResult { Autorizado = false, Estado = PrintJobState.Falha };
            }

            var result = await response.Content.ReadFromJsonAsync<PrintJobTransitionResult>(cancellationToken);
            return result ?? new PrintJobTransitionResult { Autorizado = false, Estado = PrintJobState.Falha };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erro na transição {Action}", acao);
            return new PrintJobTransitionResult { Autorizado = false, Estado = PrintJobState.Falha };
        }
    }

    public async Task<PrintJob?> RequestSecondViaAsync(string restauranteId, Guid operadorId, Guid trabalhoId, string chaveIdempotencia, string motivo, CancellationToken cancellationToken = default)
    {
        try
        {
            var request = new
            {
                chaveIdempotencia,
                motivo
            };

            var response = await _httpClient.PostAsJsonAsync($"/api/v1/impressao/trabalhos/{trabalhoId}/segunda-via?restauranteId={restauranteId}", request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Segunda via retornou {Status}", response.StatusCode);
                return null;
            }

            var job = await response.Content.ReadFromJsonAsync<PrintJob>(cancellationToken);
            return job;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erro ao solicitar segunda via");
            return null;
        }
    }

    public void Dispose()
    {
        _httpClient?.Dispose();
    }

    public async Task<HttpResponseMessage> PostAsync(string endpoint, object? content = null, CancellationToken cancellationToken = default)
    {
        if (content != null)
        {
            return await _httpClient.PostAsJsonAsync(endpoint, content, cancellationToken);
        }
        return await _httpClient.PostAsync(endpoint, null, cancellationToken);
    }
}