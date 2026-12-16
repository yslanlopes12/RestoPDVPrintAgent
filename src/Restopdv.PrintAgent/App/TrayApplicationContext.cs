using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;
using Restopdv.PrintAgent.Infrastructure.Printing;
using Restopdv.PrintAgent.UI;
using Restopdv.PrintAgent.Infrastructure.Connection;
using Restopdv.PrintAgent.Infrastructure.Startup;

namespace Restopdv.PrintAgent.App;

/// <summary>
/// Contexto da aplicação para System Tray (bandeja do Windows)
/// </summary>
public class TrayApplicationContext : ApplicationContext
{
    private readonly ILogger<TrayApplicationContext> _logger;
    private readonly IServiceProvider _services;
    private readonly IConfigurationService _configService;
    private readonly IPrinterDiscovery _printerDiscovery;
    private readonly IPrinterTransport _printerTransport;
    private readonly IAutoStartService _autoStartService;
    private readonly ILogService _logService;
    private readonly ISingleInstanceManager _singleInstance;
    private readonly TrayUiCoordinator _trayUi = new();
    private readonly IAgentRuntime? _agent;
    private readonly LocalBrowserConnection? _localBrowser;

    private NotifyIcon? _notifyIcon;
    private ToolStripMenuItem? _statusItem;
    private SettingsForm? _settingsForm;
    private bool _isExiting = false;
    private readonly Stopwatch _initStopwatch = Stopwatch.StartNew();
    private ToolStripMenuItem? _autoStartMenuItem;
    private bool _autoStartMenuItemLoaded = false;
    private readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = 3000 };
    private ToolStripMenuItem? _updateItem;
    private Icon? _normalIcon;
    private AgentRelease? _availableUpdate;
    private bool _checkingUpdate;

    public TrayApplicationContext(
        ILogger<TrayApplicationContext> logger,
        IServiceProvider services,
        IConfigurationService configService,
        IPrinterDiscovery printerDiscovery,
        IPrinterTransport printerTransport,
        IAutoStartService autoStartService,
        ILogService logService,
        ISingleInstanceManager singleInstance, IAgentRuntime? agent = null)
    {
        _logger = logger;
        _services = services;
        _configService = configService;
        _printerDiscovery = printerDiscovery;
        _printerTransport = printerTransport;
        _autoStartService = autoStartService;
        _logService = logService;
        _singleInstance = singleInstance;
        _agent=agent;
        _localBrowser=services.GetService<LocalBrowserConnection>();

        LogInit("Constructor started");

        _singleInstance.OnSecondInstance(() => _trayUi.Post(() => { if (!_isExiting) ShowSettings(); }));

        LogInit("SingleInstance callback registered");

        // CRIA NOTIFYICON SINCRONAMENTE NA UI THREAD (essencial para message pump)
        InitializeTrayIconSync();
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = (int)TimeSpan.FromHours(6).TotalMilliseconds;
            await CheckUpdateAsync(false);
        };
        _updateTimer.Start();
        if(_agent!=null) _agent.Changed+=AgentChanged;

        LogInit("NotifyIcon created synchronously on UI thread");

        // Carrega configurações e descobre impressoras em BACKGROUND
        _ = Task.Run(LoadInitialConfigAsync);

        LogInit("Config loading queued to background thread");

        LogInit($"Constructor completed in {_initStopwatch.ElapsedMilliseconds}ms");
    }

    private void LogInit(string message)
    {
        var elapsed = _initStopwatch.ElapsedMilliseconds;
        _logService.Log(LogLevel.Information, $"[INIT {elapsed}ms] {message}");
    }
    private void AgentChanged() => _trayUi.Post(()=>
    {
        if(_isExiting||_agent==null)return;
        var state=_agent.Status;
        if(_statusItem!=null)_statusItem.Text=string.IsNullOrEmpty(state.StationId)?"Print Agent em execução":$"Estação: {state.Station??"Impressão"} · {state.Connection}";
    });

    private void InitializeTrayIconSync()
    {
        try
        {
            // Cria ícone e menu sincronamente na UI thread
            _normalIcon = CreateTrayIcon(Color.FromArgb(0x72, 0x12, 0x76));
            var menu = CreateContextMenu();

            _notifyIcon = new NotifyIcon
            {
                Icon = _normalIcon,
                Text = "RestôPDV Print Agent",
                Visible = true,
                ContextMenuStrip = menu
            };

            _notifyIcon.DoubleClick += (_, _) => ShowSettings();
            _notifyIcon.MouseClick += (_, e) =>
            {
                if (e.Button == MouseButtons.Left)
                    ShowSettings();
            };

            UpdateStatus("Inicializando...");
            _logService.Log(LogLevel.Information, "Agente iniciado na bandeja");
        }
        catch (Exception ex)
        {
            _logService.Log(LogLevel.Error, "Falha ao inicializar bandeja", ex);
        }
    }

    private async Task LoadInitialConfigAsync()
    {
        try
        {
            LogInit("LoadInitialConfigAsync started");

            // Carrega configurações
            var settings = await Task.Run(() => _configService.Load());
            LogInit($"Settings loaded: {settings.Printers.Count} printers, AutoStart={settings.AutoStart}");

            // Descobre impressoras em background (pode ser lento)
            var printers = await Task.Run(() => _printerDiscovery.GetInstalledPrinters());
            LogInit($"Printer discovery completed: {printers.Count} printers found");

            // Verifica auto-start em background
            var autoStartEnabled = await Task.Run(() => _autoStartService.IsEnabled());
            LogInit($"Auto-start check completed: {autoStartEnabled}");

            // O contexto corrente aqui é de background; usar o handle criado na UI Thread.
            _trayUi.Post(() =>
            {
                if (_isExiting) return;
                if (_autoStartMenuItem != null && !_autoStartMenuItemLoaded)
                {
                    _trayUi.SetAutoStart(_autoStartMenuItem, autoStartEnabled);
                    _autoStartMenuItemLoaded = true;
                }
                UpdateStatus("Pronto");
                if(_agent!=null) AgentChanged();
            });
            LogInit("LoadInitialConfigAsync completed");
        }
        catch (Exception ex)
        {
            LogInit($"ERROR in LoadInitialConfigAsync: {ex.Message}");
            _logService.Log(LogLevel.Error, "Falha ao carregar configuração inicial", ex);
        }
    }

    private Icon CreateTrayIcon(Color color)
    {
        var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(color);
            using var font = new Font("Segoe UI", 16f, FontStyle.Bold);
            var text = "R";
            var size = g.MeasureString(text, font);
            var x = (32 - size.Width) / 2;
            var y = (32 - size.Height) / 2 - 2;
            g.DrawString(text, font, brush, x, y);
        }
        return Icon.FromHandle(bitmap.GetHicon());
    }

    private ContextMenuStrip CreateContextMenu()
    {
        var sw = Stopwatch.StartNew();
        _logService.Log(LogLevel.Debug, "CreateContextMenu started");

        var menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            Font = new Font("Segoe UI", 9f),
            Renderer = new ToolStripProfessionalRenderer(new RestopdvColorTable())
        };

        // Header
        var headerItem = new ToolStripMenuItem("RestôPDV Print Agent") { Enabled = false };
        headerItem.ForeColor = Color.FromArgb(0x72, 0x12, 0x76);
        headerItem.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
        menu.Items.Add(headerItem);

        // Status
        _statusItem = new ToolStripMenuItem("Status: Inicializando...") { Enabled = false };
        menu.Items.Add(_statusItem);

        menu.Items.Add(new ToolStripSeparator());

        // Abrir configurações
        var settingsItem = new ToolStripMenuItem("Abrir configurações");
        settingsItem.Click += (_, _) => ShowSettings();
        menu.Items.Add(settingsItem);

        // Imprimir teste
        var testPrintItem = new ToolStripMenuItem("Imprimir teste");
        testPrintItem.Click += async (_, _) => await TestPrintFromTrayAsync();
        menu.Items.Add(testPrintItem);

        // Ver diagnósticos
        var diagItem = new ToolStripMenuItem("Ver diagnósticos");
        diagItem.Click += (_, _) => ShowDiagnostics();
        menu.Items.Add(diagItem);

        // Abrir logs
        var logsItem = new ToolStripMenuItem("Abrir pasta de logs");
        logsItem.Click += (_, _) => OpenLogFolder();
        menu.Items.Add(logsItem);

        menu.Items.Add(new ToolStripSeparator());

        // Auto-start - carrega valor de forma preguiçosa
        var autoStartItem = new ToolStripMenuItem("Iniciar com Windows")
        {
            Checked = false, // Será atualizado após carregar config
            CheckOnClick = true
        };
        _trayUi.BindAutoStart(autoStartItem, ToggleAutoStart);
        menu.Items.Add(autoStartItem);

        // Armazena referência para atualizar depois
        _autoStartMenuItem = autoStartItem;
        _autoStartMenuItemLoaded = false;

        menu.Items.Add(new ToolStripSeparator());

        // Sobre
        var aboutItem = new ToolStripMenuItem("Sobre");
        aboutItem.Click += (_, _) => ShowAbout();
        menu.Items.Add(aboutItem);

        _updateItem = new ToolStripMenuItem("Verificar atualizações");
        _updateItem.Click += async (_, _) =>
        {
            if (_availableUpdate is { } release) InstallUpdate(release);
            else await CheckUpdateAsync(true);
        };
        menu.Items.Add(_updateItem);

        // Sair
        if (_localBrowser != null)
        {
            var revoke = new ToolStripMenuItem("Revogar acessos dos navegadores");
            revoke.Click += (_, _) =>
            {
                if (MessageBox.Show("Desconectar todos os navegadores deste agente? Envios já iniciados podem chegar ao papel. O vínculo com a API não será alterado.", "RestôPDV", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                try { _localBrowser.RevokeAll(); MessageBox.Show("Acessos locais revogados.", "RestôPDV"); }
                catch { MessageBox.Show("Não foi possível confirmar a revogação. Consulte o suporte.", "RestôPDV"); }
            };
            menu.Items.Add(revoke);
        }
        var exitItem = new ToolStripMenuItem("Sair");
        exitItem.Click += (_, _) => ExitApplication();
        menu.Items.Add(exitItem);

        _logService.Log(LogLevel.Debug, $"CreateContextMenu completed in {sw.ElapsedMilliseconds}ms");
        return menu;
    }

    private void UpdateAutoStartMenuItem()
    {
        if (!_autoStartMenuItemLoaded && _autoStartMenuItem != null)
        {
            try
            {
                var enabled = _autoStartService.IsEnabled();
                _trayUi.SetAutoStart(_autoStartMenuItem, enabled);
                _autoStartMenuItemLoaded = true;
                _logService.Log(LogLevel.Debug, $"Auto-start menu item updated: {enabled}");
            }
            catch (Exception ex)
            {
                _logService.Log(LogLevel.Warning, "Falha ao atualizar menu auto-start", ex);
            }
        }
    }

    internal Task<string?> ApproveLocalBrowser(string origin, LocalConnectRequest request, CancellationToken ct)
    {
        var completion = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _trayUi.Post(() =>
        {
            if (_isExiting || ct.IsCancellationRequested) { completion.TrySetCanceled(ct); return; }
            using var form = new BrowserApprovalForm(origin, request.Restaurante, request.Escopo, _printerDiscovery);
            using var cancellation = ct.Register(() => _trayUi.Post(() => { if (!form.IsDisposed) form.Close(); }));
            form.ShowDialog(); completion.TrySetResult(form.SelectedPrinter);
        });
        return completion.Task.WaitAsync(ct);
    }

    internal Task<bool> ApproveCentral(string origin,string restaurant,CancellationToken ct)
    {
        var completion=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _trayUi.Post(()=>
        {
            if(_isExiting||ct.IsCancellationRequested){completion.TrySetCanceled(ct);return;}
            // Janela nativa sem URL da API ou código técnico. O site continua visível para consentimento.
            using var dialog=new CentralApprovalForm(origin,restaurant);
            using var cancellation=ct.Register(()=>_trayUi.Post(()=>{if(!dialog.IsDisposed)dialog.Close();}));
            completion.TrySetResult(dialog.ShowDialog()==DialogResult.OK);
        });
        return completion.Task.WaitAsync(ct);
    }

    private void ShowSettings()
    {
        if (_isExiting) return;
        _logService.Log(LogLevel.Information, "ShowSettings called");

        if (_settingsForm == null || _settingsForm.IsDisposed)
        {
            _settingsForm = _services.GetRequiredService<SettingsForm>();
            _settingsForm.FormClosed += (_, _) => _settingsForm = null;
        }

        if (_settingsForm.Visible)
        {
            _settingsForm.BringToFront();
            _settingsForm.Activate();
        }
        else
        {
            _settingsForm.Show();
        }

        UpdateAutoStartMenuItem();
    }

    private async Task TestPrintFromTrayAsync()
    {
        _logService.Log(LogLevel.Information, "TestPrintFromTrayAsync called");

        var settings = _configService.Load();
        var selected = settings.Printers.FirstOrDefault(p => p.Id == settings.SelectedPrinterId && p.Enabled);
        if (selected == null)
        {
            _notifyIcon?.ShowBalloonTip(3000, "RestôPDV Print Agent", "Nenhuma impressora selecionada", ToolTipIcon.Warning);
            return;
        }

        _notifyIcon?.ShowBalloonTip(1000, "RestôPDV Print Agent", $"Enviando teste para {selected.Name}...", ToolTipIcon.Info);

        try
        {
            var result = await _printerTransport.PrintTestPageAsync(selected.Name);

            if (result.Success)
            {
                selected.LastTestPrint = DateTime.Now;
                selected.LastError = null;
                settings.LastTestPrint = DateTime.Now;
                settings.LastTestPrinter = selected.Name;
                _configService.Save(settings);

                _notifyIcon?.ShowBalloonTip(3000, "RestôPDV Print Agent", "Teste enviado. Confira a saída no papel.", ToolTipIcon.Info);
                _logService.Log(LogLevel.Information, $"Teste da bandeja enviado ao spooler em {selected.Name} (Job: {result.JobId})");
            }
            else
            {
                selected.LastError = result.Error;
                _configService.Save(settings);

                _notifyIcon?.ShowBalloonTip(5000, "RestôPDV Print Agent", $"Falha: {result.Error}", ToolTipIcon.Error);
                _logService.Log(LogLevel.Error, $"Falha no teste da bandeja em {selected.Name}: {result.Error}");
            }
        }
        catch (Exception ex)
        {
            _notifyIcon?.ShowBalloonTip(5000, "RestôPDV Print Agent", $"Erro: {ex.Message}", ToolTipIcon.Error);
            _logService.Log(LogLevel.Error, "Exceção no teste da bandeja", ex);
        }
    }

    private void ShowDiagnostics()
    {
        _logService.Log(LogLevel.Information, "ShowDiagnostics called");
        using var form = _services.GetRequiredService<DiagnosticsForm>();
        form.ShowDialog();
    }

    private void OpenLogFolder()
    {
        _logService.Log(LogLevel.Information, "OpenLogFolder called");
        try
        {
            var dir = Path.GetDirectoryName(_logService.LogFilePath);
            if (Directory.Exists(dir))
                System.Diagnostics.Process.Start("explorer.exe", dir);
        }
        catch (Exception ex)
        {
            _logService.Log(LogLevel.Error, "Erro ao abrir pasta de logs", ex);
        }
    }

    private void ToggleAutoStart(bool enabled)
    {
        _logService.Log(LogLevel.Information, $"ToggleAutoStart called: {enabled}");
        try
        {
            _autoStartService.SetEnabled(enabled);
            var settings = _configService.Load();
            settings.AutoStart = enabled;
            _configService.Save(settings);
            _logService.Log(LogLevel.Information, $"Auto-start {(enabled ? "habilitado" : "desabilitado")}");
        }
        catch (Exception ex)
        {
            _logService.Log(LogLevel.Error, "Falha ao alterar auto-start", ex);
            // Reverte o checkbox no menu na próxima abertura
        }
    }

    private void ShowAbout()
    {
        using var form = new AboutForm();
        form.ShowDialog();
    }

    private async Task CheckUpdateAsync(bool manual)
    {
        if (_isExiting || _checkingUpdate || _updateItem == null) return;
        _checkingUpdate = true;
        _updateItem.Enabled = false;
        try
        {
            var release = await AgentUpdates.CheckAsync();
            if (_isExiting) return;
            var changed = release != _availableUpdate;
            _availableUpdate = release;
            _updateItem.Text = release == null ? "Verificar atualizações" : $"Atualizar aplicativo · {release.Version}";
            if (_notifyIcon != null)
            {
                _notifyIcon.Icon = release == null ? _normalIcon : SystemIcons.Warning;
                _notifyIcon.Text = release == null ? "RestôPDV Print Agent" : $"RestôPDV · atualização {release.Version} disponível";
                if (release != null && (changed || manual))
                    _notifyIcon.ShowBalloonTip(4000, "Atualização disponível", "Abra o menu do Print Agent e escolha Atualizar aplicativo.", ToolTipIcon.Warning);
            }
            if (manual && release == null)
                MessageBox.Show("Nenhuma versão estável mais recente disponível.", "RestôPDV Print Agent");
        }
        catch (Exception ex)
        {
            _logService.Log(LogLevel.Warning, $"Consulta de atualizações indisponível: {ex.GetType().Name}");
            if (manual && !_isExiting)
                MessageBox.Show("Não foi possível verificar atualizações. Tente novamente mais tarde.", "RestôPDV Print Agent");
        }
        finally
        {
            _checkingUpdate = false;
            if (!_isExiting) _updateItem.Enabled = true;
        }
    }

    private void InstallUpdate(AgentRelease release)
    {
        if (_updateItem == null || !_updateItem.Enabled || _isExiting) return;
        if (MessageBox.Show($"Atualizar para a versão {release.Version}? O agente reiniciará. Termine as impressões em andamento antes de continuar.",
            "Atualizar Print Agent", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
        _updateItem.Enabled = false;
        _updateTimer.Stop();
        using var form = new UpdateForm("Atualizar Print Agent");
        form.Stage("Baixando a atualização…", 0);
        var handoff = false;
        form.Shown += async (_, _) =>
        {
            string? executable = null;
            try
            {
                executable = await AgentUpdates.DownloadAsync(release, new Progress<int>(percent =>
                    form.Stage(percent == 100 ? "Verificando o pacote…" : $"Baixando a atualização… {percent}%", percent)));
                using var installer = AgentUpdates.Start(executable, "--install-after", Environment.ProcessId.ToString());
                handoff = true;
                form.Finish("Pacote verificado. Iniciando a instalação…", true);
                form.Close();
            }
            catch (Exception ex)
            {
                if (executable != null) AgentUpdates.TryDelete(executable);
                _logService.Log(LogLevel.Warning, $"Atualização interrompida: {ex.GetType().Name}");
                form.Finish("Não foi possível baixar ou validar a atualização. O agente continua em execução.", false);
            }
        };
        form.ShowDialog();
        if (handoff) ExitApplication();
        else
        {
            _updateItem.Enabled = true;
            _updateTimer.Start();
        }
    }

    private void ExitApplication()
    {
        _logService.Log(LogLevel.Information, "ExitApplication called - shutting down");
        _isExiting = true;
        _updateTimer.Stop();
        _notifyIcon?.Visible = false;
        ExitThread();
    }
    public void RequestShutdown() => _trayUi.Post(()=>{if(!_isExiting)ExitApplication();});

    private void UpdateStatus(string status)
    {
        if (_statusItem != null)
            _statusItem.Text = $"Status: {status}";

        if (_notifyIcon != null && _availableUpdate == null)
            _notifyIcon.Text = $"RestôPDV Print Agent - {status}";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if(_agent!=null) _agent.Changed-=AgentChanged;
            _trayUi.Dispose();
            _updateTimer.Dispose();
            _notifyIcon?.Visible = false;
            _notifyIcon?.Dispose();
            _normalIcon?.Dispose();
            _settingsForm?.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>
    /// Tabela de cores personalizada para o menu
    /// </summary>
    private class RestopdvColorTable : ProfessionalColorTable
    {
        public override Color MenuBorder => Color.FromArgb(0xE0, 0xE0, 0xE0);
        public override Color MenuItemSelected => Color.FromArgb(0xF3, 0xE8, 0xF5);
        public override Color MenuItemSelectedGradientBegin => Color.FromArgb(0xF3, 0xE8, 0xF5);
        public override Color MenuItemSelectedGradientEnd => Color.FromArgb(0xF3, 0xE8, 0xF5);
        public override Color MenuItemBorder => Color.FromArgb(0x72, 0x12, 0x76);
        public override Color MenuItemPressedGradientBegin => Color.FromArgb(0xE8, 0xD0, 0xEB);
        public override Color MenuItemPressedGradientEnd => Color.FromArgb(0xE8, 0xD0, 0xEB);
    }
}
