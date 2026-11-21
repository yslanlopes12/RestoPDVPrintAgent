using System.Drawing;
using System.Windows.Forms;
using System.Text.Json;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;
using Restopdv.PrintAgent.Infrastructure.Api;
using Restopdv.PrintAgent.Infrastructure.Configuration;
using Restopdv.PrintAgent.Infrastructure.Printing;

namespace Restopdv.PrintAgent.App;

/// <summary>
/// Formulário de configurações
/// </summary>
public class SettingsForm : Form
{
    private readonly ConfigurationService _configService;
    private readonly WindowsPrinterDiscovery _printerDiscovery;
    private readonly IRestopdvApiClient _apiClient;
    private readonly PrintQueueWorker _worker;

    private TextBox _txtApiUrl = null!;
    private TextBox _txtStationId = null!;
    private ComboBox _cmbPrinter = null!;
    private NumericUpDown _numInterval = null!;
    private CheckBox _chkAutoStart = null!;
    private Button _btnLinkStation = null!;
    private Button _btnUnlinkStation = null!;
    private TextBox _txtPairingCode = null!;

    public SettingsForm(
        ConfigurationService configService,
        WindowsPrinterDiscovery printerDiscovery,
        IRestopdvApiClient apiClient,
        PrintQueueWorker worker)
    {
        _configService = configService ?? throw new ArgumentNullException(nameof(configService));
        _printerDiscovery = printerDiscovery ?? throw new ArgumentNullException(nameof(printerDiscovery));
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _worker = worker ?? throw new ArgumentNullException(nameof(worker));

        InitializeComponent();
        LoadSettings();
    }

    private void InitializeComponent()
    {
        Text = "Configurações - RestôPDV Print Agent";
        Size = new Size(550, 600);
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
            RowCount = 8,
            AutoSize = true
        };
        mainPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        mainPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        Controls.Add(mainPanel);

        // API URL
        mainPanel.Controls.Add(new Label { Text = "URL da API:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        _txtApiUrl = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = SystemColors.Control };
        mainPanel.Controls.Add(_txtApiUrl, 1, 0);

        // Station ID
        mainPanel.Controls.Add(new Label { Text = "ID da Estação:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
        _txtStationId = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = SystemColors.Control };
        mainPanel.Controls.Add(_txtStationId, 1, 1);

        var linkPanel = new FlowLayoutPanel { Dock = DockStyle.Fill };
        _btnLinkStation = new Button { Text = "Vincular Estação", AutoSize = true };
        _btnLinkStation.Click += BtnLinkStation_Click;
        _btnUnlinkStation = new Button { Text = "Desvincular", AutoSize = true };
        _btnUnlinkStation.Click += BtnUnlinkStation_Click;
        linkPanel.Controls.Add(_btnLinkStation);
        linkPanel.Controls.Add(_btnUnlinkStation);
        mainPanel.Controls.Add(new Label { Text = "Vínculo:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 2);
        mainPanel.Controls.Add(linkPanel, 1, 2);

        // Código de pareamento
        mainPanel.Controls.Add(new Label { Text = "Código de Pareamento:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 3);
        _txtPairingCode = new TextBox { Dock = DockStyle.Fill, PlaceholderText = "Cole o código aqui" };
        mainPanel.Controls.Add(_txtPairingCode, 1, 3);

        // Impressora
        mainPanel.Controls.Add(new Label { Text = "Impressora:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 4);
        _cmbPrinter = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
        _cmbPrinter.SelectedIndexChanged += CmbPrinter_SelectedIndexChanged;
        mainPanel.Controls.Add(_cmbPrinter, 1, 4);

        // Intervalo de polling
        mainPanel.Controls.Add(new Label { Text = "Intervalo (segundos):", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 5);
        _numInterval = new NumericUpDown { Dock = DockStyle.Fill, Minimum = 5, Maximum = 300, Value = 10 };
        mainPanel.Controls.Add(_numInterval, 1, 5);

        // Auto start
        mainPanel.Controls.Add(new Label { Text = "Iniciar com Windows:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 6);
        _chkAutoStart = new CheckBox { Text = "Sim", AutoSize = true };
        _chkAutoStart.CheckedChanged += ChkAutoStart_CheckedChanged;
        mainPanel.Controls.Add(_chkAutoStart, 1, 6);

        // Botões
        var btnPanel = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 20, 0, 0), Height = 60 };
        var btnSave = new Button { Text = "Salvar", AutoSize = true, BackColor = Color.FromArgb(0x5B, 0x2A, 0x86), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnSave.Click += BtnSave_Click;
        var btnCancel = new Button { Text = "Cancelar", AutoSize = true, FlatStyle = FlatStyle.Flat };
        btnCancel.Click += (s, e) => Close();
        btnPanel.Controls.Add(btnCancel);
        btnPanel.Controls.Add(btnSave);
        Controls.Add(btnPanel);

        LoadSettings();
    }

    private void LoadSettings()
    {
        var settings = _configService.Settings;
        _txtApiUrl.Text = settings.ApiBaseUrl;
        _txtStationId.Text = string.IsNullOrEmpty(settings.StationId) ? "(Não vinculada)" : settings.StationId;
        _numInterval.Value = settings.PollingIntervalSeconds;
        _chkAutoStart.Checked = settings.AutoStart;
    }

    private void LoadPrinters()
    {
        _cmbPrinter.Items.Clear();
        _cmbPrinter.Items.Add(new PrinterItem(null, "(Nenhuma)"));

        var printers = _printerDiscovery.GetInstalledPrinters();
        foreach (var printer in printers)
        {
            var display = printer.Name;
            if (printer.IsDefault) display += " (Padrão)";
            if (printer.IsNetwork) display += " [Rede]";
            _cmbPrinter.Items.Add(new PrinterItem(printer, display));
        }

        if (!string.IsNullOrEmpty(_configService.Settings.PrinterName))
        {
            for (int i = 0; i < _cmbPrinter.Items.Count; i++)
            {
                if (_cmbPrinter.Items[i] is PrinterItem item && item.Printer?.Name == _configService.Settings.PrinterName)
                {
                    _cmbPrinter.SelectedIndex = i;
                    break;
                }
            }
        }
        else
        {
            _cmbPrinter.SelectedIndex = 0;
        }
    }

    private void CmbPrinter_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_cmbPrinter.SelectedItem is PrinterItem item)
        {
            _configService.SetPrinterName(item.Printer?.Name ?? string.Empty);
            _worker.SetPrinter(item.Printer?.Name ?? string.Empty);
        }
    }

    private async void BtnLinkStation_Click(object? sender, EventArgs e)
    {
        var code = _txtPairingCode.Text.Trim();
        if (string.IsNullOrEmpty(code))
        {
            MessageBox.Show("Informe o código de pareamento.", "RestôPDV Print Agent", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            _btnLinkStation.Enabled = false;
            _btnLinkStation.Text = "Vinculando...";

            // Chama API para vincular estação
            var response = await _apiClient.PostAsync("/api/v1/estacoes/vincular", new { codigo = code });
            
            if (response.IsSuccessStatusCode)
            {
                var result = await response.Content.ReadFromJsonAsync<JsonElement>();
                var stationId = result.GetProperty("stationId").GetString();
                
                if (!string.IsNullOrEmpty(stationId))
                {
                    _configService.SetStationId(stationId);
                    _worker.SetStationId(Guid.Parse(stationId));
                    _txtStationId.Text = stationId;
                    MessageBox.Show("Estação vinculada com sucesso!", "RestôPDV Print Agent", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            else
            {
                var error = await response.Content.ReadAsStringAsync();
                MessageBox.Show($"Falha ao vincular: {error}", "Erro", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Erro: {ex.Message}", "Erro", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _btnLinkStation.Enabled = true;
            _btnLinkStation.Text = "Vincular Estação";
        }
    }

    private void BtnUnlinkStation_Click(object? sender, EventArgs e)
    {
        if (MessageBox.Show("Tem certeza que deseja desvincular esta estação?", "Confirmar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        _configService.SetStationId(string.Empty);
        _worker.SetStationId(Guid.Empty);
        _txtStationId.Text = "(Não vinculada)";
        MessageBox.Show("Estação desvinculada.", "RestôPDV Print Agent", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ChkAutoStart_CheckedChanged(object? sender, EventArgs e)
    {
        _configService.UpdateSettings(s => s.AutoStart = _chkAutoStart.Checked);
    }

    private void BtnSave_Click(object? sender, EventArgs e)
    {
        _configService.UpdateSettings(s =>
        {
            s.PollingIntervalSeconds = (int)_numInterval.Value;
            s.AutoStart = _chkAutoStart.Checked;
        });
        Close();
    }

    private class PrinterItem
    {
        public PrinterInfo? Printer { get; }
        public string Display { get; }

        public PrinterItem(PrinterInfo? printer, string display)
        {
            Printer = printer;
            Display = display;
        }

        public override string ToString() => Display;
    }
}