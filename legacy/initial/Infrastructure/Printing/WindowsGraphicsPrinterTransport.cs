using System.Drawing;
using System.Drawing.Printing;
using Microsoft.Extensions.Logging;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;

namespace Restopdv.PrintAgent.Infrastructure.Printing;

/// <summary>
/// Transporte de impressão gráfica usando o driver do Windows (System.Drawing.Printing)
/// </summary>
public class WindowsGraphicsPrinterTransport : IPrinterTransport
{
    private readonly ILogger<WindowsGraphicsPrinterTransport> _logger;
    private readonly string _printerName;
    private readonly PrintDocument _printDocument;
    private PrintJob? _currentJob;
    private readonly float _pageWidthMm = 80f; // Largura padrão 80mm
    private readonly float _marginMm = 2f;
    private Font _fontRegular = null!;
    private Font _fontBold = null!;
    private Font _fontSmall = null!;

    public string PrinterName => _printerName;

    public WindowsGraphicsPrinterTransport(string printerName, ILogger<WindowsGraphicsPrinterTransport> logger)
    {
        _printerName = printerName ?? throw new ArgumentNullException(nameof(printerName));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        _printDocument = new PrintDocument
        {
            PrinterSettings = { PrinterName = _printerName },
            DefaultPageSettings = new PageSettings
            {
                Margins = new Margins(0, 0, 0, 0)
            },
            PrintController = new StandardPrintController() // Sem diálogo de progresso
        };

        _printDocument.PrintPage += OnPrintPage;
        _printDocument.BeginPrint += OnBeginPrint;
        _printDocument.EndPrint += OnEndPrint;
    }

    public bool IsReady()
    {
        try
        {
            // Verifica se a impressora existe e está acessível
            var settings = new PrinterSettings { PrinterName = _printerName };
            var defaultPrinterName = new PrinterSettings().PrinterName;
            var isDefault = string.Equals(_printerName, defaultPrinterName, StringComparison.OrdinalIgnoreCase);
            return settings.IsValid && (isDefault || IsPrinterInstalled(_printerName));
        }
        catch
        {
            return false;
        }
    }

    private static bool IsPrinterInstalled(string printerName)
    {
        foreach (string printer in PrinterSettings.InstalledPrinters)
        {
            if (string.Equals(printer, printerName, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public async Task<PrintResult> PrintGraphicAsync(PrintJob job, CancellationToken cancellationToken = default)
    {
        _currentJob = job ?? throw new ArgumentNullException(nameof(job));

        try
        {
            _logger.LogInformation("Iniciando impressão gráfica para trabalho {JobId} na impressora {Printer}", job.Id, _printerName);

            // Configura documento
            ConfigurePageSettings();

            // Prepara fontes
            PrepareFonts();

            // Executa impressão (síncrono, mas roda em thread pool)
            await Task.Run(() =>
            {
                _printDocument.Print();
            }, cancellationToken);

            _logger.LogInformation("Impressão gráfica concluída para trabalho {JobId}", job.Id);
            return PrintResult.Ok(0, _printerName); // Bytes não aplicável para impressão gráfica
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erro na impressão gráfica para trabalho {JobId}", job.Id);
            return PrintResult.Fail(ex.Message, _printerName);
        }
        finally
        {
            _currentJob = null;
        }
    }

    private void ConfigurePageSettings()
    {
        // Tenta configurar papel 80mm contínuo
        var paperSize = new PaperSize("POS-80 Roll", (int)(_pageWidthMm * 100 / 25.4 * 100), 1169); // 80mm x ~116.9mm (A4 height como fallback)
        paperSize.RawKind = (int)PaperKind.Custom;

        _printDocument.DefaultPageSettings.PaperSize = paperSize;
        _printDocument.DefaultPageSettings.Margins = new Margins(
            (int)(_marginMm * 100 / 25.4 * 100),
            (int)(_marginMm * 100 / 25.4 * 100),
            0,
            0
        );
        _printDocument.DefaultPageSettings.Landscape = false;
    }

    private void PrepareFonts()
    {
        try
        {
            // Tenta usar Consolas ou fonte monoespaçada similar
            var fontFamily = FontFamily.Families.FirstOrDefault(f => f.Name.Contains("Consola")) 
                          ?? FontFamily.Families.FirstOrDefault(f => f.Name.Contains("Courier"))
                          ?? FontFamily.GenericMonospace;

            _fontRegular = new Font(fontFamily, 9f, FontStyle.Regular, GraphicsUnit.Point);
            _fontBold = new Font(fontFamily, 9f, FontStyle.Bold, GraphicsUnit.Point);
            _fontSmall = new Font(fontFamily, 7f, FontStyle.Regular, GraphicsUnit.Point);
        }
        catch
        {
            _fontRegular = new Font(FontFamily.GenericMonospace, 9f, FontStyle.Regular, GraphicsUnit.Point);
            _fontBold = new Font(FontFamily.GenericMonospace, 9f, FontStyle.Bold, GraphicsUnit.Point);
            _fontSmall = new Font(FontFamily.GenericMonospace, 7f, FontStyle.Regular, GraphicsUnit.Point);
        }
    }

    private void OnBeginPrint(object sender, PrintEventArgs e)
    {
        _logger.LogDebug("Iniciando impressão para {Printer}", _printerName);
    }

    private void OnEndPrint(object sender, PrintEventArgs e)
    {
        _logger.LogDebug("Impressão finalizada para {Printer}", _printerName);
    }

    private void OnPrintPage(object sender, PrintPageEventArgs e)
    {
        if (_currentJob == null) return;

        var graphics = e.Graphics;
        graphics.PageUnit = GraphicsUnit.Millimeter;
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;

        var doc = _currentJob.Documento;
        var pageWidth = e.PageBounds.Width; // em pixels
        var pageHeight = e.PageBounds.Height;
        var dpiX = graphics.DpiX;
        var dpiY = graphics.DpiY;

        // Converte para mm
        var widthMm = pageWidth / dpiX * 25.4f;
        var heightMm = pageHeight / dpiY * 25.4f;
        var printableWidthMm = widthMm - 2 * _marginMm;

        var yPos = _marginMm; // Posição Y inicial em mm
        var lineHeight = 4f; // Altura da linha em mm
        var charWidth = 2.1f; // Largura aproximada de caractere em mm (fonte 9pt monoespaçada)

        // Função auxiliar para desenhar texto
        void DrawText(string text, float y, Font font, Brush brush, bool center = false, bool bold = false)
        {
            var x = _marginMm;
            if (center)
            {
                var textWidth = graphics.MeasureString(text, font).Width / dpiX * 25.4f;
                x = (widthMm - textWidth) / 2;
            }
            graphics.DrawString(text, font, brush, x, y);
        }

        // Cabeçalho
        DrawText(doc.Restaurante, yPos, _fontBold, Brushes.Black, center: true);
        yPos += lineHeight + 1;

        if (doc.SegundaVia)
        {
            DrawText("SEGUNDA VIA (2ª VIA)", yPos, _fontBold, Brushes.Black, center: true);
            yPos += lineHeight + 1;
        }

        var titulo = doc.Cancelamento ? "CANCELAMENTO - AVISAR A COZINHA" : "COMANDA DE PRODUÇÃO";
        DrawText(titulo, yPos, _fontBold, Brushes.Black, center: true);
        yPos += lineHeight + 1;

        // Divisor
        DrawText(new string('-', (int)(printableWidthMm / charWidth)), yPos, _fontRegular, Brushes.Black);
        yPos += lineHeight;

        // Informações do documento
        DrawText(doc.Identificador, yPos, _fontRegular, Brushes.Black);
        yPos += lineHeight;
        DrawText($"Número: {doc.Numero}", yPos, _fontRegular, Brushes.Black);
        yPos += lineHeight;
        DrawText($"Origem: {doc.Origem}", yPos, _fontRegular, Brushes.Black);
        yPos += lineHeight;
        DrawText($"Referência: {doc.Referencia}", yPos, _fontRegular, Brushes.Black);
        yPos += lineHeight;
        DrawText($"Data: {doc.CriadoEm:dd/MM/yyyy HH:mm:ss}", yPos, _fontRegular, Brushes.Black);
        yPos += lineHeight;
        DrawText($"Operador: {doc.Operador}", yPos, _fontRegular, Brushes.Black);
        yPos += lineHeight;

        if (doc.Entrega != null)
        {
            DrawText(new string('-', (int)(printableWidthMm / charWidth)), yPos, _fontRegular, Brushes.Black);
            yPos += lineHeight;
            DrawText($"Entregar para: {doc.Entrega.Destinatario}", yPos, _fontRegular, Brushes.Black);
            yPos += lineHeight;
            DrawText(doc.Entrega.Endereco, yPos, _fontRegular, Brushes.Black);
            yPos += lineHeight;
            if (!string.IsNullOrEmpty(doc.Entrega.Referencia))
            {
                DrawText($"Referência de entrega: {doc.Entrega.Referencia}", yPos, _fontRegular, Brushes.Black);
                yPos += lineHeight;
            }
        }

        yPos += lineHeight / 2;
        DrawText(new string('-', (int)(printableWidthMm / charWidth)), yPos, _fontRegular, Brushes.Black);
        yPos += lineHeight;

        // Itens
        foreach (var item in doc.Itens)
        {
            DrawText($"{item.Quantidade}x {item.Nome}", yPos, _fontBold, Brushes.Black);
            yPos += lineHeight;
            if (!string.IsNullOrEmpty(item.Observacao))
            {
                DrawText($"  {item.Observacao}", yPos, _fontSmall, Brushes.Gray);
                yPos += lineHeight - 1;
            }
        }

        if (!string.IsNullOrEmpty(doc.Motivo))
        {
            DrawText(new string('-', (int)(printableWidthMm / charWidth)), yPos, _fontRegular, Brushes.Black);
            yPos += lineHeight;
            DrawText($"Motivo: {doc.Motivo}", yPos, _fontRegular, Brushes.Black);
            yPos += lineHeight;
        }

        // Rodapé
        yPos += lineHeight / 2;
        DrawText(new string('-', (int)(printableWidthMm / charWidth)), yPos, _fontRegular, Brushes.Black);
        yPos += lineHeight;

        var fim = doc.Cancelamento ? "FIM DO CANCELAMENTO" : "FIM DA COMANDA";
        DrawText(fim, yPos, _fontBold, Brushes.Black, center: true);

        // Verifica se precisa de mais páginas (não suportado neste MVP - uma página por trabalho)
        e.HasMorePages = false;
    }

    public async Task<PrintResult> PrintTestPageAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            _logger.LogInformation("Imprimindo página de teste na {Printer}", _printerName);

            var testJob = new PrintJob
            {
                Id = Guid.NewGuid(),
                Documento = new DocumentoProducao
                {
                    Restaurante = "RESTÔPDV",
                    Origem = "Print Agent",
                    Identificador = "TESTE DE IMPRESSÃO",
                    Numero = 0,
                    Referencia = "TESTE",
                    CriadoEm = DateTime.Now,
                    Operador = "Sistema",
                    Itens = new List<ItemProducao>
                    {
                        new() { Nome = "X-Burger", Quantidade = 2 },
                        new() { Nome = "Batata Frita", Quantidade = 1 },
                        new() { Nome = "Refrigerante", Quantidade = 3 }
                    },
                    Motivo = "Teste de impressão gráfica via Print Agent"
                }
            };

            return await PrintGraphicAsync(testJob, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erro na página de teste");
            return PrintResult.Fail(ex.Message, _printerName);
        }
    }

    public void Dispose()
    {
        _printDocument?.Dispose();
        _fontRegular?.Dispose();
        _fontBold?.Dispose();
        _fontSmall?.Dispose();
    }
}