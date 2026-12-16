using System.Collections.Concurrent;
using System.Drawing.Printing;
using Restopdv.PrintAgent.Core.Models;
using Restopdv.PrintAgent.Infrastructure.Connection;
namespace Restopdv.PrintAgent.Infrastructure.Printing;

public partial class WindowsGraphicsPrinterTransport
{
    private static readonly ConcurrentDictionary<string,SemaphoreSlim> PrinterGates=new(StringComparer.OrdinalIgnoreCase);
    private static async Task<PrintResult> SendSequentially(string printer,Func<PrintResult> print,CancellationToken ct)
    {
        var gate=PrinterGates.GetOrAdd(printer,_=>new(1,1)); await gate.WaitAsync(ct).ConfigureAwait(false);
        try { return await Task.Run(()=>{ct.ThrowIfCancellationRequested();return print();},ct).ConfigureAwait(false); }
        finally {gate.Release();}
    }
    // A mesma criação de PrintDocument/driver/StandardPrintController do teste validado.
    private static PrintDocument CreateGraphicsDocument(PrinterSettings settings, int paper = 80)
    {
        var width = paper == 58 ? 228 : 315;
        var doc=new PrintDocument{PrinterSettings=settings,DefaultPageSettings=new PageSettings(settings){Margins=new Margins(0,0,0,0),PaperSize=new PaperSize($"POS-{paper} Roll",width,1169)},PrintController=new StandardPrintController()};
        foreach(PaperSize ps in settings.PaperSizes)
            if(ps.PaperName.Contains(paper.ToString())||ps.Width==width){doc.DefaultPageSettings.PaperSize=ps;break;}
        return doc;
    }
    public Task<PrintResult> PrintProductionAsync(string printer,ProductionDocument document,CancellationToken ct) =>
        SendSequentially(printer,()=>PrintProduction(printer,document),ct);
    private static PrintResult PrintProduction(string printer,ProductionDocument document)
    {
        var lines=ProductionLayout.Lines(document); // Nunca interpretar ESC/POS ou comandos arbitrários.
        return PrintLines(printer, lines, 80, "RestôPDV — "+(document.Cancelamento?"Cancelamento":"Produção"), System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(document).Length, false);
    }
    public Task<PrintResult> PrintLocalAsync(string printer,IReadOnlyList<ProductionLine> lines,int paper,CancellationToken ct) =>
        SendSequentially(printer,()=>PrintLines(printer,lines,paper,"RestôPDV — Documento do App",lines.Sum(l=>l.Text.Length),true),ct);
    private static PrintResult PrintLines(string printer,IReadOnlyList<ProductionLine> lines,int paper,string title,int size,bool monospace)
    {
        var settings=new PrinterSettings{PrinterName=printer};
        if(!settings.IsValid) return PrintResult.Fail("Impressora indisponível.");
        using var doc=CreateGraphicsDocument(settings,paper);
        doc.DocumentName=title;
        using var regular=new Font(monospace?"Consolas":"Segoe UI",monospace?9:10,FontStyle.Regular,GraphicsUnit.Point);
        using var bold=new Font(monospace?"Consolas":"Segoe UI",monospace?9:11,FontStyle.Bold,GraphicsUnit.Point);
        var lineIndex=0;var textOffset=0;var pages=0;
        doc.PrintPage+=(_,e)=>
        {
            if(++pages>100) throw new InvalidDataException("Documento excede o limite de páginas.");
            var g=e.Graphics??throw new InvalidOperationException("Driver sem superfície gráfica.");
            var area=e.PageSettings.PrintableArea;
            var width=Math.Min(e.PageBounds.Width,area.Width)/100f-0.08f;
            var height=Math.Min(e.PageBounds.Height,area.Height)/100f-0.08f;
            if (monospace)
            {
                e.HasMorePages = RenderReceiptPage(g, width, height, paper, lines, regular, ref lineIndex, ref textOffset);
            }
            else e.HasMorePages=RenderProductionPage(g,width,height,lines,regular,bold,ref lineIndex,ref textOffset);
        };
        try {doc.Print();return PrintResult.Ok(Guid.NewGuid().ToString("N"),size);}
        catch(Exception) {return PrintResult.Fail("Envio ao spooler não confirmado; confira o papel e a Central.");}
    }
    private static bool RenderReceiptPage(Graphics graphics, float width, float height, int paper,
        IReadOnlyList<ProductionLine> lines, Font regular, ref int lineIndex, ref int textOffset)
    {
        graphics.PageUnit = GraphicsUnit.Inch;
        var measured = graphics.MeasureString(new string('0', paper == 58 ? 32 : 48), regular).Width;
        var fittedSize = regular.Size * Math.Min(1f, (width - 0.04f) / measured);
        using var fittedRegular = new Font("Consolas", fittedSize, FontStyle.Regular, GraphicsUnit.Point);
        using var fittedBold = new Font("Consolas", fittedSize, FontStyle.Bold, GraphicsUnit.Point);
        return RenderProductionPage(graphics, width, height, lines, fittedRegular, fittedBold, ref lineIndex, ref textOffset);
    }

    internal static Bitmap RenderReceiptPreview(IReadOnlyList<ProductionLine> lines, int paper)
    {
        if (paper is not (58 or 80)) throw new ArgumentOutOfRangeException(nameof(paper));
        const int dpi = 160;
        const int heightInches = 4;
        var widthInches = paper == 58 ? 2.28f : 3.15f;
        var bitmap = new Bitmap((int)Math.Ceiling(widthInches * dpi), heightInches * dpi);
        try
        {
            bitmap.SetResolution(dpi, dpi);
            using var graphics = Graphics.FromImage(bitmap);
            using var regular = new Font("Consolas", 9, FontStyle.Regular, GraphicsUnit.Point);
            graphics.Clear(Color.White);
            var lineIndex = 0;
            var textOffset = 0;
            if (RenderReceiptPage(graphics, widthInches - 0.08f, heightInches - 0.08f, paper, lines, regular, ref lineIndex, ref textOffset))
                throw new InvalidDataException("O comprovante de teste excede a altura da prévia.");
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    internal static void SaveSimulatedReceipt(string folder, IReadOnlyList<ProductionLine> lines, int paper, CancellationToken ct)
    {
        const int dpi = 160;
        const float pageHeight = 11.69f;
        var width = paper == 58 ? 2.28f : 3.15f;
        var lineIndex = 0;
        var textOffset = 0;
        using var regular = new Font("Consolas", 9, FontStyle.Regular, GraphicsUnit.Point);
        for (var page = 1; page <= 100; page++)
        {
            ct.ThrowIfCancellationRequested();
            using var bitmap = new Bitmap((int)Math.Ceiling(width * dpi), (int)Math.Ceiling(pageHeight * dpi));
            bitmap.SetResolution(dpi, dpi);
            bool hasMore;
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.White);
                hasMore = RenderReceiptPage(graphics, width - 0.08f, pageHeight - 0.08f, paper, lines, regular, ref lineIndex, ref textOffset);
            }
            bitmap.Save(Path.Combine(folder, $"comprovante-{page:00}.png"), System.Drawing.Imaging.ImageFormat.Png);
            if (!hasMore) return;
        }
        throw new InvalidDataException("Documento excede o limite de páginas.");
    }

    internal static bool RenderProductionPage(Graphics g,float width,float height,IReadOnlyList<ProductionLine> lines,Font regular,Font bold,ref int lineIndex,ref int textOffset)
    {
        if(width<0.5f||height<0.5f) throw new InvalidOperationException("Área imprimível insuficiente.");
        g.PageUnit=GraphicsUnit.Inch;float y=0.04f;
        while(lineIndex<lines.Count)
        {
            var line=lines[lineIndex];var font=line.Bold?bold:regular;
            var lineHeight=g.MeasureString("Ág",font).Height+0.025f;
            if(y+lineHeight>height) break;
            var text=line.Text[textOffset..];var paragraph=text.Split('\n')[0];
            var take=paragraph.Length;var low=1;var high=take;var fits=0;
            while(low<=high){var mid=(low+high)/2;if(g.MeasureString(paragraph[..mid],font).Width<=width){fits=mid;low=mid+1;}else high=mid-1;}
            take=paragraph.Length==0?0:Math.Max(1,fits);
            if(take<paragraph.Length&&take>1&&char.IsHighSurrogate(paragraph[take-1])&&char.IsLowSurrogate(paragraph[take]))take--;
            var part=paragraph[..take];var x=line.Center?Math.Max(0.04f,(width-g.MeasureString(part,font).Width)/2f):line.Right?Math.Max(0.04f,width-g.MeasureString(part,font).Width):0.04f;
            g.DrawString(part,font,Brushes.Black,x,y);y+=lineHeight;textOffset+=take;
            if(textOffset<line.Text.Length&&line.Text[textOffset]=='\n')textOffset++;
            if(textOffset>=line.Text.Length){lineIndex++;textOffset=0;}
        }
        return lineIndex<lines.Count;
    }
}
