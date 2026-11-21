using Microsoft.Extensions.Logging;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;

namespace Restopdv.PrintAgent.Infrastructure.Printing;

public class WindowsPrinterDiscovery : IPrinterDiscovery
{
    private readonly IWindowsPrinterCatalog _catalog;
    private readonly ILogService? _log;
    public WindowsPrinterDiscovery() : this(new WindowsPrinterCatalog(), null) { }
    public WindowsPrinterDiscovery(ILogService log) : this(new WindowsPrinterCatalog(log), log) { }
    internal WindowsPrinterDiscovery(IWindowsPrinterCatalog catalog, ILogService? log) { _catalog = catalog; _log = log; }
    public IReadOnlyList<PrinterInfo> GetInstalledPrinters()
    {
        _log?.Log(LogLevel.Debug, "PrinterDiscovery: consulta iniciada");
        try
        {
            var names = _catalog.Names();
            var defaultName = string.Empty;
            try { defaultName = _catalog.DefaultName(); }
            catch (Exception ex) { _log?.Log(LogLevel.Warning, "PrinterDiscovery: padrão do Windows não pôde ser consultado", ex); }
            var printers = new List<PrinterInfo>();
            foreach (var name in names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                PrinterInfo info;
                try { info = _catalog.Read(name); }
                catch (Exception ex)
                {
                    _log?.Log(LogLevel.Warning, $"PrinterDiscovery: falha nos metadados da fila {name}; mantendo-a na lista", ex);
                    info = new PrinterInfo { Name = name, DisplayName = name, IsValid = false };
                }
                info.IsDefault = string.Equals(name, defaultName, StringComparison.OrdinalIgnoreCase);
                printers.Add(info);
            }
            _log?.Log(LogLevel.Information, $"PrinterDiscovery: {printers.Count} impressora(s) encontrada(s)");
            return printers;
        }
        catch (Exception ex)
        {
            _log?.Log(LogLevel.Error, "PrinterDiscovery: falha na enumeração do Windows", ex);
            throw new InvalidOperationException("Não foi possível consultar as impressoras do Windows.", ex);
        }
    }
    public PrinterInfo? GetDefaultPrinter() => GetInstalledPrinters().FirstOrDefault(p => p.IsDefault);
    public PrinterInfo? RefreshPrinter(string name) => GetInstalledPrinters().FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
}
