using System.Drawing;
using System.Windows.Forms;
internal sealed partial class Manager
{
    readonly System.Windows.Forms.Timer balanceTimer=new(){Interval=30000};
    readonly Label[] balanceValues=Enumerable.Range(0,4).Select(_=>new Label()).ToArray();
    readonly Label balanceStatus=new(){Dock=DockStyle.Fill,ForeColor=Muted,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
    readonly Label balanceThreshold=new(){Dock=DockStyle.Fill,ForeColor=Ink,TextAlign=ContentAlignment.MiddleLeft};
    readonly ProgressBar payoutBar=new(){Dock=DockStyle.Fill,Maximum=1000};
    readonly DataGridView workerGrid=new(){Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,BackgroundColor=PanelColor,BorderStyle=BorderStyle.None,EnableHeadersVisualStyles=false};
    bool balanceBusy;
    void BuildBalance(TabPage page){
        var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=6};
        foreach(var h in new[]{44,105,34,18})root.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
        root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.Absolute,48));
        root.Controls.Add(balanceStatus,0,0);
        var tiles=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4,RowCount=1};
        string[] labels={"На пуле · QTC","В отправке · QTC","Выплачено · QTC","Shares всего"};
        for(int i=0;i<4;i++){tiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,25));var t=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,BackColor=PanelColor,Margin=new Padding(3),Padding=new Padding(6)};
            t.RowStyles.Add(new RowStyle(SizeType.Absolute,32));t.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            t.Controls.Add(new Label{Dock=DockStyle.Fill,Text=labels[i],ForeColor=Muted},0,0);
            var v=balanceValues[i];v.Dock=DockStyle.Fill;v.Text="—";v.ForeColor=Accent;v.Font=new Font("Segoe UI",15,FontStyle.Bold);v.AutoEllipsis=true;t.Controls.Add(v,0,1);tiles.Controls.Add(t,i,0);}
        root.Controls.Add(tiles,0,1);root.Controls.Add(balanceThreshold,0,2);root.Controls.Add(payoutBar,0,3);
        workerGrid.DefaultCellStyle.BackColor=PanelColor;workerGrid.DefaultCellStyle.ForeColor=Ink;workerGrid.ColumnHeadersDefaultCellStyle.BackColor=Bg;workerGrid.ColumnHeadersDefaultCellStyle.ForeColor=Ink;
        foreach(var n in new[]{"Воркер","Клиент","MH/s (60 с)","Shares всего","Последняя активность"})workerGrid.Columns.Add(n,n);
        root.Controls.Add(workerGrid,0,4);
        var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,AutoScroll=true};
        var refresh=new Button{Text="Обновить баланс"};ThemeButton(refresh);refresh.Click+=async(_,_)=>await RefreshBalance();
        var history=new Button{Text="История выплат"};ThemeButton(history);history.Click+=(_,_)=>{if(Program.ValidAddress(wallet.Text.Trim()))Open("https://quantusminer.com/network?address="+Uri.EscapeDataString(wallet.Text.Trim()));};
        bar.Controls.Add(refresh);bar.Controls.Add(history);root.Controls.Add(bar,0,5);page.Controls.Add(root);
        balanceTimer.Tick+=async(_,_)=>await RefreshBalance();wallet.TextChanged+=(_,_)=>ClearBalance("Адрес изменён — обнови данные.");
        ClearBalance("Данные пула ещё не получены. Не баланс блокчейна.");
    }
    void ClearBalance(string reason){if(IsDisposed)return;foreach(var v in balanceValues)v.Text="—";workerGrid.Rows.Clear();payoutBar.Value=0;qtcPayout.Unknown(reason,"Порог 0,01 QTC · цикл 10 мин");balanceThreshold.Text="До порога 0,01 QTC: —";balanceStatus.Text=reason;}
    async Task RefreshBalance(){
        if(balanceBusy||IsDisposed)return;string address=wallet.Text.Trim();if(!Program.ValidAddress(address)){ClearBalance("Некорректный адрес");return;}balanceBusy=true;
        try{
            using var http=ForecastModel.NewClient();
            var json=await http.GetStringAsync("https://quantusminer.com/api/miner/"+Uri.EscapeDataString(address));
            var d=PoolBalance.Parse(json,address,DateTimeOffset.UtcNow);
            if(IsDisposed||wallet.Text.Trim()!=address)return;
            balanceValues[0].Text=d.Pending.ToString("0.############");balanceValues[1].Text=d.Flight.ToString("0.############");balanceValues[2].Text=d.Paid.ToString("0.############");balanceValues[3].Text=d.Shares.ToString("N0");
            balanceThreshold.Text="До порога 0,01 QTC: "+Math.Max(0,PoolBalance.Minimum-d.Pending).ToString("0.############")+" QTC";
            payoutBar.Value=(int)Math.Clamp(d.Pending/PoolBalance.Minimum*1000m,0,1000);qtcPayout.ShowAmount(d.Pending,PoolBalance.Minimum,d.Paid,"Порог 0,01 QTC · цикл 10 мин",d.Flight);
            workerGrid.Rows.Clear();foreach(var w in d.Workers)workerGrid.Rows.Add(w.Name,w.Client,w.Rate.ToString("0.00"),w.Shares,w.Seen.ToLocalTime().ToString("g"));
            balanceStatus.Text="API Quantus · "+d.Observed.ToLocalTime().ToString("HH:mm:ss")+" · воркеров: "+d.WorkerCount+" · записей выплат: "+d.PayoutCount+(d.WorkerCount>d.Workers.Count?" · список ограничен":"")+" · не баланс блокчейна";
        }catch{if(!IsDisposed&&wallet.Text.Trim()==address)ClearBalance("Пул недоступен или адрес не найден — баланс неизвестен.");}
        finally{balanceBusy=false;}
    }
}