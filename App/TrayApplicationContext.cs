using System.Drawing;
using System.Windows.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;
using Restopdv.PrintAgent.Infrastructure.Api;
using Restopdv.PrintAgent.Infrastructure.Configuration;
using Restopdv.PrintAgent.Infrastructure.Printing;

namespace Restopdv.PrintAgent.App;

/// <summary>
/// Contexto da aplicação para System Tray
/// </summary>
public class TrayApplicationContext : ApplicationContext
{
    private readonly ILogger<TrayApplicationContext> _logger;
    private readonly IServiceProvider _services;
    private readonly PrintQueueWorker _worker;
    private readonly ConfigurationService _configService;
    private readonly IRestopdvApiClient _apiClient;
    private readonly WindowsGraphicsPrinterTransport _printerTransport;
    private readonly WindowsPrinterDiscovery _printerDiscovery;

    private NotifyIcon? _notifyIcon;
    private ToolStripMenuItem? _statusItem;
    private ToolStripMenuItem? _printerItem;
    private ToolStripMenuItem? _stationItem;

    public TrayApplicationContext(
        ILogger<TrayApplicationContext> logger,
        IServiceProvider services,
        PrintQueueWorker worker,
        ConfigurationService configService,
        IRestopdvApiClient apiClient,
        WindowsGraphicsPrinterTransport printerTransport,
        WindowsPrinterDiscovery printerDiscovery)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _worker = worker ?? throw new ArgumentNullException(nameof(worker));
        _configService = configService ?? throw new ArgumentNullException(nameof(configService));
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _printerTransport = printerTransport ?? throw new ArgumentNullException(nameof(printerTransport));
        _printerDiscovery = printerDiscovery ?? throw new ArgumentNullException(nameof(printerDiscovery));

        InitializeTrayIcon();
        UpdateStatus("Iniciando...", false);
    }

    private void InitializeTrayIcon()
    {
        _notifyIcon = new NotifyIcon
        {
            Icon = CreateTrayIcon(Color.FromArgb(0x5B, 0x2A, 0x86)), // Roxo-açaí
            Text = "RestôPDV Print Agent",
            Visible = true,
            ContextMenuStrip = CreateContextMenu()
        };

        _notifyIcon.DoubleClick += (s, e) => ShowSettings();
    }

    private Icon CreateTrayIcon(Color color)
    {
        var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent);
            using var brush = new SolidBrush(color);
            using var font = new Font("Segoe UI", 18f, FontStyle.Bold);
            g.DrawString("R", font, brush, 4, 2);
        }
        return Icon.FromHandle(bitmap.GetHicon());
    }

    private ContextMenuStrip CreateContextMenu()
    {
        var menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            Font = new Font("Segoe UI", 9f)
        };

        // Status
        _statusItem = new ToolStripMenuItem("Status: Iniciando...") { Enabled = false };
        menu.Items.Add(_statusItem);

        // Impressora
        _printerItem = new ToolStripMenuItem("Impressora: Não configurada");
        menu.Items.Add(_printerItem);

        menu.Items.Add(new ToolStripSeparator());

        // Selecionar impressora
        var selectPrinterItem = new ToolStripMenuItem("Selecionar Impressora");
        selectPrinterItem.Click += async (s, e) => await SelectPrinterAsync();
        menu.Items.Add(selectPrinterItem);

        // Imprimir teste
        var testPrintItem = new ToolStripMenuItem("Imprimir Página de Teste");
        testPrintItem.Click += async (s, e) => await PrintTestPageAsync();
        menu.Items.Add(testPrintItem);

        menu.Items.Add(new ToolStripSeparator());

        // Configurações
        var settingsItem = new ToolStripMenuItem("Configurações");
        settingsItem.Click += (s, e) => ShowSettings();
        menu.Items.Add(settingsItem);

        // Diagnóstico
        var diagnosticsItem = new ToolStripMenuItem("Diagnóstico");
        diagnosticsItem.Click += (s, e) => ShowDiagnostics();
        menu.Items.Add(diagnosticsItem);

        menu.Items.Add(new ToolStripSeparator());

        // Iniciar com Windows
        var autoStartItem = new ToolStripMenuItem("Iniciar com Windows")
        {
            Checked = _configService.Settings.AutoStart,
            CheckOnClick = true
        };
        autoStartItem.CheckStateChanged += (s, e) =>
        {
            _configService.UpdateSettings(s => s.AutoStart = autoStartItem.Checked);
            SetAutoStart(autoStartItem.Checked);
        };
        menu.Items.Add(autoStartItem);

        menu.Items.Add(new ToolStripSeparator());

        // Sair
        var exitItem = new ToolStripMenuItem("Sair");
        exitItem.Click += (s, e) => ExitThread();
        menu.Items.Add(exitItem);

        return menu;
    }

    private async Task SelectPrinterAsync()
    {
        var printers = _printerDiscovery.GetInstalledPrinters();
        if (printers.Count == 0)
        {
            MessageBox.Show("Nenhuma impressora instalada encontrada.", "RestôPDV Print Agent", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var form = new Form
        {
            Text = "Selecionar Impressora",
            Size = new Size(500, 400),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false
        };

        var listBox = new ListBox
        {
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 10f),
            DisplayMember = "Name"
        };

        foreach (var printer in printers)
        {
            var display = printer.Name;
            if (printer.IsDefault) display += " (Padrão)";
            if (printer.IsNetwork) display += " [Rede]";
            listBox.Items.Add(new PrinterListItem(printer, display));
        }

        // Seleciona a atual
        if (!string.IsNullOrEmpty(_configService.Settings.PrinterName))
        {
            for (int i = 0; i < listBox.Items.Count; i++)
            {
                if (listBox.Items[i] is PrinterListItem item && item.Printer.Name == _configService.Settings.PrinterName)
                {
                    listBox.SelectedIndex = i;
                    break;
                }
            }
        }

        var btnOk = new Button { Text = "OK", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom, Height = 40 };
        btnOk.Click += (s, e) =>
        {
            if (listBox.SelectedItem is PrinterListItem selected)
            {
                _configService.SetPrinterName(selected.Printer.Name);
                _worker.SetPrinter(selected.Printer.Name);
                _printerItem.Text = $"Impressora: {selected.Printer.Name}";
                UpdateStatus($"Impressora: {selected.Printer.Name}", _printerTransport.IsReady());
            }
            form.Close();
        };

        var panel = new Panel { Dock = DockStyle.Bottom, Height = 50 };
        panel.Controls.Add(btnOk);
        form.Controls.Add(listBox);
        form.Controls.Add(panel);

        form.ShowDialog();
    }

    private async Task PrintTestPageAsync()
    {
        if (string.IsNullOrEmpty(_configService.Settings.PrinterName))
        {
            MessageBox.Show("Nenhuma impressora selecionada.", "RestôPDV Print Agent", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!_printerTransport.IsReady())
        {
            MessageBox.Show("Impressora não está pronta.", "RestôPDV Print Agent", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        UpdateStatus("Imprimindo teste...", false);

        try
        {
            var result = await _printerTransport.PrintTestPageAsync();
            if (result.Success)
            {
                UpdateStatus("Teste enviado com sucesso", true);
                MessageBox.Show("Página de teste enviada para a impressora.", "RestôPDV Print Agent", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                UpdateStatus("Falha no teste", false);
                MessageBox.Show($"Falha na impressão: {result.ErrorMessage}", "RestôPDV Print Agent", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erro no teste de impressão");
            MessageBox.Show($"Erro: {ex.Message}", "RestôPDV Print Agent", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ShowSettings()
    {
        using var form = new SettingsForm(_configService, _printerDiscovery, _apiClient, _worker);
        form.ShowDialog();
        UpdateStatusFromConfig();
    }

    private void ShowDiagnostics()
    {
        using var form = new DiagnosticsForm(_configService, _printerDiscovery, _apiClient, _worker, _printerTransport);
        form.ShowDialog();
    }

    private void UpdateStatus(string text, bool connected)
    {
        if (_statusItem != null)
            _statusItem.Text = $"Status: {text}";

        if (_notifyIcon != null)
            _notifyIcon.Text = $"RestôPDV Print Agent - {text}";

        // Atualiza cor do ícone baseado no status
        if (_notifyIcon != null)
        {
            var color = connected ? Color.FromArgb(0x16, 0xA3, 0x4A) : Color.FromArgb(0xD9, 0x2D, 0x20);
            _notifyIcon.Icon = CreateTrayIcon(color);
        }
    }

    private void UpdateStatusFromConfig()
    {
        var settings = _configService.Settings;
        _printerItem.Text = string.IsNullOrEmpty(settings.PrinterName) ? "Impressora: Não configurada" : $"Impressora: {settings.PrinterName}";
        _stationItem.Text = string.IsNullOrEmpty(settings.StationId) ? "Estação: Não vinculada" : $"Estação: {settings.StationId[..8]}...";
        
        var connected = !string.IsNullOrEmpty(settings.PrinterName) && _printerTransport.IsReady();
        UpdateStatus(connected ? "Conectado" : "Desconectado", connected);
    }

    private void SetAutoStart(bool enable)
    {
        try
        {
            var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            var appPath = Application.ExecutablePath;

            if (enable)
            {
                key?.SetValue("RestopdvPrintAgent", $"\"{appPath}\" --minimized");
            }
            else
            {
                key?.DeleteValue("RestopdvPrintAgent", false);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erro ao configurar inicialização automática");
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _notifyIcon?.Visible = false;
            _notifyIcon?.Dispose();
            _notifyIcon = null;
        }
        base.Dispose(disposing);
    }

    private class PrinterListItem
    {
        public PrinterInfo Printer { get; }
        public string Display { get; }

        public PrinterListItem(PrinterInfo printer, string display)
        {
            Printer = printer;
            Display = display;
        }

        public override string ToString() => Display;
    }
}