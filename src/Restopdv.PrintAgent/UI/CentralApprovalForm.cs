namespace Restopdv.PrintAgent.UI;
internal sealed class CentralApprovalForm:Form
{
    internal CentralApprovalForm(string origin,string restaurant)
    {
        Text="RestôPDV — Autorizar Central de Impressão";Font=new Font("Segoe UI",10);AutoScaleMode=AutoScaleMode.Dpi;
        StartPosition=FormStartPosition.CenterScreen;ClientSize=new Size(600,340);MinimumSize=new Size(500,300);BackColor=Color.White;TopMost=true;
        var body=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(22)};
        body.Controls.Add(new Label{Text="Autorizar este computador como estação de impressão",AutoSize=true,MaximumSize=new Size(540,0),Font=new Font(Font,FontStyle.Bold)});
        body.Controls.Add(new Label{Text="Site: "+origin+"\nRestaurante informado pelo App: "+restaurant,AutoSize=true,MaximumSize=new Size(540,0),Margin=new Padding(0,16,0,16)});
        body.Controls.Add(new Label{Text="Este agente poderá receber os pedidos do restaurante em segundo plano, mesmo com o navegador fechado. A central principal e suas impressoras serão definidas pelo responsável no App. Autorize somente se você iniciou essa configuração.",AutoSize=true,MaximumSize=new Size(540,0)});
        var actions=new FlowLayoutPanel{AutoSize=true,Margin=new Padding(0,18,0,0)};
        actions.Controls.Add(new Button{Text="Não permitir",AutoSize=true,DialogResult=DialogResult.Cancel});
        actions.Controls.Add(new Button{Text="Autorizar estação",AutoSize=true,DialogResult=DialogResult.OK});body.Controls.Add(actions);Controls.Add(body);
    }
}
