using System.Drawing;
using System.Windows.Forms;
using System.Globalization;
using System.Text.Json;
using System.Net;
internal sealed partial class Manager
{
    // One card per independent pool balance. Never fill from hashrate or forecast.
    sealed class PayoutCard : Panel
    {
        readonly Label amount=new(){Dock=DockStyle.Fill,Font=new Font("Segoe UI",15,FontStyle.Bold),ForeColor=Ink,TextAlign=ContentAlignment.MiddleLeft};
        readonly Label detail=new(){Dock=DockStyle.Fill,ForeColor=Ink,TextAlign=ContentAlignment.MiddleLeft};
        readonly Label paid=new(){Dock=DockStyle.Fill,ForeColor=Muted,TextAlign=ContentAlignment.MiddleLeft};
        readonly Label policy=new(){Dock=DockStyle.Fill,ForeColor=Muted,TextAlign=ContentAlignment.MiddleLeft};
        readonly Panel bar=new(){Dock=DockStyle.Fill,BackColor=Color.FromArgb(21,17,36)};
        readonly string coin;
        readonly Color fill;
        decimal fraction;
        bool known;
        internal PayoutCard(string coin,string pool,Color color)
        {
            this.coin=coin;fill=color;BackColor=PanelColor;Dock=DockStyle.Fill;Padding=new Padding(12);Margin=new Padding(5);
            var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=6};
            foreach(var h in new[]{27,35,16,42,27,42})grid.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
            grid.Controls.Add(new Label{Text=coin+" / "+pool,Dock=DockStyle.Fill,ForeColor=color,Font=new Font("Segoe UI",11,FontStyle.Bold)},0,0);
            grid.Controls.Add(amount,0,1);grid.Controls.Add(bar,0,2);grid.Controls.Add(detail,0,3);grid.Controls.Add(paid,0,4);grid.Controls.Add(policy,0,5);
            bar.Paint+=(_,e)=>{if(!known)return;using var b=new SolidBrush(fill);e.Graphics.FillRectangle(b,0,0,(float)(bar.ClientSize.Width*fraction),bar.ClientSize.Height);};
            bar.Resize+=(_,_)=>bar.Invalidate();Controls.Add(grid);Unknown("Загрузка данных","Порог пока неизвестен");
        }
        internal void Unknown(string reason,string rules){known=false;fraction=0;amount.Text="— "+coin;detail.Text=reason;paid.Text="Выплачено: —";policy.Text=rules;bar.Invalidate();}
        internal void ShowAmount(decimal balance,decimal minimum,decimal totalPaid,string rules,decimal flight=0,bool enabled=true){
            if(balance<0||minimum<=0||totalPaid<0){Unknown("Нет проверенных данных",rules);return;}
            known=true;fraction=Math.Clamp(balance/minimum,0,1);
            amount.Text=$"{balance:0.########} / {minimum:0.########} {coin}";
            detail.Text=balance>=minimum?"100% · порог достигнут":"Заполнено "+(fraction*100).ToString("0.##")+"% · осталось "+Math.Max(0,minimum-balance).ToString("0.########")+" "+coin;
            if(flight>0)detail.Text+=" · в отправке "+flight.ToString("0.########");
            if(!enabled)detail.Text+=" · выплаты отключены";
            paid.Text="Выплачено: "+totalPaid.ToString("0.########")+" "+coin;policy.Text=rules;bar.Invalidate();
        }
    }
    readonly PayoutCard qtcPayout=new("QTC","Quantus Pool",Color.FromArgb(197,160,255));
    readonly PayoutCard cpayPayout=new("CPAY","Cryptix PPLNS",Color.FromArgb(101,244,200));
    readonly PayoutCard traiPayout=new("TRAI","Tenrai Pool",Color.FromArgb(255,195,112));
    bool traiPayoutBusy;
    void BuildPayouts(TabPage page){
        var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,AutoScroll=true};
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,58));root.RowStyles.Add(new RowStyle(SizeType.Absolute,220));root.RowStyles.Add(new RowStyle(SizeType.Absolute,80));
        root.Controls.Add(new Label{Dock=DockStyle.Fill,ForeColor=Ink,Text="Накопление до автоматической выплаты. Полосы растут только по балансу пула, не по хешрейту или прогнозу. После выплаты остаток уменьшается."},0,0);
        var cards=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1};
        for(int i=0;i<3;i++)cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
        cards.Controls.Add(qtcPayout,0,0);cards.Controls.Add(cpayPayout,1,0);cards.Controls.Add(traiPayout,2,0);root.Controls.Add(cards,0,1);
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=true};
        var refresh=new Button{Text="Обновить все выплаты"};ThemeButton(refresh);refresh.Click+=async(_,_)=>await Task.WhenAll(RefreshBalance(),RefreshCpayBalance(),RefreshTraiPayout());
        buttons.Controls.Add(refresh);
        foreach(var pair in new[]{("История QTC","https://quantusminer.com/miner?address="),("История CPAY","https://pool.cryptix-network.org/miner?address="),("История TRAI","https://pool.tenrai-technologies.org/miner/")}){
            var b=new Button{Text=pair.Item1};ThemeButton(b);b.Click+=(_,_)=>Open(pair.Item2+Uri.EscapeDataString(pair.Item1.EndsWith("QTC")?wallet.Text.Trim():pair.Item1.EndsWith("CPAY")?cpayWallet.Text.Trim():traiWallet.Text.Trim()));buttons.Controls.Add(b);
        }
        root.Controls.Add(buttons,0,2);page.Controls.Add(root);
        wallet.TextChanged+=(_,_)=>qtcPayout.Unknown("Адрес изменён","Цикл 10 мин");
        cpayWallet.TextChanged+=(_,_)=>cpayPayout.Unknown("Адрес изменён","Стандарт 25 CPAY · цикл 30 мин");
        traiWallet.TextChanged+=(_,_)=>traiPayout.Unknown("Адрес изменён","Порог загружается из пула");
        balanceTimer.Tick+=async(_,_)=>await RefreshTraiPayout();
    }
    static decimal ReadTraiAmount(JsonElement e){
        if(e.ValueKind!=JsonValueKind.String||!decimal.TryParse(e.GetString(),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var n)||n<0||n>1e24m)throw new FormatException("Invalid TRAI amount");
        return n;
    }
    async Task RefreshTraiPayout(){
        if(traiPayoutBusy||IsDisposed)return;string address=traiWallet.Text.Trim();
        if(!System.Text.RegularExpressions.Regex.IsMatch(address,@"\Atrai1[ac-hj-np-z02-9]{20,170}\z")){traiPayout.Unknown("Проверь адрес","—");return;}
        traiPayoutBusy=true;string rules="Порог и цикл неизвестны";
        try{
            using var http=ForecastModel.NewClient();
            using var poolDoc=JsonDocument.Parse(await http.GetStringAsync("https://pool.tenrai-technologies.org/api/v1/pool"));
            var p=poolDoc.RootElement;
            if(p.GetProperty("network").GetString()!="mainnet"||p.GetProperty("host").GetString()!="pool.tenrai-technologies.org")throw new FormatException();
            var cfg=p.GetProperty("payouts");decimal threshold=ReadTraiAmount(cfg.GetProperty("threshold"));int interval=cfg.GetProperty("interval_minutes").GetInt32();bool enabled=cfg.GetProperty("enabled").GetBoolean();
            if(threshold<=0||interval<1)throw new FormatException();
            rules=$"Стандарт {threshold:0.########} TRAI · цикл {interval} мин"+(enabled?"":" · отключены");
            using var response=await http.GetAsync("https://pool.tenrai-technologies.org/api/v1/miners/"+Uri.EscapeDataString(address));
            if(IsDisposed||traiWallet.Text.Trim()!=address)return;
            if(response.StatusCode==HttpStatusCode.NotFound){traiPayout.Unknown("Адрес ещё не зарегистрирован в пуле",rules);return;}
            response.EnsureSuccessStatusCode();using var d=JsonDocument.Parse(await response.Content.ReadAsStringAsync());var e=d.RootElement;
            if(e.GetProperty("address").GetString()!=address)throw new FormatException();
            var minimum=ReadTraiAmount(e.GetProperty("payout_threshold").GetProperty("amount"));
            traiPayout.ShowAmount(ReadTraiAmount(e.GetProperty("unpaid")),minimum,ReadTraiAmount(e.GetProperty("paid")),$"Порог адреса {minimum:0.########} TRAI · цикл {interval} мин",0,enabled);
        }catch{if(!IsDisposed&&traiWallet.Text.Trim()==address)traiPayout.Unknown("Нет данных пула",rules);}finally{traiPayoutBusy=false;}
    }
}