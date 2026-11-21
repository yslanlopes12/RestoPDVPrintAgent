using System.Text;
using Restopdv.PrintAgent.Core.Models;
namespace Restopdv.PrintAgent.Infrastructure.Connection;

/// <summary>Reconhece apenas o subconjunto emitido pelo RestôPDV. Nunca envia bytes RAW ao driver.</summary>
internal static class LocalReceiptParser
{
    public static IReadOnlyList<ProductionLine> Parse(byte[] bytes)
    {
        if (bytes.Length is < 2 or > 65536) throw new LocalConnectionException(400, "Documento fora do limite.");
        var lines = new List<ProductionLine>(); var text = new StringBuilder(); bool bold = false, center = false, right = false;
        void Flush() { lines.Add(new(text.ToString(), bold, center, right)); text.Clear(); }
        for (var i = 0; i < bytes.Length; i++)
        {
            var b = bytes[i];
            if (b == 10) { Flush(); continue; }
            if (b == 27)
            {
                if (++i >= bytes.Length) throw new LocalConnectionException(400, "Comando incompleto.");
                var command = bytes[i];
                if (command == 64) { if (text.Length != 0) Flush(); bold = center = right = false; continue; }
                if ((command != 69 && command != 97) || ++i >= bytes.Length) throw new LocalConnectionException(400, "Comando não suportado.");
                if (text.Length != 0) Flush();
                if (command == 69 && bytes[i] <= 1) bold = bytes[i] == 1;
                else if (command == 97 && bytes[i] <= 2) { center = bytes[i] == 1; right = bytes[i] == 2; }
                else throw new LocalConnectionException(400, "Formatação inválida.");
                continue;
            }
            if (b == 29 && i + 2 < bytes.Length && bytes[i + 1] == 86 && bytes[i + 2] == 0) { i += 2; continue; }
            if (b is < 32 or > 126) throw new LocalConnectionException(400, "Conteúdo não suportado.");
            text.Append((char)b);
        }
        if (text.Length > 0) Flush();
        if (lines.Count == 0 || lines.Count > 3000 || lines.All(l => string.IsNullOrWhiteSpace(l.Text))) throw new LocalConnectionException(400, "Documento vazio ou excessivo.");
        return lines;
    }
}
