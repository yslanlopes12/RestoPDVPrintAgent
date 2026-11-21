using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net.Http.Headers;
using Restopdv.PrintAgent.App;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Infrastructure.Api;
using Restopdv.PrintAgent.Infrastructure.Configuration;
using Restopdv.PrintAgent.Infrastructure.Printing;
using Restopdv.PrintAgent.Infrastructure.Security;

namespace Restopdv.PrintAgent;

/// <summary>
/// Ponto de entrada da aplicação
/// </summary>
public class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Verifica se já existe instância rodando
        if (!SingleInstanceGuard.TryAcquire())
        {
            MessageBox.Show(
                "RestôPDV Print Agent já está em execução.",
                "RestôPDV Print Agent",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();

        var host = CreateHostBuilder(args).Build();

        // Inicia o host em background
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        var worker = host.Services.GetRequiredService<PrintQueueWorker>();

        // Inicia o worker em background
        _ = Task.Run(async () =>
        {
            try
            {
                await host.StartAsync();
                await worker.StartAsync(lifetime.ApplicationStopping);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Erro ao iniciar worker: {ex}");
            }
        });

        // Executa aplicação Windows Forms (System Tray)
        var trayContext = host.Services.GetRequiredService<TrayApplicationContext>();
        Application.Run(trayContext);

        // Cleanup
        lifetime.StopApplication();
    }

    public static IHostBuilder CreateHostBuilder(string[] args) =>
        Host.CreateDefaultBuilder(args)
            .ConfigureAppConfiguration((context, config) =>
            {
                config.SetBasePath(AppContext.BaseDirectory);
                config.AddJsonFile("appsettings.json", optional: false, reloadOnChange: true);
            })
            .ConfigureServices((context, services) =>
            {
                // Configuração
                services.Configure<PrintAgentSettings>(context.Configuration.GetSection(PrintAgentSettings.SectionName));
                services.AddSingleton(sp => sp.GetRequiredService<IOptionsMonitor<PrintAgentSettings>>().CurrentValue);

                // Infraestrutura
                services.AddHttpClient<IRestopdvApiClient, RestopdvApiClient>((sp, client) =>
                {
                    var settings = sp.GetRequiredService<IOptions<PrintAgentSettings>>().Value;
                    client.BaseAddress = new Uri(settings.ApiBaseUrl);
                    client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                    client.Timeout = TimeSpan.FromSeconds(30);
                });
                services.AddSingleton<IPrinterTransport, WindowsGraphicsPrinterTransport>(sp =>
                {
                    var settings = sp.GetRequiredService<IOptions<PrintAgentSettings>>().Value;
                    var logger = sp.GetRequiredService<ILogger<WindowsGraphicsPrinterTransport>>();
                    return new WindowsGraphicsPrinterTransport(settings.PrinterName, logger);
                });
                services.AddSingleton<IPrinterDiscovery, WindowsPrinterDiscovery>();
                services.AddSingleton<ConfigurationService>();
                services.AddSingleton<SecureStorage>();

                // App
                services.AddSingleton<PrintQueueWorker>();
                services.AddSingleton<TrayApplicationContext>();

                // Hosted service para o worker
                services.AddHostedService(sp => sp.GetRequiredService<PrintQueueWorker>());
            })
            .ConfigureLogging((context, logging) =>
            {
                logging.ClearProviders();
                logging.AddConsole();
                logging.AddDebug();
                logging.SetMinimumLevel(LogLevel.Information);
            });
}

/// <summary>
/// Garante instância única usando Mutex
/// </summary>
public static class SingleInstanceGuard
{
    private static Mutex? _mutex;

    public static bool TryAcquire()
    {
        var mutexName = "Global\\RestopdvPrintAgent_SingleInstance";
        try
        {
            _mutex = new Mutex(true, mutexName, out var createdNew);
            return createdNew;
        }
        catch
        {
            return false;
        }
    }

    public static void Release()
    {
        _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        _mutex = null;
    }
}