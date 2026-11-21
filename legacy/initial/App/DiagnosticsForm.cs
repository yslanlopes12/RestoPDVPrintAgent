using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;
using Restopdv.PrintAgent.Infrastructure.Api;
using Restopdv.PrintAgent.Infrastructure.Configuration;
using Restopdv.PrintAgent.Infrastructure.Printing;

namespace Restopdv.PrintAgent.App;

/// <summary>
/// Formulário de diagnóstico
/// </summary>
public class DiagnosticsForm : Form
{
    private readonly ConfigurationService _configService;
    private readonly WindowsPrinterDiscovery _printerDiscovery;
    private readonly IRestopdvApiClient _apiClient;
    private readonly PrintQueueWorker _worker;
    private readonly WindowsGraphicsPrinterTransport _printerTransport;

    private TextBox _txtLog = null!;
    private Button _btnRefresh = null!;
    private Button _btnTestPrint = null!;
    private Button _btnCopyLog = null!;
    private Label _lblVersion = null!;
    private Label _lblOS = null!;
    private Label _lblPrinter = null!;
    private Label _lblApi = null!;
    private Label _lblMemory = null!;

    public DiagnosticsForm(
        ConfigurationService configService,
        WindowsPrinterDiscovery printerDiscovery,
        IRestopdvApiClient apiClient,
        PrintQueueWorker worker,
        WindowsGraphicsPrinterTransport printerTransport)
    {
        _configService = configService ?? throw new ArgumentNullException(nameof(configService));
        _printerDiscovery = printerDiscovery ?? throw new ArgumentNullException(nameof(printerDiscovery));
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _worker = worker ?? throw new ArgumentNullException(nameof(worker));
        _printerTransport = printerTransport ?? throw new ArgumentNullException(nameof(printerTransport));

        InitializeComponent();
        LoadDiagnostics();
    }

    private void InitializeComponent()
    {
        Text = "Diagnóstico - RestôPDV Print Agent";
        Size = new Size(700, 550);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        Font = new Font("Segoe UI", 9f);
        BackColor = Color.White;

        var mainPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(20),
            ColumnCount = 2,
            RowCount = 10,
            AutoSize = true
        };
        mainPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
        mainPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        Controls.Add(mainPanel);

        // Informações do sistema
        int row = 0;
        AddInfoRow(mainPanel, "Versão:", _lblVersion = new Label { AutoSize = true }, row++);
        AddInfoRow(mainPanel, "Sistema Operacional:", _lblOS = new Label { AutoSize = true }, row++);
        AddInfoRow(mainPanel, ".NET Runtime:", new Label { Text = $"{Environment.Version}", AutoSize = true }, row++);
        AddInfoRow(mainPanel, "Impressora:", _lblPrinter = new Label { AutoSize = true }, row++);
        AddInfoRow(mainPanel, "API Base URL:", _lblApi = new Label { AutoSize = true }, row++);
        AddInfoRow(mainPanel, "Memória (aprox):", _lblMemory = new Label { AutoSize = true }, row++);

        mainPanel.Controls.Add(new Label { Text = "Logs Recentes:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, row++);
        
        _txtLog = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font("Consolas", 8.5f),
            BackColor = Color.FromArgb(0x1E, 0x1E, 0x1E),
            ForeColor = Color.FromArgb(0xD4, 0xD4, 0xD4)
        };
        mainPanel.Controls.Add(_txtLog, 1, row++);

        // Botões
        var btnPanel = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 10, 0, 0), Height = 50 };
        _btnRefresh = new Button { Text = "Atualizar", AutoSize = true };
        _btnRefresh.Click += (s, e) => LoadDiagnostics();
        _btnTestPrint = new Button { Text = "Teste de Impressão", AutoSize = true, BackColor = Color.FromArgb(0x5B, 0x2A, 0x86), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        _btnTestPrint.Click += async (s, e) => await TestPrintAsync();
        _btnCopyLog = new Button { Text = "Copiar Log", AutoSize = true };
        _btnCopyLog.Click += (s, e) => Clipboard.SetText(_txtLog.Text);
        var btnClose = new Button { Text = "Fechar", AutoSize = true };
        btnClose.Click += (s, e) => Close();

        btnPanel.Controls.Add(btnClose);
        btnPanel.Controls.Add(_btnCopyLog);
        btnPanel.Controls.Add(_btnTestPrint);
        btnPanel.Controls.Add(_btnRefresh);
        Controls.Add(btnPanel);

        mainPanel.SetRowSpan(_txtLog, 2);
    }

    private void AddInfoRow(TableLayoutPanel panel, string label, Control value, int row)
    {
        panel.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Font = new Font("Segoe UI", 9f, FontStyle.Bold) }, 0, row);
        value.Anchor = AnchorStyles.Left;
        panel.Controls.Add(value, 1, row);
    }

    private async void LoadDiagnostics()
    {
        try
        {
            var settings = _configService.Settings;

            _lblVersion.Text = GetAssemblyVersion();
            _lblOS.Text = $"{Environment.OSVersion} ({(Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit")})";
            _lblPrinter.Text = string.IsNullOrEmpty(settings.PrinterName) ? "Não configurada" : settings.PrinterName;
            _lblApi.Text = settings.ApiBaseUrl;
            _lblMemory.Text = $"{GC.GetTotalMemory(false) / 1024 / 1024:F1} MB";

            // Verifica API
            var apiOk = await _apiClient.CheckAvailabilityAsync();
            _lblApi.Text += apiOk ? " (Conectado)" : " (Indisponível)";

            // Verifica impressora
            var printerReady = _printerTransport.IsReady();
            _lblPrinter.Text += printerReady ? " (Pronta)" : " (Indisponível)";

            // Logs básicos
            Log($"[{DateTime.Now:HH:mm:ss}] Diagnóstico iniciado");
            Log($"[{DateTime.Now:HH:mm:ss}] Versão: {_lblVersion.Text}");
            Log($"[{DateTime.Now:HH:mm:ss}] OS: {_lblOS.Text}");
            Log($"[{DateTime.Now:HH:mm:ss}] Impressora: {_lblPrinter.Text}");
            Log($"[{DateTime.Now:HH:mm:ss}] API: {_lblApi.Text}");
            Log($"[{DateTime.Now:HH:mm:ss}] Memória: {_lblMemory.Text}");
            Log($"[{DateTime.Now:HH:mm:ss}] Impressora pronta: {printerReady}");
            Log($"[{DateTime.Now:HH:mm:ss}] API disponível: {apiOk}");
        }
        catch (Exception ex)
        {
            Log($"[{DateTime.Now:HH:mm:ss}] ERRO: {ex.Message}");
        }
    }

    private async Task TestPrintAsync()
    {
        _btnTestPrint.Enabled = false;
        _btnTestPrint.Text = "Imprimindo...";

        try
        {
            Log($"[{DateTime.Now:HH:mm:ss}] Iniciando teste de impressão...");
            var result = await _printerTransport.PrintTestPageAsync();
            
            if (result.Success)
            {
                Log($"[{DateTime.Now:HH:mm:ss}] ✓ Teste enviado com sucesso para {result.PrinterName}");
                MessageBox.Show("Página de teste enviada com sucesso!", "Sucesso", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                Log($"[{DateTime.Now:HH:mm:ss}] ✗ Falha no teste: {result.ErrorMessage}");
                MessageBox.Show($"Falha na impressão: {result.ErrorMessage}", "Erro", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        catch (Exception ex)
        {
            Log($"[{DateTime.Now:HH:mm:ss}] ✗ Erro no teste: {ex.Message}");
            MessageBox.Show($"Erro: {ex.Message}", "Erro", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _btnTestPrint.Enabled = true;
            _btnTestPrint.Text = "Teste de Impressão";
        }
    }

    private void Log(string message)
    {
        if (_txtLog.InvokeRequired)
        {
            _txtLog.Invoke(new Action<string>(Log), message);
            return;
        }

        _txtLog.AppendText(message + Environment.NewLine);
        _txtLog.SelectionStart = _txtLog.Text.Length;
        _txtLog.ScrollToCaret();
    }

    private static string GetAssemblyVersion()
    {
        var assembly = System.Reflection.Assembly.GetExecutingAssembly();
        var version = assembly.GetName().Version;
        return version?.ToString() ?? "1.0.0";
    }
}