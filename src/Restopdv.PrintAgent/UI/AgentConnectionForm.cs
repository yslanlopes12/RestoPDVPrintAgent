using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;
namespace Restopdv.PrintAgent.UI;

public sealed class AgentConnectionForm : Form
{
    private readonly IAgentRuntime _runtime;
    private readonly IConfigurationService _config;
    private readonly Label _status=new(){AutoSize=true,MaximumSize=new Size(650,0),Dock=DockStyle.Top};
    private readonly TextBox _url=new(){Text="https://restopdv-api-developer.onrender.com/api/v1/",Dock=DockStyle.Top};
    private readonly TextBox _code=new(){Dock=DockStyle.Top,MaxLength=32,UseSystemPasswordChar=true};
    private readonly ComboBox _caixa=new(){DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Top};
    private readonly ComboBox _cozinha=new(){DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Top};
    private readonly Button _pair=new(){Text="Vincular estação",AutoSize=true};
    private readonly Button _save=new(){Text="Salvar destinos",AutoSize=true,Enabled=false};
    private readonly CancellationTokenSource _cancel=new();
    public AgentConnectionForm(IAgentRuntime runtime,IConfigurationService config)
    {
        _runtime=runtime;_config=config;
        Text="RestôPDV — Vínculo e destinos";AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
        Font=new Font("Segoe UI",10);ClientSize=new Size(690,600);MinimumSize=new Size(540,430);StartPosition=FormStartPosition.CenterParent;
        var body=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,Padding=new Padding(20)};
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        void Add(Control c){c.Margin=new Padding(0,5,0,5);body.RowStyles.Add(new RowStyle(SizeType.AutoSize));body.Controls.Add(c,0,body.RowCount++);}
        void Title(string s)=>Add(new Label{Text=s,AutoSize=true,ForeColor=Color.FromArgb(0x72,0x12,0x76),Font=new Font(Font,FontStyle.Bold)});
        Title("Conexão independente do navegador");Add(_status);
        Add(new Label{Text="API (HTTPS; localhost permitido em desenvolvimento)",AutoSize=true});Add(_url);
        Add(new Label{Text="Código de uso único gerado no RestôPDV → Impressoras",AutoSize=true});Add(_code);Add(_pair);
        Title("Destinos da fila");Add(new Label{Text="Caixa",AutoSize=true});Add(_caixa);Add(new Label{Text="Cozinha",AutoSize=true});Add(_cozinha);Add(_save);
        Add(new Label{Text="Nenhum destino usa outra impressora automaticamente. Logout e F5 não desligam este agente. Revogação: pela Central no RestôPDV.",MaximumSize=new Size(630,0),AutoSize=true});
        var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true};scroll.Controls.Add(body);Controls.Add(scroll);
        _pair.Click+=async(_,_)=>await Pair();_save.Click+=async(_,_)=>await Save();
        Shown+=async(_,_)=>{if(!string.IsNullOrWhiteSpace(_runtime.Status.ApiUrl))_url.Text=_runtime.Status.ApiUrl;await LoadPrinters();};
        _runtime.Changed+=UpdateRuntime;UpdateRuntime();
    }
    private void UpdateRuntime()
    {
        if(IsDisposed||Disposing) return;
        if(InvokeRequired){if(IsHandleCreated)BeginInvoke(new Action(UpdateRuntime));return;}
        var s=_runtime.Status;
        _status.Text=$"API: {s.Connection}\nRestaurante: {s.Restaurante??"Não vinculado"} · Estação: {s.Station??"—"}\nID: {s.StationId??"—"}\nÚltima comunicação: {s.LastContact?.ToLocalTime().ToString("dd/MM HH:mm:ss")??"—"}\nÚltimo envio: {s.LastPrint?.ToLocalTime().ToString("dd/MM HH:mm:ss")??"—"}\n{s.Error}";
    }
    private async Task LoadPrinters()
    {
        try
        {
            var settings=await Task.Run(_config.Load,_cancel.Token);
            if(IsDisposed) return;
            foreach(var combo in new[]{_caixa,_cozinha}) {combo.Items.Add(new Choice("","Sem mapeamento"));foreach(var p in settings.Printers.Where(p=>p.Enabled))combo.Items.Add(new Choice(p.Id,p.Name));combo.SelectedIndex=0;}
            foreach(var (destination,combo) in new[]{("caixa",_caixa),("cozinha",_cozinha)})
                if(settings.Destinations.TryGetValue(destination,out var id))foreach(Choice c in combo.Items)if(c.Id==id)combo.SelectedItem=c;
            _save.Enabled=true;
        }
        catch(Exception){if(!IsDisposed)_status.Text="Não foi possível ler a configuração local. Consulte os logs; nada foi alterado.";}
    }
    private async Task Pair()
    {
        if(!_pair.Enabled)return;_pair.Enabled=false;
        try {await _runtime.PairAsync(_url.Text,_code.Text,_cancel.Token);_code.Clear();UpdateRuntime();}
        catch(Exception){if(!IsDisposed)_status.Text="Vinculação não confirmada. Confira a URL, o código mais recente e a conexão. Se o código já foi consumido, gere outro no App.";}
        finally {if(!IsDisposed)_pair.Enabled=true;}
    }
    private async Task Save()
    {
        var stationId=_runtime.Status.StationId;
        if(string.IsNullOrEmpty(stationId)){_status.Text="Vincule a estação antes de salvar seus destinos.";return;}
        _save.Enabled=false;
        var choices=new[]{("caixa",(_caixa.SelectedItem as Choice)?.Id),("cozinha",(_cozinha.SelectedItem as Choice)?.Id)};
        try
        {
            await Task.Run(()=>{var settings=_config.Load();foreach(var (dest,id) in choices){if(string.IsNullOrEmpty(id))settings.Destinations.Remove(dest);else settings.Destinations[dest]=id;}settings.DestinationStationId=stationId; _config.Save(settings);},_cancel.Token);
            if(!IsDisposed)_status.Text="Destinos salvos. O agente utilizará o mapeamento na próxima consulta, sem trocar o vínculo.";
        }
        catch(Exception){if(!IsDisposed)_status.Text="Não foi possível salvar os destinos. As preferências anteriores foram preservadas.";}
        finally {if(!IsDisposed)_save.Enabled=true;}
    }
    protected override void OnFormClosed(FormClosedEventArgs e){_runtime.Changed-=UpdateRuntime;_cancel.Cancel();base.OnFormClosed(e);}
    private sealed record Choice(string Id,string Name){public override string ToString()=>Name;}
}
