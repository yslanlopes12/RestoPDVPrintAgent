namespace Restopdv.PrintAgent.Core.Models;
public sealed record ProductionLine(string Text,bool Bold=false,bool Center=false,bool Right=false);
public static class ProductionLayout
{
    public static void Validate(ProductionDocument d)
    {
        if(d==null || string.IsNullOrWhiteSpace(d.Restaurante) || d.Restaurante.Length>200 || !Guid.TryParse(d.Referencia,out _)
            || d.Itens==null || d.Itens.Count>200 || d.Itens.Count==0 || d.Identificador.Length>300 || d.Origem.Length>200
            || d.Descricao?.Length>500 || d.Operador.Length>200 || d.Motivo?.Length>1000 || d.Itens.Any(i=>i==null || string.IsNullOrWhiteSpace(i.Nome) || i.Nome.Length>300
                || i.Quantidade<=0 || i.Quantidade>99999 || i.Observacao?.Length>2000)
            || d.Entrega is { } e && (e.Endereco.Length>2000 || e.Destinatario.Length>300 || e.Referencia?.Length>1000))
            throw new InvalidDataException("Documento estruturado inválido ou excessivo.");
    }
    public static IReadOnlyList<ProductionLine> Lines(ProductionDocument d)
    {
        Validate(d);
        var lines=new List<ProductionLine>{new(d.Restaurante,true,true)};
        if(d.SegundaVia) lines.Add(new("SEGUNDA VIA (2ª VIA)",true,true));
        lines.AddRange([new(d.Cancelamento?"CANCELAMENTO — AVISAR A COZINHA":"COMANDA DE PRODUÇÃO",true,true),new("────────────────────────"),
            new(d.Identificador,true),new($"Número: {d.Numero}"),new($"Origem: {d.Origem}"),new(d.CriadoEm.ToLocalTime().ToString("dd/MM/yyyy HH:mm")),new($"Operador: {d.Operador}")]);
        if(d.Entrega!=null) { lines.Add(new($"Entregar para: {d.Entrega.Destinatario}",true));lines.Add(new($"LOCAL DA ENTREGA: {d.Entrega.Endereco}",true));if(d.Entrega.Referencia!=null)lines.Add(new(d.Entrega.Referencia)); }
        if(!string.IsNullOrWhiteSpace(d.Descricao) && d.Descricao!=d.Entrega?.Referencia)lines.Add(new($"Descrição: {d.Descricao}"));
        lines.Add(new("────────────────────────"));
        foreach(var item in d.Itens) { lines.Add(new($"{item.Quantidade.ToString("0.###",System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))}x {item.Nome}",true)); if(!string.IsNullOrWhiteSpace(item.Observacao))lines.Add(new(item.Observacao)); }
        if(!string.IsNullOrWhiteSpace(d.Motivo))lines.Add(new($"Motivo: {d.Motivo}",true));
        lines.AddRange([new("────────────────────────"),new(d.Cancelamento?"FIM DO CANCELAMENTO":"FIM DA COMANDA",true,true)]);
        return lines.Select(l=>l with{Text=new string(l.Text.Where(c=>!char.IsControl(c)||c=='\n').ToArray())}).ToArray();
    }
}
