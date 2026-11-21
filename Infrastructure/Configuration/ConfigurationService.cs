using Microsoft.Extensions.Configuration;
using System.IO;
using System.Text.Json;
using Restopdv.PrintAgent.Core.Models;

namespace Restopdv.PrintAgent.Infrastructure.Configuration;

/// <summary>
/// Configuração do Print Agent
/// </summary>
public class PrintAgentSettings
{
    public const string SectionName = "PrintAgent";

    public string ApiBaseUrl { get; set; } = "http://localhost:3000/api/v1";
    public int PollingIntervalSeconds { get; set; } = 10;
    public int MaxRetryAttempts { get; set; } = 3;
    public int RequestTimeoutSeconds { get; set; } = 30;
    public bool AutoStart { get; set; } = false;
    public string StationId { get; set; } = string.Empty;
    public string PrinterName { get; set; } = string.Empty;
    public int LogRetentionDays { get; set; } = 7;
}

/// <summary>
/// Serviço de configuração persistida
/// </summary>
public class ConfigurationService
{
    private readonly IConfiguration _configuration;
    private readonly string _configPath;
    private PrintAgentSettings _settings;

    public ConfigurationService(IConfiguration configuration)
    {
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _configPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Restopdv.PrintAgent",
            "config.json"
        );

        _settings = new PrintAgentSettings();
        _configuration.GetSection(PrintAgentSettings.SectionName).Bind(_settings);
        LoadFromFile();
    }

    public PrintAgentSettings Settings => _settings;

    public void UpdateSettings(Action<PrintAgentSettings> update)
    {
        update(_settings);
        SaveToFile();
    }

    public void SetStationId(string stationId)
    {
        _settings.StationId = stationId;
        SaveToFile();
    }

    public void SetPrinterName(string printerName)
    {
        _settings.PrinterName = printerName;
        SaveToFile();
    }

    public void SetAuthToken(string token)
    {
        // Token não persiste no arquivo - apenas em memória
    }

    private void LoadFromFile()
    {
        try
        {
            if (File.Exists(_configPath))
            {
                var json = File.ReadAllText(_configPath);
                var saved = JsonSerializer.Deserialize<PrintAgentSettings>(json);
                if (saved != null)
                {
                    // Mescla com configurações do appsettings (API URL vem do appsettings)
                    var apiUrl = _settings.ApiBaseUrl;
                    _settings = saved;
                    _settings.ApiBaseUrl = apiUrl;
                }
            }
        }
        catch (Exception)
        {
            // Ignora erro de leitura, usa padrões
        }
    }

    private void SaveToFile()
    {
        try
        {
            var dir = Path.GetDirectoryName(_configPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(_settings, new JsonSerializerOptions
            {
                WriteIndented = true
            });
            File.WriteAllText(_configPath, json);
        }
        catch (Exception ex)
        {
            // Log silencioso - configuração não crítica
        }
    }
}