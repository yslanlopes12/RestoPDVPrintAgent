using System.Drawing;
using System.Drawing.Printing;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;

namespace Restopdv.PrintAgent.Infrastructure.Printing;

/// <summary>
/// Transporte de impressão gráfica usando driver Windows (System.Drawing.Printing)
/// Preserva exatamente o mecanismo validado no PoC
/// </summary>
public partial class WindowsGraphicsPrinterTransport : IPrinterTransport, IJobPrinterTransport, Restopdv.PrintAgent.Infrastructure.Connection.ILocalDocumentPrinter
{
    public bool IsReady(string printerName)
    {
        try
        {
            var settings = new PrinterSettings { PrinterName = printerName };
            return settings.IsValid;
        }
        catch
        {
            return false;
        }
    }

    public async Task<PrintResult> PrintTestPageAsync(string printerName, CancellationToken cancellationToken = default)
    {
        return await SendSequentially(printerName,() => PrintTestPage(printerName),cancellationToken);
    }

    public PrinterInfo? GetPrinterInfo(string printerName)
    {
        try
        {
            var settings = new PrinterSettings { PrinterName = printerName };
            if (!settings.IsValid) return null;

            var defaultPrinter = new PrinterSettings().PrinterName;
            var paperSizes = settings.PaperSizes.Cast<PaperSize>().Select(ps => ps.PaperName).ToList();

            return new PrinterInfo
            {
                Name = printerName,
                DisplayName = printerName,
                IsDefault = string.Equals(printerName, defaultPrinter, StringComparison.OrdinalIgnoreCase),
                IsValid = true,
                PaperSize = settings.DefaultPageSettings.PaperSize.PaperName,
                DpiX = settings.DefaultPageSettings.PrinterResolution?.X ?? 0,
                DpiY = settings.DefaultPageSettings.PrinterResolution?.Y ?? 0,
                AvailablePaperSizes = paperSizes
            };
        }
        catch
        {
            return null;
        }
    }

    private PrintResult PrintTestPage(string printerName)
    {
        var settings = new PrinterSettings { PrinterName = printerName };
        if (!settings.IsValid)
            return PrintResult.Fail($"Impressora inválida: {printerName}");

        var doc = CreateGraphicsDocument(settings);

        string jobId = "";
        int bytesEstimate = 0;

        doc.PrintPage += (_, e) =>
        {
            var g = e.Graphics;
            g.PageUnit = GraphicsUnit.Millimeter;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;

            var fontRegular = new Font("Consolas", 3.5f, FontStyle.Regular, GraphicsUnit.Millimeter);
            var fontBold = new Font("Consolas", 3.5f, FontStyle.Bold, GraphicsUnit.Millimeter);

            float y = 2f;
            float lineH = 4.5f;
            float pageW = e.PageBounds.Width / g.DpiX * 25.4f;
            float printableW = pageW - 4f;
            float charW = g.MeasureString("M", fontRegular).Width / g.DpiX * 25.4f;
            int cols = (int)(printableW / charW);

            void Draw(string text, float yPos, Font font, Brush brush, bool center = false, float xOffset = 2f)
            {
                float x = xOffset;
                if (center)
                {
                    var w = g.MeasureString(text, font).Width / g.DpiX * 25.4f;
                    x = (pageW - w) / 2;
                }
                g.DrawString(text, font, brush, x, yPos);
            }

            void DrawLine(float yPos) => Draw(new string('-', cols), yPos, fontRegular, Brushes.Black);

            // Cabeçalho
            Draw("====================================", y, fontBold, Brushes.Black, true); y += lineH;
            Draw("           RESTÔPDV           ", y, fontBold, Brushes.Black, true); y += lineH;
            Draw("      TESTE DE IMPRESSÃO      ", y, fontBold, Brushes.Black, true); y += lineH;
            Draw("====================================", y, fontBold, Brushes.Black, true); y += lineH * 1.5f;

            Draw($"Data: {DateTime.Now:dd/MM/yyyy HH:mm}", y, fontRegular, Brushes.Black); y += lineH;
            Draw($"Impressora: {printerName}", y, fontRegular, Brushes.Black); y += lineH * 1.5f;

            DrawLine(y); y += lineH;

            // Tabela
            Draw("PRODUTO              QTD   VALOR", y, fontBold, Brushes.Black); y += lineH;
            DrawLine(y); y += lineH;

            var items = new[]
            {
                ("X-Burger", 2, 25.00m),
                ("Batata Frita", 1, 12.00m),
                ("Refrigerante", 1, 8.00m)
            };

            foreach (var (name, qty, price) in items)
            {
                var line = $"{name,-20} {qty,3}   {price,6:F2}";
                Draw(line, y, fontRegular, Brushes.Black);
                y += lineH;
            }

            DrawLine(y); y += lineH;

            decimal total = 45.00m;
            Draw($"TOTAL:                    {total,6:F2}", y, fontBold, Brushes.Black); y += lineH;
            DrawLine(y); y += lineH * 1.5f;

            Draw("CLIENTE:", y, fontBold, Brushes.Black); y += lineH;
            Draw("JOÃO DA SILVA", y, fontRegular, Brushes.Black); y += lineH * 1.5f;

            Draw("Observações:", y, fontBold, Brushes.Black); y += lineH;
            Draw("Sem cebola.", y, fontRegular, Brushes.Black); y += lineH;
            Draw("Adicionar queijo.", y, fontRegular, Brushes.Black); y += lineH * 1.5f;

            DrawLine(y); y += lineH;
            Draw("====================================", y, fontBold, Brushes.Black, true); y += lineH;
            Draw("       FIM DO TESTE           ", y, fontBold, Brushes.Black, true); y += lineH;
            Draw("====================================", y, fontBold, Brushes.Black, true);

            // Estima bytes
            var sb = new System.Text.StringBuilder();
            foreach (var (name, qty, price) in items)
                sb.AppendLine($"{name} x{qty} = {price:F2}");
            bytesEstimate = System.Text.Encoding.UTF8.GetByteCount(sb.ToString()) + 500;

            e.HasMorePages = false;
        };

        try
        {
            doc.Print();
            jobId = Guid.NewGuid().ToString()[..8].ToUpper();
            return PrintResult.Ok(jobId, bytesEstimate);
        }
        catch (Exception ex)
        {
            return PrintResult.Fail(ex.Message);
        }
        finally
        {
            doc.Dispose();
        }
    }
}
