using System.IO;
using System.Text.Json;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;

namespace Restopdv.PrintAgent.Infrastructure.Configuration;

/// <summary>
/// Serviço de configuração persistida em JSON
/// </summary>
public class JsonConfigurationService : IConfigurationService
{
    private readonly string _configPath;
    private readonly JsonSerializerOptions _jsonOptions;

    public string ConfigPath => _configPath;

    public JsonConfigurationService(string? configPath = null)
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var dir = Path.Combine(appData, "Restopdv.PrintAgent");
        _configPath = configPath ?? Path.Combine(dir, "settings.json");

        _jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };
    }

    public AgentSettings Load()
    {
        try
        {
            if (File.Exists(_configPath))
            {
                var json = File.ReadAllText(_configPath);
                var settings = JsonSerializer.Deserialize<AgentSettings>(json, _jsonOptions);
                if (settings?.Printers == null || settings.Printers.Any(p => p == null || string.IsNullOrWhiteSpace(p.Id) || string.IsNullOrWhiteSpace(p.Name)))
                    throw new InvalidDataException("Estrutura das configurações de impressoras inválida.");
                return settings;
            }
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Não foi possível carregar settings.json; o arquivo existente foi preservado.", ex);
        }

        return new AgentSettings();
    }

    public void Save(AgentSettings settings)
    {
        try
        {
            var dir = Path.GetDirectoryName(_configPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            // Escrita atômica: escreve em temp e move
            var tempPath = _configPath + ".tmp";
            var json = JsonSerializer.Serialize(settings, _jsonOptions);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _configPath, true);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Falha ao salvar configurações: {ex.Message}", ex);
        }
    }
}
