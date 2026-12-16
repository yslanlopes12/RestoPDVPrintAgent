using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Extensions.Logging;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;
using Restopdv.PrintAgent.Infrastructure.Printing;

namespace Restopdv.PrintAgent.UI;

/// <summary>
/// Janela de diagnóstico
/// </summary>
public class DiagnosticsForm : Form
{
    private readonly IConfigurationService _configService;
    private readonly IPrinterDiscovery _printerDiscovery;
    private readonly IPrinterTransport _printerTransport;
    private readonly IAutoStartService _autoStartService;
    private readonly ILogService _logService;

    private TextBox _txtDetails = null!;
    private Button _btnCopy = null!;
    private Button _btnRefresh = null!;
    private Button _btnTestPrint = null!;
    private Button _btnClose = null!;

    public DiagnosticsForm(
        IConfigurationService configService,
        IPrinterDiscovery printerDiscovery,
        IPrinterTransport printerTransport,
        IAutoStartService autoStartService,
        ILogService logService)
    {
        _configService = configService;
        _printerDiscovery = printerDiscovery;
        _printerTransport = printerTransport;
        _autoStartService = autoStartService;
        _logService = logService;

        InitializeComponent();
        Shown += (_, _) => LoadDiagnostics();
    }

    private void InitializeComponent()
    {
        Text = "RestôPDV Print Agent — Diagnóstico";
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(640, 465);
        MinimumSize = new Size(420, 350);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false;
        MinimizeBox = false;
        Font = new Font("Segoe UI", 9f);
        BackColor = Color.White;

        var mainLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(20),
            ColumnCount = 1,
            RowCount = 3
        };
        mainLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        mainLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        mainLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 152));
        mainLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(mainLayout);

        // Header
        var header = new Label
        {
            Text = "Informações de Diagnóstico",
            Font = new Font("Segoe UI", 14f, FontStyle.Bold),
            ForeColor = Color.FromArgb(0x72, 0x12, 0x76),
            AutoSize = true,
            Dock = DockStyle.Fill,
            Margin = new Padding(3, 3, 3, 12)
        };
        mainLayout.Controls.Add(header, 0, 0);

        // Detalhes
        _txtDetails = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font("Consolas", 9f),
            BackColor = Color.FromArgb(0xFA, 0xFA, 0xFA),
            ForeColor = Color.FromArgb(0x33, 0x33, 0x33)
        };
        mainLayout.Controls.Add(_txtDetails, 0, 1);

        // Botões
        var btnPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 3,
            Padding = new Padding(0, 8, 0, 0)
        };
        btnPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        btnPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        for (var row = 0; row < 3; row++) btnPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / 3));
        _btnClose = ActionButton("Fechar", "closeDiagnostics");
        _btnClose.Click += (_, _) => Close();
        _btnTestPrint = ActionButton("Imprimir teste", "printDiagnostics");
        _btnTestPrint.Click += async (_, _) => await TestSelectedPrinterAsync();
        _btnCopy = ActionButton("Copiar tudo", "copyDiagnostics");
        _btnCopy.Click += (_, _) => CopyToClipboard();
        _btnRefresh = ActionButton("Atualizar dados", "refreshDiagnostics");
        _btnRefresh.Click += (_, _) => LoadDiagnostics();
        var previewButton = ActionButton("Prévia de impressão", "printPreview");
        previewButton.FlatStyle = FlatStyle.Flat;
        previewButton.BackColor = Color.FromArgb(0x72, 0x12, 0x76);
        previewButton.ForeColor = Color.White;
        previewButton.Click += (_, _) =>
        {
            using var preview = new PrintPreviewForm();
            preview.ShowDialog(this);
        };
        btnPanel.Controls.Add(previewButton, 0, 0);
        btnPanel.Controls.Add(_btnTestPrint, 1, 0);
        btnPanel.Controls.Add(_btnRefresh, 0, 1);
        btnPanel.Controls.Add(_btnCopy, 1, 1);
        var pos80 = ActionButton("POS-80 de teste", "pos80Test");
        pos80.Click += (_, _) =>
        {
            using var simulation = new Pos80TestForm();
            simulation.ShowDialog(this);
        };
        btnPanel.Controls.Add(pos80, 0, 2);
        btnPanel.Controls.Add(_btnClose, 1, 2);
        CancelButton = _btnClose;
        mainLayout.Controls.Add(btnPanel, 0, 2);
    }

    private static Button ActionButton(string text, string name) => new()
    {
        Text = text,
        Name = name,
        Dock = DockStyle.Fill,
        Margin = new Padding(3, 4, 3, 4)
    };

    private async void LoadDiagnostics()
    {
        _btnRefresh.Enabled = false;
        _btnRefresh.Text = "Atualizando...";

        try
        {
            var details = await Task.Run(() =>
            {
                var settings = _configService.Load();
                var installed = _printerDiscovery.GetInstalledPrinters();
                var selected = settings.Printers.FirstOrDefault(p => p.Id == settings.SelectedPrinterId);
                var process = Process.GetCurrentProcess();

                var sb = new System.Text.StringBuilder();
                sb.AppendLine("=== RestôPDV Print Agent — Diagnóstico ===");
                sb.AppendLine($"Gerado em: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                sb.AppendLine();

                sb.AppendLine("--- Versão ---");
                sb.AppendLine($"Agente: {GetVersion()}");
                sb.AppendLine($"Runtime: {Environment.Version}");
                sb.AppendLine($"OS: {Environment.OSVersion} ({(Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit")})");
                sb.AppendLine();

                sb.AppendLine("--- Execução ---");
                sb.AppendLine($"PID: {process.Id}");
                sb.AppendLine($"Caminho: {Environment.ProcessPath ?? Application.ExecutablePath}");
                sb.AppendLine($"Diretório: {AppContext.BaseDirectory}");
                sb.AppendLine($"Memória: {process.WorkingSet64 / 1024 / 1024:F1} MB");
                sb.AppendLine($"Threads: {process.Threads.Count}");
                sb.AppendLine($"Tempo CPU: {process.TotalProcessorTime}");
                sb.AppendLine();

                sb.AppendLine("--- Configuração ---");
                sb.AppendLine($"Arquivo: {_configService.ConfigPath}");
                sb.AppendLine($"Auto-start: {(_autoStartService.IsEnabled() ? "Habilitado" : "Desabilitado")}");
                sb.AppendLine($"Auto-start registrado: {(_autoStartService.IsRegistered() ? "Sim" : "Não")}");
                sb.AppendLine($"Caminho registrado: {_autoStartService.RegisteredPath}");
                sb.AppendLine($"Log: {_logService.LogFilePath}");
                sb.AppendLine($"Retenção logs: {settings.LogRetentionDays} dias, máx {settings.MaxLogSizeMB} MB");
                sb.AppendLine();

                sb.AppendLine("--- Impressoras Instaladas ---");
                foreach (var p in installed)
                {
                    sb.AppendLine($"- {p.Name}{(p.IsDefault ? " (Padrão Windows)" : "")}");
                    sb.AppendLine($"    Válida: {p.IsValid}");
                    sb.AppendLine($"    Papel: {p.PaperSize}");
                    sb.AppendLine($"    DPI: {p.DpiX}x{p.DpiY}");
                    sb.AppendLine($"    Tamanhos: {string.Join(", ", p.AvailablePaperSizes)}");
                }
                sb.AppendLine();

                sb.AppendLine("--- Impressoras Configuradas ---");
                foreach (var pcfg in settings.Printers.Where(p => p.Enabled))
                {
                    sb.AppendLine($"- {pcfg.DisplayName} ({pcfg.Name})");
                    sb.AppendLine($"    ID: {pcfg.Id}");
                    sb.AppendLine($"    Selecionada: {(pcfg.Id == settings.SelectedPrinterId ? "Sim" : "Não")}");
                    sb.AppendLine($"    Último teste: {(pcfg.LastTestPrint?.ToString("dd/MM/yyyy HH:mm") ?? "Nunca")}");
                    if (!string.IsNullOrEmpty(pcfg.LastError))
                        sb.AppendLine($"    Último erro: {pcfg.LastError}");
                }
                sb.AppendLine();

                if (selected != null)
                {
                    sb.AppendLine("--- Impressora Selecionada ---");
                    sb.AppendLine($"Nome: {selected.Name}");
                    sb.AppendLine($"ID: {selected.Id}");
                    var info = _printerTransport.GetPrinterInfo(selected.Name);
                    if (info != null)
                    {
                        sb.AppendLine($"Válida: {info.IsValid}");
                        sb.AppendLine($"Papel atual: {info.PaperSize}");
                        sb.AppendLine($"DPI: {info.DpiX}x{info.DpiY}");
                    }
                    sb.AppendLine();
                }

                sb.AppendLine("--- Logs Recentes ---");
                var logs = _logService.GetRecentLogs(20);
                foreach (var log in logs)
                {
                    sb.AppendLine($"[{log.Timestamp:yyyy-MM-dd HH:mm:ss}] [{log.Level}] {log.Message}");
                }

                return sb.ToString();
            });
            if (IsDisposed) return;
            _txtDetails.Text = details;
            _txtDetails.SelectionStart = 0;
            _txtDetails.ScrollToCaret();
        }
        catch (Exception ex)
        {
            if (!IsDisposed) _txtDetails.Text = $"Erro ao carregar diagnóstico: {ex.Message}";
        }
        finally
        {
            if (!IsDisposed)
            {
                _btnRefresh.Enabled = true;
                _btnRefresh.Text = "Atualizar dados";
            }
        }
    }

    private async Task TestSelectedPrinterAsync()
    {
        var settings = _configService.Load();
        var selected = settings.Printers.FirstOrDefault(p => p.Id == settings.SelectedPrinterId);
        if (selected == null)
        {
            MessageBox.Show("Nenhuma impressora selecionada nas configurações.", "Aviso", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _btnTestPrint.Enabled = false;
        _btnTestPrint.Text = "Imprimindo...";

        try
        {
            var result = await _printerTransport.PrintTestPageAsync(selected.Name);
            if (IsDisposed) return;

            if (result.Success)
            {
                _logService.Log(LogLevel.Information, $"Teste de diagnóstico impresso em {selected.Name} (Job: {result.JobId})");
                MessageBox.Show($"Teste enviado com sucesso!\nJob ID: {result.JobId}", "Sucesso", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                _logService.Log(LogLevel.Error, $"Falha no teste de diagnóstico em {selected.Name}: {result.Error}");
                MessageBox.Show($"Falha: {result.Error}", "Erro", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        catch (Exception ex)
        {
            _logService.Log(LogLevel.Error, "Exceção no teste de diagnóstico", ex);
            if (!IsDisposed) MessageBox.Show($"Erro: {ex.Message}", "Erro", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (!IsDisposed)
            {
                _btnTestPrint.Enabled = true;
                _btnTestPrint.Text = "Imprimir teste";
                if (_btnRefresh.Enabled) LoadDiagnostics();
            }
        }
    }

    private void CopyToClipboard()
    {
        try
        {
            Clipboard.SetText(_txtDetails.Text);
            MessageBox.Show("Informações copiadas para a área de transferência.", "OK", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch
        {
            MessageBox.Show("Falha ao copiar.", "Erro", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string GetVersion()
    {
        var asm = System.Reflection.Assembly.GetExecutingAssembly();
        var ver = asm.GetName().Version;
        return ver?.ToString() ?? "1.0.0";
    }
}
