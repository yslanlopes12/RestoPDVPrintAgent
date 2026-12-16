using System.Diagnostics;
using Restopdv.PrintAgent.Infrastructure.Startup;

namespace Restopdv.PrintAgent.UI;

internal sealed class UpdateForm : Form
{
    private readonly Label _status = new() { AutoSize = true, Dock = DockStyle.Fill };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill };
    private readonly Button _close = new() { Text = "Fechar", AutoSize = true, Anchor = AnchorStyles.Right };
    private bool _busy = true;

    internal UpdateForm(string title)
    {
        Text = "RestôPDV Print Agent";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(460, 208);
        MinimumSize = new Size(360, 230);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label { Text = title, AutoSize = true, Font = new Font(Font.FontFamily, 14, FontStyle.Bold) }, 0, 0);
        layout.Controls.Add(_status, 0, 1);
        layout.Controls.Add(_progress, 0, 2);
        layout.Controls.Add(_close, 0, 3);
        _status.Margin = new Padding(3, 12, 3, 6);
        _progress.AccessibleName = "Progresso da atualização";
        _close.MinimumSize = new Size(92, 38);
        _close.Enabled = false;
        _close.Click += (_, _) => Close();
        CancelButton = _close;
        Controls.Add(layout);
        FormClosing += (_, e) => e.Cancel = _busy && e.CloseReason == CloseReason.UserClosing;
    }

    internal void Stage(string text, int? percent = null)
    {
        _status.Text = text;
        _progress.Style = percent.HasValue ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee;
        _progress.Value = percent ?? 0;
    }

    internal void Finish(string text, bool success)
    {
        Stage(text, success ? 100 : 0);
        _busy = false;
        _close.Text = success ? "Concluir" : "Fechar";
        _close.Enabled = true;
        _close.Focus();
    }

    internal static void Install(string source, int? previousPid)
    {
        var destination = AgentUpdates.InstalledPath;
        var updating = File.Exists(destination) || previousPid.HasValue || new WindowsAutoStartService(destination).IsRegistered();
        using var form = new UpdateForm(updating ? "Atualizar Print Agent" : "Instalar Print Agent");
        form.Stage("Preparando a instalação…");
        form.Shown += async (_, _) =>
        {
            using var installLock = new Mutex(false, @"Local\RestopdvPrintAgent_Install");
            bool acquired;
            try { acquired = installLock.WaitOne(0); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired)
            {
                form.Finish("Já existe uma instalação ou atualização em andamento.", false);
                return;
            }

            try
            {
                var installed = File.Exists(destination);
                if (previousPid is int pid)
                {
                    form.Stage("Aguardando o agente encerrar…");
                    Process? previous = null;
                    try { previous = Process.GetProcessById(pid); }
                    catch (ArgumentException) { }
                    using (previous)
                    using (var wait = new CancellationTokenSource(TimeSpan.FromSeconds(35)))
                        if (previous != null) await previous.WaitForExitAsync(wait.Token);
                }

                using (var agentLock = new MutexSingleInstanceManager())
                {
                    if (!agentLock.TryAcquire())
                    {
                        form.Finish("Feche o Print Agent pelo ícone da bandeja → Sair e abra este arquivo novamente.", false);
                        return;
                    }

                    if (File.Exists(destination))
                    {
                        var current = FileVersionInfo.GetVersionInfo(destination).ProductVersion?.Split('+')[0];
                        if (IsDowngrade(current, AgentUpdates.CurrentVersion))
                        {
                            form.Finish("Uma versão mais recente já está instalada.", false);
                            return;
                        }
                    }

                    form.Stage("Aplicando a versão " + AgentUpdates.CurrentVersion + "…");
                    await Task.Run(() => InstallFile(source, destination));
                }

                form.Stage("Iniciando o Print Agent…");
                var readyId = Guid.NewGuid().ToString("N");
                using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, ReadyEvent(readyId));
                Process process;
                try { process = AgentUpdates.Start(destination, "--update-ready", readyId); }
                catch (System.ComponentModel.Win32Exception)
                {
                    RestorePrevious(destination, installed);
                    throw;
                }
                using var launched = process;
                if (!await Task.Run(() => ready.WaitOne(TimeSpan.FromSeconds(25))))
                {
                    if (process.HasExited)
                    {
                        RestorePrevious(destination, installed);
                        form.Finish("O agente encerrou antes de iniciar. A instalação anterior foi preservada.", false);
                    }
                    else
                        form.Finish("O agente ainda não confirmou a inicialização. Confira o ícone na bandeja.", false);
                    return;
                }

                var autoStart = new WindowsAutoStartService(destination);
                try
                {
                    if (autoStart.IsRegistered() && !autoStart.IsEnabled()) autoStart.SetEnabled(true);
                }
                catch (InvalidOperationException)
                {
                    form.Finish("Atualização concluída. Para iniciar com o Windows, confira a opção no menu da bandeja.", true);
                    return;
                }
                form.Finish((updating ? "Atualização concluída" : "Instalação concluída") +
                    $". Versão {AgentUpdates.CurrentVersion} em execução.", true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or OperationCanceledException or System.ComponentModel.Win32Exception)
            {
                form.Finish("Não foi possível concluir. Confira se o agente foi fechado e execute o pacote novamente.", false);
            }
            finally { installLock.ReleaseMutex(); }
        };
        Application.Run(form);
    }

    internal static bool IsDowngrade(string? installed, string incoming)
    {
        if (installed == null || !Version.TryParse(installed.Split('-')[0], out var oldVersion) ||
            !Version.TryParse(incoming.Split('-')[0], out var newVersion)) return false;
        if (newVersion != oldVersion) return newVersion < oldVersion;
        var oldCandidate = installed.Split("-rc.", 2, StringSplitOptions.None);
        var newCandidate = incoming.Split("-rc.", 2, StringSplitOptions.None);
        if (newCandidate.Length == 1) return false;
        if (oldCandidate.Length == 1) return true;
        return int.TryParse(oldCandidate[1], out var oldNumber) &&
            int.TryParse(newCandidate[1], out var newNumber) && newNumber < oldNumber;
    }

    internal static string ReadyEvent(string id) => @"Local\RestopdvPrintAgent_Ready_" + id;

    internal static void InstallFile(string source, string destination)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var staged = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(source, staged);
            if (File.Exists(destination))
                File.Replace(staged, destination, destination + ".previous");
            else
                File.Move(staged, destination);
        }
        finally { AgentUpdates.TryDelete(staged); }
    }

    private static void RestorePrevious(string destination, bool installed)
    {
        using var agentLock = new MutexSingleInstanceManager();
        if (!agentLock.TryAcquire()) return;
        if (installed && File.Exists(destination + ".previous"))
            File.Replace(destination + ".previous", destination, null);
        else if (!installed)
            AgentUpdates.TryDelete(destination);
    }
}
