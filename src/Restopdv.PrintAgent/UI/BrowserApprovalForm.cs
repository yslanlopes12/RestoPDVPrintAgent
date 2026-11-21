using Restopdv.PrintAgent.Core.Interfaces;
namespace Restopdv.PrintAgent.UI;

internal sealed class BrowserApprovalForm : Form
{
    private readonly ComboBox _printers = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top, Height = 34 };
    private readonly Button _allow = new() { Text = "Permitir e conectar", AutoSize = true, Enabled = false, Padding = new Padding(12, 7, 12, 7) };
    internal string? SelectedPrinter => DialogResult == DialogResult.OK ? _printers.SelectedItem as string : null;
    internal BrowserApprovalForm(string origin, string restaurant, string scope, IPrinterDiscovery discovery)
    {
        Text = "RestôPDV — Autorizar navegador"; StartPosition = FormStartPosition.CenterScreen; TopMost = true;
        AutoScaleMode = AutoScaleMode.Dpi; Font = new Font("Segoe UI", 10); ClientSize = new Size(610, 400); MinimumSize = new Size(500, 380);
        BackColor = Color.White;
        var body = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(22) };
        Label Label(string text) => new() { Text = text, AutoSize = true, MaximumSize = new Size(550, 0), Margin = new Padding(0, 0, 0, 14) };
        body.Controls.Add(Label("Conectar o App à impressora deste computador"));
        body.Controls.Add(Label("Site: " + origin + "\nRestaurante informado pelo App: " + restaurant + "\nConta: " + scope));
        body.Controls.Add(Label("Permita somente se você acabou de clicar em Conectar no App. O site poderá imprimir nesta impressora por até 30 dias, enquanto o agente estiver aberto. Isso não concede permissões na API do restaurante."));
        _printers.Width = 530; body.Controls.Add(_printers);
        var feedback = Label("Buscando impressoras físicas no Windows…"); body.Controls.Add(feedback);
        var actions = new FlowLayoutPanel { AutoSize = true };
        var deny = new Button { Text = "Não permitir", AutoSize = true, Padding = new Padding(12, 7, 12, 7), DialogResult = DialogResult.Cancel };
        _allow.Click += (_, _) => { if (_printers.SelectedIndex >= 0) { DialogResult = DialogResult.OK; Close(); } };
        _printers.SelectedIndexChanged += (_, _) => _allow.Enabled = _printers.SelectedIndex >= 0;
        actions.Controls.Add(deny); actions.Controls.Add(_allow); body.Controls.Add(actions); Controls.Add(body); CancelButton = deny;
        Shown += async (_, _) =>
        {
            try
            {
                var names = await Task.Run(() => discovery.GetInstalledPrinters().Where(p => p.IsValid && !p.IsVirtual).Select(p => p.Name).ToArray());
                if (IsDisposed || Disposing) return;
                _printers.Items.AddRange(names); _printers.SelectedIndex = -1;
                feedback.Text = names.Length == 0 ? "Nenhuma impressora física disponível. Confira o driver no Windows." : "Escolha a impressora física que deseja usar. Não há escolha automática da principal.";
            }
            catch { if (!IsDisposed && !Disposing) feedback.Text = "Não foi possível consultar as impressoras. Confira o Windows e tente novamente."; }
        };
    }
}
