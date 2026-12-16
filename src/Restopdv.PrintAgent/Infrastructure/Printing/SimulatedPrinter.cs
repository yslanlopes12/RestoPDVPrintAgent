using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;
using Restopdv.PrintAgent.Infrastructure.Connection;

namespace Restopdv.PrintAgent.Infrastructure.Printing;

internal sealed class SimulatedPrinter(string output) : IPrinterDiscovery, ILocalDocumentPrinter
{
    internal const string Name = "RestôPDV — Impressora de teste";

    public IReadOnlyList<PrinterInfo> GetInstalledPrinters() => [new() { Name = Name, IsValid = true }];
    public PrinterInfo? GetDefaultPrinter() => null;
    public PrinterInfo? RefreshPrinter(string name) => name == Name ? GetInstalledPrinters()[0] : null;

    public Task<PrintResult> PrintLocalAsync(string printer, IReadOnlyList<ProductionLine> lines, int paper, CancellationToken ct) =>
        Task.Run(() => Save(printer, lines, paper, ct), ct);

    private PrintResult Save(string printer, IReadOnlyList<ProductionLine> lines, int paper, CancellationToken ct)
    {
        if (RefreshPrinter(printer) == null || paper is not (58 or 80)) return PrintResult.Fail("Impressora de teste inválida.");
        var id = Guid.NewGuid().ToString("N");
        var staging = Path.Combine(output, id + ".tmp");
        Directory.CreateDirectory(staging);
        try
        {
            WindowsGraphicsPrinterTransport.SaveSimulatedReceipt(staging, lines, paper, ct);
            ct.ThrowIfCancellationRequested();
            Directory.Move(staging, Path.Combine(output, id));
            return PrintResult.Ok(id, lines.Sum(line => line.Text.Length));
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
        }
    }
}
