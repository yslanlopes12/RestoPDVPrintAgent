using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Restopdv.PrintAgent.App;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Infrastructure.Configuration;
using Restopdv.PrintAgent.Infrastructure.Logging;
using Restopdv.PrintAgent.Infrastructure.Printing;
using Restopdv.PrintAgent.Infrastructure.Startup;
using Restopdv.PrintAgent.UI;
using Restopdv.PrintAgent.Infrastructure.Connection;

namespace Restopdv.PrintAgent;

/// <summary>
/// Ponto de entrada do RestôPDV Print Agent
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        // Garante instância única antes de inicializar DI
        var singleInstance = new MutexSingleInstanceManager();
        if (!singleInstance.TryAcquire())
        {
            // Sinaliza instância existente para mostrar janela
            singleInstance.SignalExistingInstance();
            return;
        }

        try
        {
            var host = CreateHostBuilder(args).Build();

            var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
            var trayContext = host.Services.GetRequiredService<TrayApplicationContext>();

            // Registra shutdown
            lifetime.ApplicationStopping.Register(() =>
            {
                trayContext.RequestShutdown();
            });

            // Inicia host
            host.Start();

            // Executa message loop da bandeja
            Application.Run(trayContext);

            lifetime.StopApplication();
            host.StopAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
            trayContext.Dispose();
            host.Dispose();
        }
        catch (Exception ex)
        {
            // Log crítico antes de sair
            try
            {
                var logService = new FileLogService();
                logService.Log(LogLevel.Critical, "Falha fatal na inicialização", ex);
            }
            catch { }

            MessageBox.Show(
                $"Erro ao iniciar RestôPDV Print Agent:\n{ex.Message}",
                "Erro Fatal", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            singleInstance.Release();
        }
    }

    private static IHostBuilder CreateHostBuilder(string[] args) =>
        Host.CreateDefaultBuilder(args)
            .ConfigureAppConfiguration((context, config) =>
            {
                config.SetBasePath(AppContext.BaseDirectory);
                config.AddJsonFile("appsettings.json", optional: true, reloadOnChange: true);
            })
            .ConfigureServices((context, services) =>
            {
                // Configuração
                services.AddSingleton<IConfigurationService, JsonConfigurationService>();

                // Logging
                services.AddSingleton<ILogService>(sp =>
                {
                    var cfg = context.Configuration.GetSection("Application");
                    var retention = cfg.GetValue<int>("LogRetentionDays", 7);
                    var maxSize = cfg.GetValue<int>("MaxLogSizeMB", 5);
                    return new FileLogService(retention, maxSize);
                });

                // Impressão
                services.AddSingleton<IPrinterDiscovery, WindowsPrinterDiscovery>();
                services.AddSingleton<IPrinterTransport, WindowsGraphicsPrinterTransport>();
                services.AddSingleton<IJobPrinterTransport>(sp=>(IJobPrinterTransport)sp.GetRequiredService<IPrinterTransport>());
                services.AddSingleton<ILocalDocumentPrinter>(sp=>(ILocalDocumentPrinter)sp.GetRequiredService<IPrinterTransport>());
                services.AddSingleton<ILocalBrowserStore,ProtectedBrowserStore>();
                services.AddSingleton(sp=>new LocalBrowserConnection(sp.GetRequiredService<ILocalBrowserStore>(),sp.GetRequiredService<IPrinterDiscovery>(),sp.GetRequiredService<ILocalDocumentPrinter>(),
                    (origin,request,ct)=>sp.GetRequiredService<TrayApplicationContext>().ApproveLocalBrowser(origin,request,ct),sp.GetRequiredService<IAgentRuntime>(),
                    (origin,restaurant,ct)=>sp.GetRequiredService<TrayApplicationContext>().ApproveCentral(origin,restaurant,ct)));
                services.AddHostedService<LocalBrowserServer>();
                services.AddSingleton<IConnectionStore,ProtectedConnectionStore>();
                services.AddSingleton<IAgentApi>(_=>new AgentApiClient());
                services.AddSingleton<AgentWorker>();
                services.AddSingleton<IAgentRuntime>(sp=>sp.GetRequiredService<AgentWorker>());
                services.AddHostedService<AgentWorker>(sp=>sp.GetRequiredService<AgentWorker>());

                // Sistema
                services.AddSingleton<IAutoStartService>(sp =>
                    new WindowsAutoStartService(Environment.ProcessPath ?? Application.ExecutablePath));
                services.AddSingleton<ISingleInstanceManager, MutexSingleInstanceManager>();

                // UI
                services.AddTransient<SettingsForm>();
                services.AddTransient<DiagnosticsForm>();
                services.AddTransient<AboutForm>();

                // Contexto da bandeja
                services.AddSingleton<TrayApplicationContext>();
            })
            .ConfigureLogging((context, logging) =>
            {
                logging.ClearProviders();
                logging.AddConsole();
                logging.SetMinimumLevel(LogLevel.Information);
            });
}
