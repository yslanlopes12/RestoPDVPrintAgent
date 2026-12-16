using System.Diagnostics;
using Restopdv.PrintAgent.Infrastructure.Connection;
using Restopdv.PrintAgent.Infrastructure.Printing;

namespace Restopdv.PrintAgent.App;

internal static class PrintSimulation
{
    internal static bool IsLocalTestOrigin(string origin) =>
        LocalBrowserConnection.AllowedOrigin(origin) && origin.StartsWith("http://", StringComparison.Ordinal);

    internal static void Run()
    {
        var output = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Restopdv.PrintAgent", "Simulacao");
        Directory.CreateDirectory(output);
        using var dispatcher = new TrayUiCoordinator();
        using var context = new ApplicationContext();
        using var menu = new ContextMenuStrip();
        using var tray = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "RestôPDV — Impressora de teste",
            ContextMenuStrip = menu
        };
        menu.Items.Add("Impressora de teste ativa").Enabled = false;
        menu.Items.Add("Abrir pasta dos comprovantes", null, (_, _) =>
        {
            using var explorer = Process.Start(new ProcessStartInfo(output) { UseShellExecute = true });
        });
        menu.Items.Add("Sair", null, (_, _) => context.ExitThread());
        var printer = new SimulatedPrinter(output);
        var flow = new LocalBrowserConnection(new TestSessionStore(), printer, printer, (origin, request, ct) =>
        {
            var approved = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            dispatcher.Post(() =>
            {
                if (ct.IsCancellationRequested) return;
                tray.ShowBalloonTip(3500, "Autorizar impressão de teste", "Confirme a conexão na janela do RestôPDV.", ToolTipIcon.Info);
                var result = MessageBox.Show(
                    $"Permitir que o App local de {request.Restaurante} envie documentos à impressora de teste? A saída será gravada em PNG.",
                    "RestôPDV — Autorizar simulação", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                approved.TrySetResult(result == DialogResult.Yes ? SimulatedPrinter.Name : null);
            });
            return approved.Task.WaitAsync(ct);
        });
        var server = LocalBrowserServer.Create(flow, restrictOrigin: IsLocalTestOrigin);
        try
        {
            // O loop de mensagens ainda não está ativo. O host não deve capturar o contexto WinForms.
            Task.Run(() => server.StartAsync()).GetAwaiter().GetResult();
            tray.Visible = true;
            tray.ShowBalloonTip(5000, "Impressora de teste ativa", "Conecte o Print Agent pelo App local. Consulte os comprovantes pelo ícone da bandeja.", ToolTipIcon.Info);
            Application.Run(context);
        }
        finally
        {
            tray.Visible = false;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            Task.Run(async () =>
            {
                try { await server.StopAsync(deadline.Token); }
                finally { await server.DisposeAsync(); }
            }).GetAwaiter().GetResult();
        }
    }

    private sealed class TestSessionStore : ILocalBrowserStore
    {
        private LocalBrowserState _state = new();
        public LocalBrowserState Load() => Copy(_state);
        public void Save(LocalBrowserState state) => _state = Copy(state);

        private static LocalBrowserState Copy(LocalBrowserState state) =>
            System.Text.Json.JsonSerializer.Deserialize<LocalBrowserState>(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(state))!;
    }
}
