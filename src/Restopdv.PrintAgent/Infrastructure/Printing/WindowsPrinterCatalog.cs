using System.ComponentModel;
using System.Drawing.Printing;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;

namespace Restopdv.PrintAgent.Infrastructure.Printing;

internal interface IWindowsPrinterCatalog
{
    IReadOnlyList<string> Names();
    string DefaultName();
    PrinterInfo Read(string name);
}

/// <summary>Consulta filas e metadados do Windows fora da UI Thread.</summary>
internal sealed class WindowsPrinterCatalog : IWindowsPrinterCatalog
{
    private readonly ILogService? _log;
    internal WindowsPrinterCatalog(ILogService? log = null) { _log = log; }
    public IReadOnlyList<string> Names() => PrinterSettings.InstalledPrinters.Cast<string>().ToArray();
    public string DefaultName() => new PrinterSettings().PrinterName;
    public PrinterInfo Read(string name)
    {
        var settings = new PrinterSettings { PrinterName = name };
        var info = new PrinterInfo { Name = name, DisplayName = name, IsValid = settings.IsValid };
        if (!info.IsValid) return info;
        try { info.AvailablePaperSizes = settings.PaperSizes.Cast<PaperSize>().Select(p => p.PaperName).ToList(); }
        catch (Exception ex) { _log?.Log(LogLevel.Warning, $"PrinterDiscovery: papéis não consultados em {name}", ex); }
        try
        {
            info.PaperSize = settings.DefaultPageSettings.PaperSize.PaperName;
            info.DpiX = settings.DefaultPageSettings.PrinterResolution?.X ?? 0;
            info.DpiY = settings.DefaultPageSettings.PrinterResolution?.Y ?? 0;
        }
        catch (Exception ex) { _log?.Log(LogLevel.Warning, $"PrinterDiscovery: resolução não consultada em {name}", ex); }
        // Sem metadados confiáveis não habilitar teste: uma fila virtual poderia abrir diálogo.
        // A descoberta preserva a fila na lista como indisponível e registra a exceção.
        var native = ReadNative(name);
        ApplyNative(info, native.Driver, native.Port, native.Status, native.Attributes);
        return info;
    }

    internal static void ApplyNative(PrinterInfo info, string driver, string port, uint status, uint attributes)
    {
        info.DriverName = driver;
        info.IsVirtual = port.Equals("PORTPROMPT:", StringComparison.OrdinalIgnoreCase)
            || port.Equals("FILE:", StringComparison.OrdinalIgnoreCase)
            || driver.Equals("Microsoft Print To PDF", StringComparison.OrdinalIgnoreCase)
            || driver.StartsWith("Microsoft XPS Document Writer", StringComparison.OrdinalIgnoreCase);
        // Flags OFFLINE e WORK_OFFLINE são estados explícitos do spooler, não inferências do nome.
        if ((status & 0x80) != 0 || (attributes & 0x400) != 0) info.IsValid = false;
    }

    // Driver/porta são consultados no spooler, nunca adivinhados pelo nome editável da fila.
    private static (string Driver, string Port, uint Status, uint Attributes) ReadNative(string name)
    {
        if (!OpenPrinter(name, out var handle, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            GetPrinter(handle, 2, IntPtr.Zero, 0, out var needed);
            if (needed == 0 || needed > 4 * 1024 * 1024) throw new InvalidDataException("Metadados do spooler inválidos.");
            var buffer = Marshal.AllocHGlobal((int)needed);
            try
            {
                if (!GetPrinter(handle, 2, buffer, needed, out _)) throw new Win32Exception(Marshal.GetLastWin32Error());
                var info = Marshal.PtrToStructure<PrinterInfo2>(buffer);
                return (info.DriverName ?? string.Empty, info.PortName ?? string.Empty, info.Status, info.Attributes);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        finally { ClosePrinter(handle); }
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PrinterInfo2
    {
        public string? ServerName, PrinterName, ShareName, PortName, DriverName, Comment, Location;
        public IntPtr DevMode;
        public string? SeparatorFile, PrintProcessor, DataType, Parameters;
        public IntPtr SecurityDescriptor;
        public uint Attributes, Priority, DefaultPriority, StartTime, UntilTime, Status, Jobs, AveragePagesPerMinute;
    }
    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool OpenPrinter(string name, out IntPtr handle, IntPtr defaults);
    [DllImport("winspool.drv", EntryPoint = "GetPrinterW", SetLastError = true)]
    private static extern bool GetPrinter(IntPtr handle, uint level, IntPtr buffer, uint size, out uint needed);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr handle);
}
