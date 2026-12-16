using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using Restopdv.PrintAgent.Infrastructure.Printing;

namespace Restopdv.PrintAgent.UI;

internal sealed class Pos80TestForm : Form
{
    private readonly Label _status = new() { AutoSize = true, Dock = DockStyle.Fill };
    private readonly PictureBox _preview = new()
    {
        AccessibleName = "Imagem recebida da POS-80 de teste",
        Dock = DockStyle.Fill,
        SizeMode = PictureBoxSizeMode.Zoom,
        BackColor = SystemColors.ControlDark
    };
    private Pos80Capture? _capture;
    private readonly Button _reconnect = new() { Text = "Tentar novamente", Dock = DockStyle.Fill, Enabled = false };
    private int _received;
    private readonly CancellationTokenSource _lifetime = new();

    internal Pos80TestForm()
    {
        Text = "RestôPDV — POS-80 de teste";
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(520, 560);
        MinimumSize = new Size(380, 350);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(16) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        layout.Controls.Add(new Label
        {
            Text = "Selecione RestôPDV - POS-80 de teste no App e envie um comprovante fictício. Mantenha esta janela aberta.",
            AutoSize = true,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, 8)
        }, 0, 0);
        layout.Controls.Add(_status, 0, 1);
        layout.Controls.Add(_preview, 0, 2);

        var actions = new TableLayoutPanel { ColumnCount = 3, Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 0) };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26));
        var setup = new Button { Text = "Preparar fila", Dock = DockStyle.Fill };
        var close = new Button { Text = "Fechar", Dock = DockStyle.Fill, DialogResult = DialogResult.Cancel };
        actions.Controls.Add(setup, 0, 0);
        actions.Controls.Add(_reconnect, 1, 0);
        actions.Controls.Add(close, 2, 0);
        layout.Controls.Add(actions, 0, 3);
        Controls.Add(layout);
        CancelButton = close;

        Shown += (_, _) => StartCapture();
        _reconnect.Click += (_, _) => StartCapture();
        setup.Click += async (_, _) =>
        {
            setup.Enabled = false;
            try { await PrepareQueueAsync(_lifetime.Token); }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                if (!IsDisposed) _status.Text = "Não foi possível preparar a fila de teste neste Windows.";
            }
            finally { if (!IsDisposed) setup.Enabled = true; }
        };
        FormClosed += (_, _) =>
        {
            _lifetime.Cancel();
            _capture?.Dispose();
            _preview.Image?.Dispose();
        };
        Disposed += (_, _) => _lifetime.Dispose();
    }

    private async void StartCapture()
    {
        if (_capture != null) return;
        _reconnect.Enabled = false;
        try
        {
            _capture = new Pos80Capture();
            _status.Text = "Aguardando o primeiro comprovante.";
            await _capture.ReceiveAsync(ShowCaptureAsync, () =>
            {
                if (!IsDisposed && IsHandleCreated)
                    BeginInvoke(() => _status.Text = "Um envio foi interrompido. Confira a fila de teste e tente novamente.");
            });
        }
        catch (SocketException)
        {
            if (!IsDisposed)
            {
                _status.Text = "A prévia está desconectada. Feche o receptor externo da POS-80 e clique em Tentar novamente.";
                _reconnect.Enabled = true;
            }
        }
    }

    private async Task ShowCaptureAsync(int size, Bitmap? image)
    {
        var applied = false;
        try
        {
            await InvokeAsync(() =>
            {
                _preview.Image?.Dispose();
                _preview.Image = image;
                applied = true;
                _received++;
                _status.Text = image == null
                    ? $"Trabalho {_received} recebido ({size:N0} bytes). O driver enviou um formato sem prévia."
                    : $"Trabalho {_received} recebido às {DateTime.Now:HH:mm:ss} ({size:N0} bytes).";
            }, _lifetime.Token);
        }
        catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException) { }
        finally { if (!applied) image?.Dispose(); }
    }

    private async Task PrepareQueueAsync(CancellationToken cancellationToken)
    {
        _status.Text = "Verificando o driver e a fila de teste…";
        using var script = typeof(Pos80TestForm).Assembly.GetManifestResourceStream("Restopdv.PrintAgent.PrepararFilaPos80.ps1")
            ?? throw new InvalidOperationException("Script de preparação ausente.");
        using var reader = new StreamReader(script);
        var payload = Convert.ToBase64String(Encoding.Unicode.GetBytes(await reader.ReadToEndAsync(cancellationToken)));
        var options = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        options.ArgumentList.Add("-NoProfile");
        options.ArgumentList.Add("-NonInteractive");
        options.ArgumentList.Add("-EncodedCommand");
        options.ArgumentList.Add(payload);
        using var process = Process.Start(options) ?? throw new IOException("PowerShell indisponível.");
        var response = (await process.StandardOutput.ReadToEndAsync(cancellationToken)).Trim();
        await process.WaitForExitAsync(cancellationToken);
        if (!IsDisposed)
        {
            _status.Text = string.IsNullOrWhiteSpace(response) ? "O Windows não confirmou a preparação da fila." : response;
            _status.Text += _capture == null
                ? " A prévia está desconectada. Feche o receptor externo e clique em Tentar novamente."
                : " Receptor ativo. Aguardando a impressão do App.";
        }
    }
}
