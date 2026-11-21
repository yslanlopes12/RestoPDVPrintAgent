using System.Drawing.Printing;
using Microsoft.Extensions.Logging;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;

namespace Restopdv.PrintAgent.Infrastructure.Printing;

/// <summary>
/// Descoberta de impressoras instaladas no Windows
/// </summary>
public class WindowsPrinterDiscovery : IPrinterDiscovery
{
    private readonly ILogger<WindowsPrinterDiscovery> _logger;

    public WindowsPrinterDiscovery(ILogger<WindowsPrinterDiscovery> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public IReadOnlyList<PrinterInfo> GetInstalledPrinters()
    {
        var printers = new List<PrinterInfo>();

        try
        {
            foreach (string printerName in PrinterSettings.InstalledPrinters)
            {
                try
                {
                    var settings = new PrinterSettings { PrinterName = printerName };
                    if (!settings.IsValid)
                        continue;

                    var defaultPrinterName = new PrinterSettings().PrinterName;
                    
                    var info = new PrinterInfo
                    {
                        Name = printerName,
                        IsDefault = string.Equals(printerName, defaultPrinterName, StringComparison.OrdinalIgnoreCase),
                        DriverName = "Driver do Windows",
                        PortName = "Porta padrão",
                        IsNetwork = false,
                        IsShared = false,
                        PaperSize = GetPaperSizeInfo(settings)
                    };

                    printers.Add(info);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Erro ao obter informações da impressora {Printer}", printerName);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erro ao enumerar impressoras");
        }

        return printers;
    }

    public PrinterInfo? GetDefaultPrinter()
    {
        try
        {
            var defaultName = new PrinterSettings().PrinterName;
            return GetInstalledPrinters().FirstOrDefault(p => string.Equals(p.Name, defaultName, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return null;
        }
    }

    public PrinterInfo? FindPos80Printer()
    {
        var printers = GetInstalledPrinters();

        // Procura por POS-80, Elgin, Epson, Bematech, etc.
        var posKeywords = new[] { "POS-80", "POS 80", "ELGIN", "EPSON", "BEMATECH", "DARUMA", "GERTEC", "SWEDA", "NONFISCAL", "TERMICA", "TERMICO" };

        foreach (var printer in printers)
        {
            var upperName = printer.Name.ToUpperInvariant();
            if (posKeywords.Any(k => upperName.Contains(k)))
            {
                _logger.LogInformation("POS-80 detectada: {Printer}", printer.Name);
                return printer;
            }

            // Verifica porta USB
            if (upperName.Contains("USB") || upperName.Contains("VIRTUAL"))
            {
                _logger.LogInformation("Possível POS-80 em porta USB: {Printer}", printer.Name);
                return printer;
            }
        }

        _logger.LogWarning("POS-80 não encontrada automaticamente. Impressoras disponíveis: {Printers}", 
            string.Join(", ", printers.Select(p => p.Name)));

        return null;
    }

    private static PaperSizeInfo GetPaperSizeInfo(PrinterSettings settings)
    {
        try
        {
            var paperSize = settings.DefaultPageSettings.PaperSize;
            return new PaperSizeInfo
            {
                Name = paperSize.PaperName,
                WidthMicrometers = paperSize.Width * 2540 / 100, // 1/100 inch para micrometers
                HeightMicrometers = paperSize.Height * 2540 / 100,
                WidthInches = paperSize.Width / 100,
                HeightInches = paperSize.Height / 100
            };
        }
        catch
        {
            return new PaperSizeInfo();
        }
    }
}