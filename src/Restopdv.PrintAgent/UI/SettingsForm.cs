using System.Text.Json;
using Microsoft.Extensions.Logging;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;

namespace Restopdv.PrintAgent.UI;

/// <summary>Configurações sem I/O no construtor; continuations de UI permanecem na STA.</summary>
public class SettingsForm : Form
{
    private static readonly Color Purple = Color.FromArgb(0x72, 0x12, 0x76);
    private static readonly Color Ink = Color.FromArgb(0x32, 0x2D, 0x36);
    private readonly IConfigurationService _configService;
    private readonly IPrinterDiscovery _printerDiscovery;
    private readonly IPrinterTransport _printerTransport;
    private readonly IAutoStartService _autoStartService;
    private readonly ILogService _logService;
    private readonly SemaphoreSlim _discoveryGate = new(1, 1);
    private readonly ListView _lvAvailable = NewList("availablePrinters", "Nome", "Estado", "Cadastro");
    private readonly ListView _lvConfigured = NewList("configuredPrinters", "Nome", "Estado", "Último teste");
    private readonly Label _lblAvailableStatus = NewLabel("Buscando impressoras...", "discoveryStatus");
    private readonly Label _lblStatus = NewLabel("Carregando configurações...", "agentStatus");
    private readonly Label _lblLastPrint = NewLabel("Nenhum teste registrado", "lastPrintStatus");
    private readonly Label _lblFeedback = NewLabel("", "feedback");
    private readonly Label _lblSelection = NewLabel("Selecione uma impressora configurada.", "selectionStatus");
    private readonly Button _btnRefresh = NewButton("Atualizar", "refreshPrinters");
    private readonly Button _btnAdd = NewButton("Adicionar selecionada", "addPrinter");
    private readonly Button _btnRemoveConfigured = NewButton("Remover", "removePrinter", false);
    private readonly Button _btnSetPrimaryConfigured = NewButton("Definir principal", "setPrimary");
    private readonly Button _btnTestPrint = NewButton("Imprimir teste", "testPrint");
    private readonly CheckBox _chkAutoStart = new() { Text = "Iniciar com o Windows", AutoSize = true, Name = "autoStart", Margin = new Padding(0, 6, 0, 6) };
    private readonly TextBox _txtLogs = new() { Name = "recentLogs", Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.FromArgb(248, 248, 251), ForeColor = Ink, Font = new Font("Consolas", 8.5f) };
    private Panel _scroll = null!;
    private TableLayoutPanel _body = null!;
    private AgentSettings _settings = new();
    private IReadOnlyList<PrinterInfo> _installed = Array.Empty<PrinterInfo>();
    private CancellationTokenSource? _loadCancellation;
    private int _loadVersion;
    private bool _shown, _loading, _busy, _settingsLoaded, _discoveryComplete, _discoveryFailed, _rendering;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<PrinterConfig, bool>? ConfirmRemoval { get; set; }

    public SettingsForm(IConfigurationService configService, IPrinterDiscovery printerDiscovery,
        IPrinterTransport printerTransport, IAutoStartService autoStartService, ILogService logService, IAgentRuntime? agent = null)
    {
        _configService = configService; _printerDiscovery = printerDiscovery; _printerTransport = printerTransport;
        _autoStartService = autoStartService; _logService = logService;
        _logService.Log(LogLevel.Debug, "SettingsForm: inicialização iniciada");
        InitializeComponent();
        _logService.Log(LogLevel.Debug, "SettingsForm: InitializeComponent concluído");
        UpdateActionButtons();
        // O runtime opcional é preservado no contrato do formulário, sem expor sua configuração técnica ao cliente.
    }

    private void InitializeComponent()
    {
        SuspendLayout();
        Text = "RestôPDV Print Agent — Configurações";
        AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10f); ForeColor = Ink; BackColor = Color.White;
        ClientSize = new Size(920, 830); MinimumSize = new Size(640, 480);
        StartPosition = FormStartPosition.CenterScreen;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
        var footer = new FlowLayoutPanel { Name = "footer", Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(16, 8, 16, 12), BackColor = Color.White };
        var close = NewButton("Fechar", "closeSettings"); close.Click += (_, _) => Hide();
        var diagnostics = NewButton("Diagnóstico", "diagnostics", false);
        diagnostics.Click += (_, _) => { using var form = new DiagnosticsForm(_configService, _printerDiscovery, _printerTransport, _autoStartService, _logService); form.ShowDialog(this); };
        footer.Controls.Add(close); footer.Controls.Add(diagnostics);
        _scroll = new Panel { Name = "scrollContent", Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(18) };
        _body = new TableLayoutPanel { Name = "contentLayout", Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Margin = Padding.Empty };
        _body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var header = Stack();
        var title = NewLabel("RestôPDV Print Agent", "title"); title.Font = new Font("Segoe UI", 18f, FontStyle.Bold); title.ForeColor = Purple;
        header.Controls.Add(title); header.Controls.Add(NewLabel("Configurações de impressão silenciosa", "subtitle"));
        header.Controls.Add(NewLabel("Conexão e autorização do navegador são feitas em Impressoras no App.", "browserConnectionHint"));
        AddSection(header);
        var availableHeader = Stack();
        availableHeader.Controls.Add(SectionTitle("Impressoras disponíveis no Windows"));
        var refreshBar = Toolbar(); refreshBar.Controls.Add(_btnRefresh); refreshBar.Controls.Add(_lblAvailableStatus); availableHeader.Controls.Add(refreshBar);
        var availableActions = Toolbar(); availableActions.Controls.Add(_btnAdd);
        AddSection(ListSection(availableHeader, _lvAvailable, availableActions));
        var configuredHeader = Stack(); configuredHeader.Controls.Add(SectionTitle("Impressoras configuradas no RestôPDV"));
        configuredHeader.Controls.Add(NewLabel("A principal é usada pelo agente. Selecionar uma linha não altera essa escolha.", "primaryHint"));
        var configuredActions = Stack(); var actions = Toolbar();
        actions.Controls.AddRange([_btnTestPrint, _btnSetPrimaryConfigured, _btnRemoveConfigured]);
        configuredActions.Controls.Add(actions); configuredActions.Controls.Add(_lblSelection);
        AddSection(ListSection(configuredHeader, _lvConfigured, configuredActions));
        var general = Stack(); general.Padding = new Padding(12); general.BackColor = Color.FromArgb(248, 248, 251);
        general.Controls.Add(SectionTitle("Configurações gerais")); general.Controls.Add(_chkAutoStart);
        general.Controls.Add(_lblStatus); general.Controls.Add(_lblLastPrint); general.Controls.Add(_lblFeedback);
        AddSection(general);
        var logs = Stack(); logs.Controls.Add(SectionTitle("Logs recentes"));
        var logBox = new Panel { Dock = DockStyle.Top, Height = 90, Margin = new Padding(0, 4, 0, 0) }; logBox.Controls.Add(_txtLogs); logs.Controls.Add(logBox);
        AddSection(logs);
        _scroll.Controls.Add(_body); Controls.Add(_scroll); Controls.Add(footer);
        _btnRefresh.Click += async (_, _) => await RefreshAsync();
        _btnAdd.Click += async (_, _) => await AddSelectedAsync();
        _btnRemoveConfigured.Click += async (_, _) => await RemoveSelectedAsync();
        _btnSetPrimaryConfigured.Click += async (_, _) => await SetPrimaryAsync();
        _btnTestPrint.Click += async (_, _) => await TestPrintAsync();
        _lvAvailable.SelectedIndexChanged += (_, _) => UpdateActionButtons();
        _lvConfigured.SelectedIndexChanged += (_, _) => UpdateActionButtons();
        // Não imprimir por duplo clique nem alterar o sistema durante a carga inicial.
        _chkAutoStart.CheckedChanged += async (_, _) => { if (!_rendering && _settingsLoaded && !_loading) await ChangeAutoStartAsync(); };
        _lvAvailable.SizeChanged += (_, _) => ResizeColumns(_lvAvailable);
        _lvConfigured.SizeChanged += (_, _) => ResizeColumns(_lvConfigured);
        ResumeLayout(true);
    }

    private static Label NewLabel(string text, string name) => new() { Text = text, Name = name, AutoSize = true, Dock = DockStyle.Top, MaximumSize = new Size(840, 0), Margin = new Padding(0, 3, 0, 3) };
    private static Label SectionTitle(string text) { var l = NewLabel(text, "sectionTitle"); l.Font = new Font("Segoe UI", 11f, FontStyle.Bold); l.ForeColor = Purple; return l; }
    private static Button NewButton(string text, string name, bool primary = true)
    {
        var button = new Button { Text = text, Name = name, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(100, 36), Padding = new Padding(12, 6, 12, 6), Margin = new Padding(0, 3, 8, 3), FlatStyle = FlatStyle.Flat, BackColor = primary ? Purple : Color.FromArgb(245, 243, 247), ForeColor = primary ? Color.White : Ink, UseVisualStyleBackColor = false };
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(0x58, 0x10, 0x5E) : Color.FromArgb(238, 232, 240);
        button.EnabledChanged += (_, _) => { button.BackColor = !button.Enabled ? Color.FromArgb(238, 237, 241) : primary ? Purple : Color.FromArgb(245, 243, 247); button.ForeColor = !button.Enabled ? Color.FromArgb(105, 100, 110) : primary ? Color.White : Ink; };
        return button;
    }
    private static TableLayoutPanel Stack()
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Margin = Padding.Empty };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.ControlAdded += (_, _) => { while (panel.RowStyles.Count < panel.Controls.Count) panel.RowStyles.Add(new RowStyle(SizeType.AutoSize)); };
        return panel;
    }
    private static FlowLayoutPanel Toolbar() => new() { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = Padding.Empty };
    private static ListView NewList(string name, params string[] columns)
    {
        var list = new ListView { Name = name, Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, ShowItemToolTips = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 8, 0, 8) };
        foreach (var column in columns) list.Columns.Add(column);
        return list;
    }
    private static TableLayoutPanel ListSection(Control header, ListView list, Control actions)
    {
        var panel = Stack(); panel.Padding = new Padding(12); panel.CellBorderStyle = TableLayoutPanelCellBorderStyle.None;
        panel.BackColor = Color.FromArgb(250, 249, 252);
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize)); panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 136)); panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.Controls.Add(header, 0, 0); panel.Controls.Add(list, 0, 1); panel.Controls.Add(actions, 0, 2);
        return panel;
    }
    private void AddSection(Control control) { control.Margin = new Padding(0, 0, 0, 12); _body.RowStyles.Add(new RowStyle(SizeType.AutoSize)); _body.Controls.Add(control, 0, _body.RowCount++); }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e); _shown = true;
        var area = Screen.FromControl(this).WorkingArea;
        MinimumSize = new Size(Math.Min(MinimumSize.Width, area.Width), Math.Min(MinimumSize.Height, area.Height));
        Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        await RefreshAsync();
    }
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!_shown) return;
        if (!Visible) CancelLoad();
        else if (!_loading && !_busy) _ = RefreshAsync();
    }
    private void CancelLoad() { _loadVersion++; _loadCancellation?.Cancel(); _loading = false; }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
        CancelLoad(); base.OnFormClosing(e);
    }
    protected override void Dispose(bool disposing) { if (disposing) CancelLoad(); base.Dispose(disposing); }

    internal async Task RefreshAsync()
    {
        if (_loading || _busy || IsDisposed || !IsHandleCreated || !Visible) return;
        CancelLoad(); var version = _loadVersion; var cancellation = new CancellationTokenSource(); _loadCancellation = cancellation;
        _loading = true; _settingsLoaded = false; _discoveryComplete = false; _discoveryFailed = false;
        _lblAvailableStatus.Text = "Buscando impressoras..."; _lblFeedback.Text = ""; UpdateActionButtons();
        var token = cancellation.Token;
        try
        {
            var settings = await Task.Run(_configService.Load, token).WaitAsync(token);
            if (!CanApply(version)) return;
            _settings = settings; _settingsLoaded = true;
            _logService.Log(LogLevel.Debug, $"SettingsForm: configurações carregadas ({_settings.Printers.Count} impressoras)");
            RenderLists(); UpdateStatus();
            var installed = await Task.Run(() =>
            {
                _discoveryGate.Wait(token);
                try { return _printerDiscovery.GetInstalledPrinters(); }
                finally { _discoveryGate.Release(); }
            }, token).WaitAsync(token);
            if (!CanApply(version)) return;
            _installed = installed; _discoveryComplete = true;
            _lblAvailableStatus.Text = installed.Count == 0 ? "Nenhuma impressora instalada" : $"{installed.Count} encontrada(s)";
            RenderLists(); UpdateStatus();
        }
        catch (OperationCanceledException) { _logService.Log(LogLevel.Debug, "SettingsForm: carregamento cancelado; janela fechada ou oculta"); }
        catch (Exception ex)
        {
            _logService.Log(LogLevel.Error, "SettingsForm: falha ao carregar impressoras/configurações", ex);
            if (CanApply(version))
            {
                _discoveryFailed = true; _lblAvailableStatus.Text = "Erro ao carregar — tente Atualizar";
                _lblFeedback.Text = "Não foi possível concluir a consulta. As configurações foram preservadas. Consulte os logs e tente Atualizar.";
                RenderLists(); UpdateStatus();
            }
        }
        finally
        {
            if (CanApply(version)) { _loading = false; UpdateActionButtons(); await RefreshLogsAsync(version); }
            cancellation.Dispose(); if (ReferenceEquals(_loadCancellation, cancellation)) _loadCancellation = null;
        }
    }

    private bool CanApply(int version) => !IsDisposed && !Disposing && Visible && _loadVersion == version;
    private PrinterInfo? Installed(PrinterConfig cfg) => _installed.FirstOrDefault(p => string.Equals(p.Name, cfg.Name, StringComparison.OrdinalIgnoreCase));
    private PrinterConfig? SelectedConfig => _lvConfigured.SelectedItems.Count > 0 ? _lvConfigured.SelectedItems[0].Tag as PrinterConfig : null;
    private PrinterInfo? SelectedAvailable => _lvAvailable.SelectedItems.Count > 0 ? _lvAvailable.SelectedItems[0].Tag as PrinterInfo : null;
    private string State(PrinterConfig cfg) => !cfg.Enabled ? "Desativada" : !_discoveryComplete ? "Não consultada" : Installed(cfg) is { IsValid: true, IsVirtual: true } ? "Virtual" : Installed(cfg)?.IsValid == true ? "Disponível no Windows" : "Indisponível";

    private void RenderLists()
    {
        var selectedName = SelectedAvailable?.Name; var selectedId = SelectedConfig?.Id;
        _rendering = true; _lvAvailable.BeginUpdate(); _lvConfigured.BeginUpdate();
        try
        {
            _lvAvailable.Items.Clear(); _lvConfigured.Items.Clear();
            foreach (var info in _installed)
            {
                var configured = _settings.Printers.Any(p => string.Equals(p.Name, info.Name, StringComparison.OrdinalIgnoreCase));
                var item = new ListViewItem([info.Name, info.IsVirtual ? "Virtual" : info.IsValid ? "Disponível no Windows" : "Indisponível", configured ? "Já cadastrada" : "Não cadastrada"]) { Tag = info, ToolTipText = info.Name };
                _lvAvailable.Items.Add(item); item.Selected = string.Equals(info.Name, selectedName, StringComparison.OrdinalIgnoreCase);
            }
            foreach (var cfg in _settings.Printers)
            {
                var name = string.IsNullOrWhiteSpace(cfg.DisplayName) ? cfg.Name : cfg.DisplayName;
                if (cfg.Id == _settings.SelectedPrinterId) name += " (principal)";
                var item = new ListViewItem([name, State(cfg), cfg.LastTestPrint?.ToString("dd/MM/yyyy HH:mm") ?? "—"]) { Tag = cfg, ToolTipText = cfg.Name };
                if (cfg.Id == _settings.SelectedPrinterId) item.BackColor = Color.FromArgb(245, 232, 247);
                _lvConfigured.Items.Add(item); item.Selected = cfg.Id == selectedId;
            }
            _chkAutoStart.Checked = _settings.AutoStart;
            _logService.Log(LogLevel.Debug, $"SettingsForm: ListViews atualizados na UI Thread ({_lvAvailable.Items.Count} disponíveis, {_lvConfigured.Items.Count} configuradas)");
        }
        finally { _lvAvailable.EndUpdate(); _lvConfigured.EndUpdate(); _rendering = false; }
        ResizeColumns(_lvAvailable); ResizeColumns(_lvConfigured); UpdateActionButtons();
    }
    private void UpdateActionButtons()
    {
        if (_rendering || IsDisposed) return;
        var editable = _settingsLoaded && !_loading && !_busy;
        _btnRefresh.Enabled = !_loading && !_busy;
        _btnAdd.Enabled = editable && _discoveryComplete && SelectedAvailable is { } available && !_settings.Printers.Any(p => string.Equals(p.Name, available.Name, StringComparison.OrdinalIgnoreCase));
        var cfg = SelectedConfig; var info = cfg == null ? null : Installed(cfg);
        _btnRemoveConfigured.Enabled = editable && cfg != null;
        _btnSetPrimaryConfigured.Enabled = editable && cfg is { Enabled: true } && cfg.Id != _settings.SelectedPrinterId;
        _btnTestPrint.Enabled = editable && _discoveryComplete && cfg is { Enabled: true } && info is { IsValid: true, IsVirtual: false };
        _chkAutoStart.Enabled = editable;
        _lblSelection.Text = cfg == null ? "Selecione uma impressora configurada." : info?.IsVirtual == true ? "Impressora virtual: escolha uma impressora física para o teste térmico sem diálogos." : $"Selecionada para ações: {cfg.Name}.";
    }
    private void UpdateStatus()
    {
        var primary = _settings.Printers.FirstOrDefault(p => p.Id == _settings.SelectedPrinterId);
        _lblStatus.Text = !_settingsLoaded ? "Configurações não carregadas" : primary == null ? "Nenhuma impressora principal definida" : $"Principal: {primary.Name} — {State(primary)}";
        _lblStatus.ForeColor = _discoveryFailed ? Color.FromArgb(180, 45, 45) : primary != null && _discoveryComplete && Installed(primary) is { IsValid: true, IsVirtual: false } ? Color.FromArgb(32, 123, 67) : Ink;
        _lblLastPrint.Text = _settings.LastTestPrint is { } date ? $"Último teste enviado: {date:dd/MM/yyyy HH:mm} — {_settings.LastTestPrinter}" : "Último teste enviado: nenhum";
    }

    private async Task<bool> SaveChangeAsync(Action<AgentSettings> change, string message)
    {
        if (_busy || _loading || !_settingsLoaded) return false;
        _busy = true; UpdateActionButtons();
        try
        {
            var proposal = JsonSerializer.Deserialize<AgentSettings>(JsonSerializer.Serialize(_settings))!;
            await Task.Run(() => { change(proposal); _configService.Save(proposal); });
            _settings = proposal;
            _logService.Log(LogLevel.Information, $"SettingsForm: {message}");
            if (!IsDisposed && Visible) { RenderLists(); UpdateStatus(); _lblFeedback.Text = message; }
            return true;
        }
        catch (Exception ex)
        {
            _logService.Log(LogLevel.Error, "SettingsForm: falha ao salvar; estado anterior preservado", ex);
            if (!IsDisposed && Visible) _lblFeedback.Text = "Não foi possível salvar. A configuração anterior foi mantida; consulte os logs.";
            return false;
        }
        finally { _busy = false; if (!IsDisposed) { UpdateActionButtons(); await RefreshLogsAsync(_loadVersion); } }
    }
    private Task AddSelectedAsync()
    {
        var info = SelectedAvailable;
        if (info == null || _settings.Printers.Any(p => string.Equals(p.Name, info.Name, StringComparison.OrdinalIgnoreCase))) return Task.CompletedTask;
        return SaveChangeAsync(s => s.Printers.Add(new PrinterConfig { Name = info.Name, DisplayName = info.Name, Enabled = true, IsDefault = info.IsDefault }), $"Impressora adicionada: {info.Name}. Defina a principal quando desejar.");
    }
    private Task RemoveSelectedAsync()
    {
        var cfg = SelectedConfig; if (cfg == null) return Task.CompletedTask;
        var confirmed = ConfirmRemoval?.Invoke(cfg) ?? MessageBox.Show(this, $"Remover {cfg.Name} da configuração do agente? A impressora do Windows não será apagada.", "Remover impressora", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        if (!confirmed) return Task.CompletedTask;
        return SaveChangeAsync(s => { s.Printers.RemoveAll(p => p.Id == cfg.Id); if (s.SelectedPrinterId == cfg.Id) s.SelectedPrinterId = string.Empty; }, "Impressora removida da configuração do agente. A fila do Windows foi preservada.");
    }
    private Task SetPrimaryAsync()
    {
        var cfg = SelectedConfig; if (cfg is not { Enabled: true }) return Task.CompletedTask;
        return SaveChangeAsync(s => s.SelectedPrinterId = cfg.Id, $"Principal definida: {cfg.Name}.");
    }
    private async Task ChangeAutoStartAsync()
    {
        var enabled = _chkAutoStart.Checked;
        var previous = _settings.AutoStart;
        var saved = await SaveChangeAsync(s => { _autoStartService.SetEnabled(enabled); s.AutoStart = enabled; }, "Preferência de inicialização atualizada.");
        if (!saved)
        {
            try { await Task.Run(() => _autoStartService.SetEnabled(previous)); }
            catch (Exception ex) { _logService.Log(LogLevel.Error, "SettingsForm: falha ao restaurar preferência de inicialização", ex); }
        }
        if (!IsDisposed) { _rendering = true; _chkAutoStart.Checked = _settings.AutoStart; _rendering = false; }
    }
    private async Task TestPrintAsync()
    {
        var cfg = SelectedConfig;
        if (!_btnTestPrint.Enabled || cfg == null || _busy) return;
        _busy = true; _btnTestPrint.Text = "Enviando..."; UpdateActionButtons(); _lblFeedback.Text = $"Enviando teste para {cfg.Name}...";
        try
        {
            var result = await _printerTransport.PrintTestPageAsync(cfg.Name);
            var proposal = JsonSerializer.Deserialize<AgentSettings>(JsonSerializer.Serialize(_settings))!;
            var target = proposal.Printers.Single(p => p.Id == cfg.Id);
            if (result.Success) { target.LastTestPrint = proposal.LastTestPrint = DateTime.Now; proposal.LastTestPrinter = cfg.Name; target.LastError = null; }
            else target.LastError = result.Error;
            await Task.Run(() => _configService.Save(proposal)); _settings = proposal;
            _logService.Log(result.Success ? LogLevel.Information : LogLevel.Error, $"SettingsForm: teste em {cfg.Name}; envio {(result.Success ? "aceito pelo spooler" : "não confirmado")}; {result.Error}");
            if (!IsDisposed && Visible) { RenderLists(); UpdateStatus(); _lblFeedback.Text = result.Success ? $"Teste enviado para {cfg.Name}. Confira se o papel saiu; o aceite do spooler não confirma impressão física." : "Envio não confirmado. Confira o papel e os logs antes de pedir outra via. Não houve reenvio automático."; }
        }
        catch (Exception ex)
        {
            _logService.Log(LogLevel.Error, $"SettingsForm: falha no teste selecionado ({cfg.Name})", ex);
            if (!IsDisposed && Visible) _lblFeedback.Text = "Teste não confirmado. Confira o papel e os logs antes de tentar novamente.";
        }
        finally { _busy = false; if (!IsDisposed) { _btnTestPrint.Text = "Imprimir teste"; UpdateActionButtons(); await RefreshLogsAsync(_loadVersion); } }
    }

    private async Task RefreshLogsAsync(int version)
    {
        try
        {
            var logs = await Task.Run(() => _logService.GetRecentLogs(30));
            if (CanApply(version)) _txtLogs.Text = string.Join(Environment.NewLine, logs.Reverse().Select(l => $"[{l.Timestamp:HH:mm:ss}] [{l.Level}] {l.Message}{(l.Exception == null ? "" : Environment.NewLine + l.Exception)}"));
        }
        catch (Exception ex) { _logService.Log(LogLevel.Warning, "SettingsForm: falha ao ler logs", ex); }
    }
    private void ResizeColumns(ListView list)
    {
        if (list.Columns.Count != 3 || list.ClientSize.Width < 100) return;
        var width = Math.Max(90, list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4);
        var state = Math.Min((int)(180 * DeviceDpi / 96f), width / 3);
        var detail = Math.Min((int)(155 * DeviceDpi / 96f), width / 3);
        list.Columns[0].Width = width - state - detail; list.Columns[1].Width = state; list.Columns[2].Width = detail;
    }
}
