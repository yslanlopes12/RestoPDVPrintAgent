using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;
using Restopdv.PrintAgent.Infrastructure.Printing;
using Restopdv.PrintAgent.UI;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Control.CheckForIllegalCrossThreadCalls = true;
        if (args.Contains("--validar-fila-pos80-integrada"))
            return ValidatePos80TestQueue(true);
        if (args.Contains("--validar-fila-pos80-de-teste"))
            return ValidatePos80TestQueue(false);
        if (args is ["--visualizar-raster-pos80", var capture, var imagePath])
        {
            using var image = Pos80Capture.Render(File.ReadAllBytes(capture));
            if (image == null) return 1;
            image.Save(imagePath, System.Drawing.Imaging.ImageFormat.Png);
            Console.WriteLine($"Raster POS-80 renderizado em {image.Width} × {image.Height}.");
            return 0;
        }
        if (args.Contains("--reproduzir") || args.Contains("--visual"))
            return Visual(args.Contains("--reproduzir"), Array.IndexOf(args, "--settings") is var i && i >= 0 && i + 1 < args.Length ? args[i + 1] : null);
        int resultado = 1;
        using var executor = new Form { ShowInTaskbar = false, Opacity = 0, Width = 1, Height = 1 };
        executor.Shown += async (_, _) => { try { resultado = await AgentTests.Run(); } catch (Exception ex) { Console.WriteLine(ex); } finally { executor.Close(); } };
        Application.Run(executor);
        return resultado;
    }

    private static int ValidatePos80TestQueue(bool integrated)
    {
        const string queue = "RestôPDV - POS-80 de teste";
        var discovery = new WindowsPrinterDiscovery(new MemoryLog());
        if (discovery.RefreshPrinter(queue) is not { IsValid: true, IsVirtual: false, DriverName: "POS-80 11.3.0.1" })
        {
            Console.Error.WriteLine("Fila POS-80 de teste indisponível ou incompatível.");
            return 1;
        }

        using var receiver = integrated ? new Pos80Capture() : null;
        var capture = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = receiver?.ReceiveAsync((bytes, bitmap) =>
        {
            using (bitmap)
            {
                if (bitmap == null) capture.TrySetException(new InvalidDataException("O driver não enviou raster compatível."));
                else capture.TrySetResult(bytes);
            }
            return Task.CompletedTask;
        }, () => capture.TrySetException(new IOException("A captura integrada foi interrompida.")));
        var transport = new WindowsGraphicsPrinterTransport();
        var lines = new[] { new ProductionLine("RESTOPDV - TESTE WINDOWS", true), new ProductionLine("Comprovante fictício") };
        var result = transport.PrintLocalAsync(queue, lines, 80, CancellationToken.None).GetAwaiter().GetResult();
        Console.WriteLine(result.Success ? "Fila descoberta; envio aceito pelo spooler." : result.Error);
        if (!result.Success) return 1;
        if (receiver != null)
        {
            var received = capture.Task.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
            Console.WriteLine($"Receptor integrado recebeu e renderizou {received:N0} bytes do driver.");
        }
        return 0;
    }

    private static int Visual(bool original, string? configPath)
    {
        // Lê uma cópia; nunca usa o serviço que salva configurações do operador.
        var caminho = configPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Restopdv.PrintAgent", "settings.json");
        var configuracao = new MemoryConfiguration();
        if (File.Exists(caminho)) configuracao.Settings = JsonSerializer.Deserialize<AgentSettings>(File.ReadAllText(caminho), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var logs = new MemoryLog();
        using var janela = new SettingsForm(configuracao, new WindowsPrinterDiscovery(logs), new FakeTransport(), new FakeAutoStart(), logs);
        janela.Text += original ? " [Reprodução isolada]" : " [Homologação isolada]";
        using var relatorio = new System.Windows.Forms.Timer { Interval = 4000 };
        relatorio.Tick += (_, _) =>
        {
            relatorio.Stop();
            var listas = Descendants(janela).OfType<ListView>().Select(l => new { l.Name, Itens = l.Items.Count, l.ClientSize, Linhas = l.Items.Cast<ListViewItem>().Select(i => i.SubItems.Cast<ListViewItem.ListViewSubItem>().Select(s => s.Text).ToArray()).ToArray() }).ToList();
            Console.WriteLine(JsonSerializer.Serialize(new { Listas = listas, Configuradas = configuracao.Settings.Printers.Count, Erros = logs.Entries.Where(e => e.Level >= LogLevel.Error).Select(e => new { e.Message, e.Exception }) }));
            var evidence = Path.Combine(Environment.CurrentDirectory, "scratch", "evidencias", "print-agent-20261120", "janelas-reais");
            Directory.CreateDirectory(evidence);
            using (var image = new Bitmap(janela.Width, janela.Height)) { janela.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size)); image.Save(Path.Combine(evidence, "impressoras-reais.png")); }
            var scroll = Descendants(janela).OfType<Panel>().SingleOrDefault(p => p.Name == "scrollContent");
            if (scroll != null) { scroll.AutoScrollPosition = new Point(0, scroll.VerticalScroll.Maximum); janela.Update(); }
            using (var image = new Bitmap(janela.Width, janela.Height)) { janela.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size)); image.Save(Path.Combine(evidence, "configuracoes-e-logs.png")); }
        };
        using var sair = new System.Windows.Forms.Timer { Interval = 90000 };
        sair.Tick += (_, _) => { sair.Stop(); janela.Dispose(); Application.ExitThread(); };
        janela.Shown += (_, _) => { relatorio.Start(); sair.Start(); };
        Application.Run(janela);
        return 0;
    }

    internal static IEnumerable<Control> Descendants(Control raiz)
    {
        foreach (Control filho in raiz.Controls)
        {
            yield return filho;
            foreach (var descendente in Descendants(filho)) yield return descendente;
        }
    }
}

internal sealed class MemoryConfiguration : IConfigurationService
{
    public AgentSettings Settings { get; set; } = new();
    public string ConfigPath => "ensaio-em-memoria";
    public int Saves { get; private set; }
    public int Loads;
    public int DelayMs;
    public bool FailSave;
    public Exception? LoadFailure;
    public AgentSettings Load() { Loads++; if (DelayMs > 0) Thread.Sleep(DelayMs); if (LoadFailure != null) throw LoadFailure; return JsonSerializer.Deserialize<AgentSettings>(JsonSerializer.Serialize(Settings))!; }
    public void Save(AgentSettings settings) { if (FailSave) throw new IOException("Disco indisponível no ensaio"); Settings = JsonSerializer.Deserialize<AgentSettings>(JsonSerializer.Serialize(settings))!; Saves++; }
}
internal sealed class MemoryLog : ILogService
{
    public List<LogEntry> Entries { get; } = new();
    public string LogFilePath => "ensaio-em-memoria.log";
    public void Log(LogLevel level, string message, Exception? exception = null) { lock (Entries) Entries.Add(new() { Level = level, Message = message, Exception = exception?.ToString(), Timestamp = DateTime.Now }); }
    public IReadOnlyList<LogEntry> GetRecentLogs(int count = 100) { lock (Entries) return Entries.TakeLast(count).Reverse().ToArray(); }
    public void CleanupOldLogs(int retentionDays, int maxSizeMB) { }
}
internal sealed class FakeAutoStart : IAutoStartService
{
    public bool Enabled;
    public int Writes;
    public string RegisteredPath => "ensaio-sem-registro";
    public bool IsEnabled() => Enabled;
    public bool IsRegistered() => Enabled;
    public void SetEnabled(bool enabled) { Enabled = enabled; Writes++; }
}
internal sealed class FakeTransport : IPrinterTransport
{
    public List<string> Requests = new();
    public TaskCompletionSource<PrintResult>? Pending;
    public bool Fail;
    public bool IsReady(string name) => true;
    public PrinterInfo? GetPrinterInfo(string name) => null;
    public Task<PrintResult> PrintTestPageAsync(string name, CancellationToken cancellationToken = default) { Requests.Add(name); return Pending?.Task ?? (Fail ? Task.FromException<PrintResult>(new IOException("Erro serializado do ensaio")) : Task.FromResult(PrintResult.Ok("TESTE-SIMULADO", 0))); }
}
