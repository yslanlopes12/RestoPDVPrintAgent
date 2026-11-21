using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace Restopdv.PrintAgent.UI;

/// <summary>
/// Janela Sobre
/// </summary>
public class AboutForm : Form
{
    public AboutForm()
    {
        InitializeComponent();
    }

    private void InitializeComponent()
    {
        Text = "Sobre RestôPDV Print Agent";
        Size = new Size(400, 350);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        Font = new Font("Segoe UI", 9f);
        BackColor = Color.White;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(30),
            ColumnCount = 1,
            RowCount = 5
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 80));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 80));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        Controls.Add(layout);

        // Logo/Título
        var lblTitle = new Label
        {
            Text = "RestôPDV Print Agent",
            Font = new Font("Segoe UI", 18f, FontStyle.Bold),
            ForeColor = Color.FromArgb(0x72, 0x12, 0x76),
            AutoSize = true,
            TextAlign = ContentAlignment.MiddleCenter,
            Dock = DockStyle.Fill
        };
        layout.Controls.Add(lblTitle, 0, 0);

        // Versão
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0";
        var lblVersion = new Label
        {
            Text = $"Versão {version}",
            Font = new Font("Segoe UI", 10f),
            ForeColor = Color.Gray,
            AutoSize = true,
            TextAlign = ContentAlignment.MiddleCenter,
            Dock = DockStyle.Fill
        };
        layout.Controls.Add(lblVersion, 0, 1);

        // Descrição
        var lblDesc = new Label
        {
            Text = "Agente de impressão silenciosa para Windows\nImpressão gráfica via driver nativo\nCompatível com POS-80 USB e outras impressoras térmicas",
            Font = new Font("Segoe UI", 9f),
            ForeColor = Color.FromArgb(0x55, 0x55, 0x55),
            AutoSize = true,
            TextAlign = ContentAlignment.MiddleCenter,
            Dock = DockStyle.Fill
        };
        layout.Controls.Add(lblDesc, 0, 2);

        // Links
        var linkPanel = new Panel { Dock = DockStyle.Fill };
        var lblGitHub = new LinkLabel
        {
            Text = "RestôPDV SaaS Platform",
            Font = new Font("Segoe UI", 9f),
            LinkColor = Color.FromArgb(0x72, 0x12, 0x76),
            AutoSize = true,
            Location = new Point(0, 10)
        };
        linkPanel.Controls.Add(lblGitHub);
        layout.Controls.Add(linkPanel, 0, 3);

        // Botão OK
        var btnOk = new Button
        {
            Text = "OK",
            AutoSize = true,
            DialogResult = DialogResult.OK,
            BackColor = Color.FromArgb(0x72, 0x12, 0x76),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Anchor = AnchorStyles.None
        };
        btnOk.FlatAppearance.BorderSize = 0;
        var btnPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        btnPanel.Controls.Add(btnOk);
        layout.Controls.Add(btnPanel, 0, 4);

        AcceptButton = btnOk;
    }
}