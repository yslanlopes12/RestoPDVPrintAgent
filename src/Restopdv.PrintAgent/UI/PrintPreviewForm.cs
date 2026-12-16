using Restopdv.PrintAgent.Core.Models;
using Restopdv.PrintAgent.Infrastructure.Printing;

namespace Restopdv.PrintAgent.UI;

internal sealed class PrintPreviewForm : Form
{
    private static readonly ProductionLine[] Sample =
    [
        new("RESTÔPDV · TESTE", Bold: true, Center: true),
        new("COMPROVANTE FICTÍCIO", Center: true),
        new("--------------------------------"),
        new("Pedido #0015"),
        new("1x Hambúrguer artesanal"),
        new("R$ 25,00", Right: true),
        new("1x Suco de laranja"),
        new("R$ 8,00", Right: true),
        new("--------------------------------"),
        new("TOTAL R$ 33,00", Bold: true, Right: true),
        new("Pagamento: Pix"),
        new("Obrigado pela preferência!", Center: true)
    ];

    internal PrintPreviewForm()
    {
        Text = "RestôPDV — Prévia de impressão";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(440, 520);
        MinimumSize = new Size(380, 410);
        AutoScaleMode = AutoScaleMode.Dpi;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(12) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var controls = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        var paper = new ComboBox { AccessibleName = "Largura da bobina", DropDownStyle = ComboBoxStyle.DropDownList, Width = 100 };
        paper.Items.AddRange(["58 mm", "80 mm"]);
        var close = new Button { Text = "Fechar", DialogResult = DialogResult.Cancel, AutoSize = true };
        controls.Controls.Add(new Label { Text = "Bobina", AutoSize = true, Margin = new Padding(0, 8, 6, 0) });
        controls.Controls.Add(paper);
        controls.Controls.Add(close);
        CancelButton = close;

        var image = new PictureBox
        {
            AccessibleName = "Prévia do comprovante fictício",
            AccessibleDescription = string.Join(Environment.NewLine, Sample.Select(line => line.Text)),
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = SystemColors.ControlDark
        };
        var detail = new Label
        {
            Text = "Simulação local. A área útil e as margens variam conforme o driver.",
            AutoSize = true,
            Dock = DockStyle.Fill,
            Padding = new Padding(0, 8, 0, 0)
        };
        layout.Controls.Add(controls, 0, 0);
        layout.Controls.Add(image, 0, 1);
        layout.Controls.Add(detail, 0, 2);
        Controls.Add(layout);

        paper.SelectedIndexChanged += (_, _) =>
        {
            var preview = WindowsGraphicsPrinterTransport.RenderReceiptPreview(Sample, paper.SelectedIndex == 0 ? 58 : 80);
            var previous = image.Image;
            image.Image = preview;
            previous?.Dispose();
        };
        Disposed += (_, _) => image.Image?.Dispose();
        paper.SelectedIndex = 1;
        ActiveControl = paper;
    }
}
