using System.Drawing;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Net.Http;
using System.Windows.Forms;

internal static class DashboardSelfTest {
    internal static decimal? Rate(string line){
        // SRBMiner statistics rows: use only an explicitly reported TH/s value.
        var m=Regex.Match(line,@"(?<![\w.])(\d+(?:[.,]\d+)?)\s*TH/s\b",RegexOptions.IgnoreCase);
        if(!m.Success||!decimal.TryParse(m.Groups[1].Value.Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var v)||v<0||v>1000000)return null;
        return v;
    }
    internal static decimal? Hourly(decimal before,decimal now,TimeSpan interval){
        if(interval.TotalMinutes<15||interval.TotalHours>24||now<=before)return null;
        return (now-before)/(decimal)interval.TotalHours;
    }
    internal static bool Run()=>Rate("RTX 3060 45.91 TH/s 99.9W")==45.91m&&Rate("45,91 TH/s")==45.91m&&Rate("job received")==null&&Hourly(1,2,TimeSpan.FromMinutes(10))==null&&Hourly(1,0,TimeSpan.FromHours(1))==null&&Hourly(1,1.5m,TimeSpan.FromMinutes(30))==1m;
}
internal sealed partial class Manager {
    static readonly Color Bg=Color.FromArgb(15,21,24), Surface=Color.FromArgb(25,34,38), Edge=Color.FromArgb(45,58,62), Ink=Color.FromArgb(233,242,241), Muted=Color.FromArgb(156,177,177), Accent=Color.FromArgb(151,241,185);
    readonly Label localRate=Value(),gpuTemp=Value(),power=Value(),elapsed=Value(),online=Value(),shares=Value(),balance=Value(),poolRate=Value(),hour=Value(),day=Value(),week=Value(),month=Value(),net=Value(),accrued=Value(),pending=Value(),paid=Value(),payout=Value(),cost=Value(),priceView=Value();
    readonly ProgressBar payoutBar=new(){Dock=DockStyle.Fill,Minimum=0,Maximum=1000,Height=12,Margin=new Padding(0,0,0,8)};
    readonly Label marketStatus=new(){AutoSize=true,Text="Рынок: подключение…",ForeColor=Muted},payoutNote=new(){AutoSize=true,Text="Порог выплаты: —",ForeColor=Muted};
    readonly Label poolStatus=new(){AutoSize=true,Text="Пул: введите кошелёк",ForeColor=Muted}, forecastStatus=new(){AutoSize=true,Text="Прогноз появится после получения хешрейта и данных сети.",ForeColor=Muted};
    readonly Button refreshPool=new(){Text="Обновить пул",AutoSize=true};
    readonly NumericUpDown price=new(){DecimalPlaces=4,Maximum=1000000,Minimum=0,Increment=.01m,Width=100},tariff=new(){DecimalPlaces=3,Maximum=100,Minimum=0,Increment=.01m,Width=100},pcWatts=new(){Maximum=100000,Minimum=0,Increment=10,Width=100};
    readonly System.Windows.Forms.Timer poolTimer=new(){Interval=60000};
    readonly HttpClient poolHttp=MarketModel.Client();
    bool poolBusy;
    DateTime sessionStart,baseAt;
    string baseAddress="";
    decimal? baseBalance, hourlyRate,sessionRate,confirmedBalance,payoutThreshold;
    DateTime localRateAt,marketAt,priceAt;
    string priceSource="";
    EarningsModel.Network? network;
    decimal? euroPrice;
    bool marketBusy;
    decimal? maturationSeconds;
    static Label Value()=>new(){AutoSize=false,Dock=DockStyle.Fill,AutoEllipsis=true,Text="—",Font=new Font("Segoe UI",15,FontStyle.Bold),ForeColor=Ink,Margin=new Padding(0,2,0,0)};
    static Label Caption(string s)=>new(){AutoSize=true,Text=s,ForeColor=Muted,Font=new Font("Segoe UI",9),Margin=new Padding(0,4,0,2)};
    static TableLayoutPanel Stack(int columns=1)=>new(){Dock=DockStyle.Fill,AutoSize=true,ColumnCount=columns,Margin=new Padding(0),Padding=new Padding(0)};
    static void StyleButton(Button b,bool primary=false){
        b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderColor=Edge;b.BackColor=primary?Accent:Surface;b.ForeColor=primary?Bg:Ink;b.Font=new Font("Segoe UI",10,FontStyle.Bold);b.Padding=new Padding(10,4,10,4);b.AutoSize=true;b.MinimumSize=new Size(0,38);
    }

    readonly Label efficiency=Value();
    readonly TabControl sections=new(){Dock=DockStyle.Fill};
    static void SetLabel(Label l,string value){if(l.Text!=value)l.Text=value;}
    static Label Note(string s)=>new(){Text=s,AutoSize=false,Dock=DockStyle.Fill,ForeColor=Muted,Font=new Font("Segoe UI",9),TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
    sealed class BufferedTable:TableLayoutPanel {public BufferedTable(){DoubleBuffered=true;SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);}}
    sealed class BufferedPanel:Panel {public BufferedPanel(){DoubleBuffered=true;SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);}}
    static BufferedTable FixedTable(int columns=1)=>new(){AutoSize=false,ColumnCount=columns,RowCount=0,Margin=new Padding(0),Padding=new Padding(0),Dock=DockStyle.Fill,GrowStyle=TableLayoutPanelGrowStyle.AddRows};
    static void Row(TableLayoutPanel t,Control c,int height){
        int i=t.RowCount;t.RowCount=i+1;t.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
        c.Dock=DockStyle.Fill;t.Controls.Add(c,0,i);if(t.ColumnCount>1)t.SetColumnSpan(c,t.ColumnCount);
        t.Height=(int)t.RowStyles.Cast<RowStyle>().Where(s=>s.SizeType==SizeType.Absolute).Sum(s=>s.Height)+t.Padding.Vertical;
    }
    static Control Card(string title,Label value){
        var p=FixedTable();p.BackColor=Surface;p.Padding=new Padding(12,7,12,5);p.Margin=new Padding(0,0,7,7);
        p.RowCount=2;p.RowStyles.Add(new RowStyle(SizeType.Absolute,26));p.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        p.Controls.Add(Note(title),0,0);p.Controls.Add(value,0,1);return p;
    }
    static Control RowCards(params (string,Label)[] items){
        var g=FixedTable(items.Length);g.RowCount=1;g.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        foreach(var item in items){g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/items.Length));g.Controls.Add(Card(item.Item1,item.Item2));}return g;
    }
    TableLayoutPanel Page(string title){
        var tab=new TabPage(title){BackColor=Bg,ForeColor=Ink,Padding=new Padding(0)};
        sections.TabPages.Add(tab);
        var scroll=new BufferedPanel{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Bg};
        tab.Controls.Add(scroll);
        var t=FixedTable();t.Dock=DockStyle.Top;t.Padding=new Padding(12);t.Height=24;
        scroll.Controls.Add(t);
        return t;
    }
    static Label Heading(string s)=>new(){Text=s,Font=new Font("Segoe UI",12,FontStyle.Bold),ForeColor=Accent,AutoSize=false,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
    FlowLayoutPanel Tools(params Button[] buttons){
        var p=new FlowLayoutPanel{AutoSize=false,Dock=DockStyle.Fill,WrapContents=true,Margin=new Padding(0)};
        foreach(var b in buttons){StyleButton(b,b==start);p.Controls.Add(b);}return p;
    }
    void BuildDashboard(){
        Text="Pearl Mining Manager "+Program.Version;Width=1160;Height=830;MinimumSize=new Size(780,600);StartPosition=FormStartPosition.CenterScreen;
        AutoScaleMode=AutoScaleMode.Dpi;BackColor=Bg;ForeColor=Ink;Font=new Font("Segoe UI",10);DoubleBuffered=true;
        var shell=FixedTable();shell.Padding=new Padding(12);shell.RowCount=4;
        shell.RowStyles.Add(new RowStyle(SizeType.Absolute,42));shell.RowStyles.Add(new RowStyle(SizeType.Absolute,49));shell.RowStyles.Add(new RowStyle(SizeType.Absolute,26));shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        Controls.Add(shell);
        shell.Controls.Add(new Label{Text="PEARL  /  CONTROL CENTER   ·   "+Program.Version,Font=new Font("Segoe UI",19,FontStyle.Bold),ForeColor=Accent,Dock=DockStyle.Fill,AutoEllipsis=true},0,0);
        shell.Controls.Add(Tools(start,stop,refreshPool,updateButton),0,1);
        state.ForeColor=Accent;state.Dock=DockStyle.Fill;state.AutoSize=false;state.AutoEllipsis=true;shell.Controls.Add(state,0,2);shell.Controls.Add(sections,0,3);
        var overview=Page("Обзор");
        gpu.Dock=DockStyle.Fill;gpu.AutoSize=false;gpu.ForeColor=Muted;
        Row(overview,gpu,24);
        Row(overview,RowCards(("Хешрейт GPU",localRate),("Температура",gpuTemp),("Мощность GPU",power),("Эффективность TH/s/Вт",efficiency)),91);
        Row(overview,RowCards(("Время сессии",elapsed),("Воркеры онлайн",online),("Принято / отклонено",shares),("Пул / 30 мин",poolRate)),91);
        Row(overview,Heading("ДОХОДНОСТЬ  /  ПРОГНОЗ 24/7"),30);
        Row(overview,RowCards(("За час",hour),("За сутки",day),("За 7 дней",week),("За 30 дней",month)),104);
        Row(overview,RowCards(("Курс PRL",priceView),("Электричество / сутки",cost),("Чистыми / сутки",net)),91);
        forecastStatus.AutoSize=false;forecastStatus.AutoEllipsis=true;
        Row(overview,forecastStatus,56);
        Row(overview,Note("Эффективность относится только к GPU; чистая прибыль требует замера всего ПК. Прогноз не является фактической выплатой."),40);
        var walletPage=Page("Баланс");
        Row(walletPage,Heading("ПУЛ / ФАКТИЧЕСКИЕ НАЧИСЛЕНИЯ"),32);
        Row(walletPage,RowCards(("Подтв. баланс PRL",balance),("На пуле всего",accrued),("Ожидает подтверждения",pending),("Записи выплат",paid)),91);
        Row(walletPage,RowCards(("До выплаты PRL",payout)),91);
        Row(walletPage,payoutBar,16);payoutNote.AutoSize=false;payoutNote.AutoEllipsis=true;Row(walletPage,payoutNote,60);
        poolStatus.AutoSize=false;poolStatus.AutoEllipsis=true;Row(walletPage,poolStatus,48);
        Row(walletPage,Note("Баланс, начисления и выплаты — данные всего кошелька. Полученные монеты проверяются в истории транзакций кошелька."),48);
        var fleetPage=Page("Сеть");
        Row(fleetPage,Heading("ВСЕ ВОРКЕРЫ КОШЕЛЬКА"),32);
        Row(fleetPage,RowCards(("Пул · онлайн 30 мин",fleetTotal),("Оценка сети · TH/s / PRL/сут",fleetEstimate)),110);
        fleetList.BackColor=Surface;fleetList.ForeColor=Ink;fleetList.BorderStyle=BorderStyle.FixedSingle;
        foreach(var col in new[]{("Воркер",165),("Статус",75),("TH/s 30м",90),("Решения",80),("Агент пула",170),("Страна",70)})fleetList.Columns.Add(col.Item1,col.Item2);
        Row(fleetPage,fleetList,270);
        Row(fleetPage,Note("ОС и GPU других ПК неизвестны, если владелец не указал их в имени воркера. Страна — по данным пула. Без удалённого управления."),50);
        var marketPage=Page("Рынок");
        Row(marketPage,Heading("PEARL / СВЕЧИ 24 ЧАСА"),32);Row(marketPage,candles,240);
        marketStatus.AutoSize=false;marketStatus.AutoEllipsis=true;Row(marketPage,marketStatus,54);
        Row(marketPage,Heading("ПОСЛЕДНИЕ СОБЫТИЯ"),32);
        recent.BackColor=Surface;recent.ForeColor=Ink;recent.BorderStyle=BorderStyle.None;Row(marketPage,recent,170);
        var settings=Page("Настройки");
        Row(settings,Heading("ПУБЛИЧНЫЙ КОШЕЛЁК И ЛОКАЛЬНЫЙ МАЙНЕР"),32);
        var fields=FixedTable(3);fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,126));fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,118));
        fields.RowCount=3;for(int i=0;i<3;i++)fields.RowStyles.Add(new RowStyle(SizeType.Percent,100f/3));
        foreach(var t in new[]{wallet,worker,exe}){t.BackColor=Surface;t.ForeColor=Ink;t.BorderStyle=BorderStyle.FixedSingle;t.Font=new Font("Segoe UI",11);}
        fields.Controls.Add(Note("Получатель PRL"),0,0);fields.Controls.Add(wallet,1,0);var wlink=Link("Кошелёк",Program.WalletPage);StyleButton(wlink);fields.Controls.Add(wlink,2,0);
        fields.Controls.Add(Note("Имя воркера"),0,1);fields.Controls.Add(worker,1,1);
        fields.Controls.Add(Note("Ядро"),0,2);fields.Controls.Add(exe,1,2);StyleButton(choose);fields.Controls.Add(choose,2,2);
        Row(settings,fields,142);
        Row(settings,Tools(download,exportButton,importButton),88);
        Row(settings,Tools(Link("Веб-панель",Program.Panel),Link("Пул",Program.PoolPage)),49);
        Row(settings,Heading("РАСХОДЫ И КУРС"),32);
        var inputs=new FlowLayoutPanel{AutoSize=false,Dock=DockStyle.Fill,WrapContents=true};
        foreach(var pair in new[]{("Цена вручную (0 = авто)",price),("Тариф €/кВт·ч",tariff),("Весь ПК, Вт",pcWatts)}){
            pair.Item2.BackColor=Surface;pair.Item2.ForeColor=Ink;inputs.Controls.Add(Caption(pair.Item1));inputs.Controls.Add(pair.Item2);
        }
        Row(settings,inputs,84);
        Row(settings,Note("Сессия до 60 мин. Запуск ≤60°C, стоп ≥75°C или потеря датчика. ПУСК подтверждает владелец. Частоты и лимиты питания не меняются."),60);
        var journal=new TabPage("Журнал"){BackColor=Bg};sections.TabPages.Add(journal);
        log.BackColor=Surface;log.ForeColor=Ink;log.BorderStyle=BorderStyle.None;log.Dock=DockStyle.Fill;journal.Controls.Add(log);
        sections.SelectedIndex=0;
    }
    internal bool LayoutTest(){
        // No mining, downloads, settings reads or network events in layout-only mode.
        Show();try{
            foreach(var size in new[]{new Size(1024,720),new Size(800,600)}){
                ClientSize=size;PerformLayout();Application.DoEvents();
                if(sections.TabPages.Count!=6||start.Width<=0||stop.Width<=0||sections.Width<=0||sections.Height<=0)return false;
                for(int i=0;i<sections.TabPages.Count;i++){sections.SelectedIndex=i;Application.DoEvents();}
                sections.SelectedIndex=0;Application.DoEvents();
                if(localRate.Width<=0||localRate.Height<=0||day.Width<=0||day.Height<=0)return false;
            }
            return true;
        }finally{Hide();}
    }
    void ReadEfficiency(string output,decimal temp){
        decimal total=0;var rows=output.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
        foreach(var row in rows){if(!decimal.TryParse(row.Trim().Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var w)||w<=0||w>1000){SetLabel(efficiency,"—");return;}total+=w;}
        if(rows.Length==0||total<=0||!sessionRate.HasValue||DateTime.UtcNow-localRateAt>TimeSpan.FromMinutes(2)){SetLabel(efficiency,"—");return;}
        SetLabel(efficiency,(sessionRate.Value/total).ToString("0.000"));
    }
    void ReadMinerLine(string s){
        var rate=DashboardSelfTest.Rate(s);
        if(rate.HasValue){sessionRate=rate;localRateAt=DateTime.UtcNow;SetLabel(localRate,rate.Value.ToString("0.00")+" TH/s");}
    }
    static decimal? Number(JsonElement e,string key){
        if(e.ValueKind!=JsonValueKind.Object||!e.TryGetProperty(key,out var v))return null;
        if(v.ValueKind==JsonValueKind.Number&&v.TryGetDecimal(out var n)&&n>=0)return n;
        if(v.ValueKind==JsonValueKind.String&&decimal.TryParse(v.GetString(),NumberStyles.Float,CultureInfo.InvariantCulture,out n)&&n>=0)return n;
        return null;
    }
    static string? Str(JsonElement e,string key)=>e.ValueKind==JsonValueKind.Object&&e.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
    void ResetPoolView(){
        ClearFleet();baseAddress="";baseBalance=null;hourlyRate=null;confirmedBalance=null;payoutThreshold=null;online.Text=shares.Text=balance.Text=poolRate.Text=accrued.Text=pending.Text=paid.Text=payout.Text="—";payoutBar.Value=0;payoutNote.Text="Порог выплаты: —";poolStatus.Text="Пул: обновите статистику.";RenderForecast();
    }
    async Task<JsonDocument> FetchPool(string route,string address){
        using var r=await poolHttp.GetAsync("https://pool.kryptex.com/prl/api/"+route+"/"+Uri.EscapeDataString(address));
        r.EnsureSuccessStatusCode();var raw=await r.Content.ReadAsStringAsync();
        if(raw.Length>2000000)throw new IOException("Слишком большой ответ пула");
        return JsonDocument.Parse(raw);
    }
    async Task RefreshPool(){
        if(poolBusy||IsDisposed)return;
        await RefreshMarket();if(IsDisposed||Disposing)return;string address=wallet.Text.Trim().ToLowerInvariant();string name=worker.Text.Trim();
        if(!Program.ValidAddress(address)){poolStatus.Text="Пул: введите публичный адрес PRL";return;}
        poolBusy=true;refreshPool.Enabled=false;
        try{
            using var w=await FetchPool("v3/miner/workers",address);using var b=await FetchPool("v1/miner/balance",address);
            if(IsDisposed||Disposing||address!=wallet.Text.Trim().ToLowerInvariant())return;
            var rows=w.RootElement.GetProperty("results");
            if(rows.ValueKind!=JsonValueKind.Array)throw new FormatException("Неизвестный формат воркеров");
            int active=0;JsonElement mine=default;
            foreach(var row in rows.EnumerateArray()){if(Str(row,"status")=="online")active++;if(Str(row,"worker")==name)mine=row;}
            online.Text=active+" / "+rows.GetArrayLength();
            ReadFleet(rows);
            var valid=Number(mine,"valid");var stale=Number(mine,"stale");var invalid=Number(mine,"invalid");
            shares.Text=valid.HasValue&&stale.HasValue&&invalid.HasValue?valid.Value.ToString("0")+" / "+(stale.Value+invalid.Value).ToString("0"):"—";
            var hash=Number(mine,"avg_hashrate_30m");poolRate.Text=hash.HasValue?(hash.Value==0&&Str(mine,"status")=="online"?"0 · ждём шары":(hash.Value/1000000000000m).ToString("0.00")+" TH/s"):"—";
            var conf=Number(b.RootElement,"confirmed");var unconf=Number(b.RootElement,"unconfirmed");
            balance.Text=conf.HasValue?conf.Value.ToString("0.########"):"—";
            confirmedBalance=conf;payoutThreshold=Number(b.RootElement,"threshold");maturationSeconds=Number(b.RootElement,"maturation_time");
            pending.Text=unconf.HasValue?unconf.Value.ToString("0.########"):"—";
            accrued.Text=conf.HasValue&&unconf.HasValue?(conf.Value+unconf.Value).ToString("0.########"):"—";
            UpdatePayoutProgress();
            await RefreshPayouts(address);if(IsDisposed||Disposing||address!=wallet.Text.Trim().ToLowerInvariant())return;
            if(conf.HasValue&&unconf.HasValue){
                decimal total=conf.Value+unconf.Value;var now=DateTime.UtcNow;
                if(baseAddress!=address||!baseBalance.HasValue||total<baseBalance.Value||now-baseAt>TimeSpan.FromHours(24)){
                    baseAddress=address;baseBalance=total;baseAt=now;hourlyRate=null;
                }else hourlyRate=DashboardSelfTest.Hourly(baseBalance.Value,total,now-baseAt);
            }else hourlyRate=null;
            poolStatus.Text="Kryptex · обновлено "+DateTime.Now.ToString("HH:mm:ss")+" · неподтверждённый баланс "+(unconf?.ToString("0.######")??"—")+" PRL";
            RenderForecast();
        }catch(Exception e){
            if(!IsDisposed){ResetPoolView();poolStatus.Text="Пул недоступен: "+e.Message;}
        }finally{poolBusy=false;if(!IsDisposed)refreshPool.Enabled=true;}
    }

    async Task<JsonDocument> FetchMarket(string url){
        using var r=await poolHttp.GetAsync(url,HttpCompletionOption.ResponseHeadersRead);
        r.EnsureSuccessStatusCode();var raw=await r.Content.ReadAsStringAsync();
        if(raw.Length>2000000)throw new IOException("Слишком большой ответ API");
        return JsonDocument.Parse(raw);
    }
    async Task RefreshMarket(){
        if(marketBusy||IsDisposed)return;
        if(DateTime.UtcNow-marketAt<TimeSpan.FromMinutes(5)&&DateTime.UtcNow-priceAt<TimeSpan.FromMinutes(5))return;
        marketBusy=true;
        try{
            if(DateTime.UtcNow-marketAt>=TimeSpan.FromMinutes(5)){
                try{
                    using var j=await FetchMarket("https://pool.kryptex.com/prl/api/v1/pool/info");
                    var n=EarningsModel.ParseNetwork(j.RootElement);
                    if(n==null)throw new FormatException("Неизвестный формат сети");
                    network=n;marketAt=DateTime.UtcNow;
                }catch{network=null;}
            }
            if(DateTime.UtcNow-priceAt>=TimeSpan.FromMinutes(5)){
                try{
                    try{
                        using var ticker=await FetchMarket("https://api.exchange.coinbase.com/products/PEARL-USD/ticker");
                        using var fx=await FetchMarket("https://api.coinbase.com/v2/exchange-rates?currency=USD");
                        euroPrice=MarketModel.Euro(ticker.RootElement,fx.RootElement,DateTimeOffset.UtcNow);
                        priceSource="Coinbase PEARL/USD × USD/EUR";
                    }catch{
                        using var j=await FetchMarket("https://api.coingecko.com/api/v3/simple/price?ids=pearl-2&vs_currencies=eur&include_last_updated_at=true");
                        var v=j.RootElement.GetProperty("pearl-2");
                        decimal? e=Number(v,"eur"),t=Number(v,"last_updated_at");
                        if(!e.HasValue||e.Value<=0||!t.HasValue||t.Value>253402300799m)throw new FormatException();
                        var published=DateTimeOffset.FromUnixTimeSeconds((long)t.Value).UtcDateTime;
                        if(DateTime.UtcNow-published>TimeSpan.FromMinutes(30)||published-DateTime.UtcNow>TimeSpan.FromMinutes(5))throw new FormatException("Устаревший курс");
                        euroPrice=e;priceSource="CoinGecko pearl-2";
                    }
                    priceAt=DateTime.UtcNow;
                }catch{euroPrice=null;}
            }
        }finally{marketBusy=false;if(!IsDisposed&&!Disposing)RenderForecast();}
    }
    async Task RefreshPayouts(string address){
        try{
            using var j=await FetchPool("v1/miner/payouts",address);
            if(IsDisposed||Disposing||address!=wallet.Text.Trim().ToLowerInvariant())return;
            var count=Number(j.RootElement,"count");
            paid.Text=count.HasValue?count.Value.ToString("0"):"—";
        }catch{if(!IsDisposed&&!Disposing&&address==wallet.Text.Trim().ToLowerInvariant())paid.Text="—";}
    }
    void UpdatePayoutProgress(){
        if(!confirmedBalance.HasValue||!payoutThreshold.HasValue||payoutThreshold.Value<=0){payoutBar.Value=0;SetLabel(payout,"—");SetLabel(payoutNote,"Порог выплаты: —");return;}
        decimal t=payoutThreshold.Value,b=confirmedBalance.Value;
        payout.Text=Math.Max(0,t-b).ToString("0.########");
        payoutBar.Value=(int)(Math.Clamp(b/t,0,1)*1000);
        payoutNote.Text=b.ToString("0.########")+" / "+t.ToString("0.########")+" PRL подтверждено · "+(Math.Clamp(b/t,0,1)*100).ToString("0.0")+"% до порога. Автовыплаты раз в час после порога."+(maturationSeconds>0&&maturationSeconds<=604800?" Созревание по API ~"+(maturationSeconds.Value/3600).ToString("0.0")+" ч.":"");
    }
    void RenderForecast(){
        var n=DateTime.UtcNow-marketAt<TimeSpan.FromMinutes(15)?network:null;
        decimal? eur=price.Value>0?price.Value:DateTime.UtcNow-priceAt<TimeSpan.FromMinutes(15)?euroPrice:null;
        priceView.Text=eur.HasValue?eur.Value.ToString("0.0000")+" €":"—";
        RenderFleetEstimate(n,eur);
        marketStatus.Text=(n!=null?"Сеть "+(n.Hashrate/1000000000000000000m).ToString("0.00")+" EH/s · награда "+n.Reward.ToString("0.00")+" PRL · комиссия "+(n.Fee*100).ToString("0.0")+"% · "+marketAt.ToLocalTime().ToString("HH:mm"):"Данные сети недоступны")+
            " | "+(price.Value>0?"Курс вручную":eur.HasValue?priceSource+" · "+priceAt.ToLocalTime().ToString("HH:mm"):"Курс недоступен");
        SetLabel(cost,pcWatts.Value>0&&tariff.Value>0?(pcWatts.Value*24m/1000m*tariff.Value).ToString("0.00")+" €":"—");
        if(miner==null||!sessionRate.HasValue||DateTime.UtcNow-localRateAt>TimeSpan.FromMinutes(2)||n==null){
            ClearLocalForecast();SetLabel(forecastStatus,"Прогноз текущего ПК появится после запуска и получения свежего хешрейта/данных сети.");return;
        }
        decimal? daily=EarningsModel.Daily(sessionRate.Value,n);
        if(!daily.HasValue){ClearLocalForecast();SetLabel(forecastStatus,"Нет корректных данных для прогноза.");return;}
        decimal r=daily.Value;
        string Show(decimal coins)=>coins.ToString("0.000000")+" PRL"+(eur.HasValue?"\n"+(coins*eur.Value).ToString("0.0000")+" €":"");
        SetLabel(hour,Show(r/24));SetLabel(day,Show(r));SetLabel(week,Show(r*7));SetLabel(month,Show(r*30));
        string forecast="Расчёт текущего ПК, 24/7, после комиссии пула и 2% SRBMiner. Доход меняется. Фактические начисления во вкладке Баланс.";
        if(r>0&&confirmedBalance.HasValue&&payoutThreshold>0&&payoutThreshold>confirmedBalance)forecast+=" До порога ~"+((payoutThreshold.Value-confirmedBalance.Value)/r).ToString("0.0")+" суток по локальному прогнозу + подтверждение.";
        if(eur.HasValue&&pcWatts.Value>0&&tariff.Value>0){
            decimal gross=r*eur.Value,expense=pcWatts.Value*24m/1000m*tariff.Value,profit=gross-expense;
            net.Text=profit.ToString("0.00")+" €";
            net.ForeColor=profit>=0?Accent:Color.Salmon;
            forecast+=" Чистыми: "+(profit/24).ToString("0.0000")+" €/ч · "+(profit*7).ToString("0.00")+" €/7 дн · "+(profit*30).ToString("0.00")+" €/30 дн.";
        }else {SetLabel(net,"—");forecast+=" Для чистой прибыли нужен курс, тариф и мощность всего ПК.";}
        SetLabel(forecastStatus,forecast);
    }
    void ClearLocalForecast(){foreach(var l in new[]{hour,day,week,month,net})SetLabel(l,"—");}
}
