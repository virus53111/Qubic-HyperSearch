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
    static Label Value()=>new(){AutoSize=true,Text="—",Font=new Font("Segoe UI",18,FontStyle.Bold),ForeColor=Ink,Margin=new Padding(0,6,0,2)};
    static Label Caption(string s)=>new(){AutoSize=true,Text=s,ForeColor=Muted,Font=new Font("Segoe UI",9),Margin=new Padding(0,4,0,2)};
    static TableLayoutPanel Stack(int columns=1)=>new(){Dock=DockStyle.Fill,AutoSize=true,ColumnCount=columns,Margin=new Padding(0),Padding=new Padding(0)};
    static void StyleButton(Button b,bool primary=false){
        b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderColor=Edge;b.BackColor=primary?Accent:Surface;b.ForeColor=primary?Bg:Ink;b.Font=new Font("Segoe UI",10,FontStyle.Bold);b.Padding=new Padding(10,4,10,4);b.AutoSize=true;b.MinimumSize=new Size(0,38);
    }
    static Control Card(string title,Label value){
        var p=new FlowLayoutPanel{FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoSize=true,Dock=DockStyle.Fill,BackColor=Surface,Padding=new Padding(14,10,14,10),Margin=new Padding(0,0,8,8)};
        p.Controls.Add(Caption(title));p.Controls.Add(value);return p;
    }
    static Control RowCards(params (string,Label)[] items){
        var g=Stack(items.Length);foreach(var item in items){g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/items.Length));g.Controls.Add(Card(item.Item1,item.Item2));}return g;
    }
    void BuildDashboard(){
        Text="Pearl Mining Manager "+Program.Version;Width=1160;Height=850;MinimumSize=new Size(800,650);StartPosition=FormStartPosition.CenterScreen;
        BackColor=Bg;ForeColor=Ink;Font=new Font("Segoe UI",10);AutoScaleMode=AutoScaleMode.Dpi;
        var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Bg};Controls.Add(scroll);
        var root=Stack();root.Dock=DockStyle.Top;root.Padding=new Padding(20);scroll.Controls.Add(root);
        var header=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,WrapContents=true,Margin=new Padding(0,0,0,12)};
        header.Controls.Add(new Label{Text="PEARL  /  CONTROL CENTER",Font=new Font("Segoe UI",23,FontStyle.Bold),ForeColor=Accent,AutoSize=true});
        header.Controls.Add(Caption("v"+Program.Version+"   ·   PRL / NVIDIA"));
        root.Controls.Add(header);
        var fields=Stack(3);fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,130));fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        foreach(var t in new[]{wallet,worker,exe}){t.BackColor=Surface;t.ForeColor=Ink;t.BorderStyle=BorderStyle.FixedSingle;t.Font=new Font("Segoe UI",11);}
        fields.Controls.Add(Caption("Получатель PRL"),0,0);fields.Controls.Add(wallet,1,0);var wlink=Link("Кошелёк",Program.WalletPage);StyleButton(wlink);fields.Controls.Add(wlink,2,0);
        fields.Controls.Add(Caption("Имя воркера"),0,1);fields.Controls.Add(worker,1,1);
        fields.Controls.Add(Caption("Ядро"),0,2);fields.Controls.Add(exe,1,2);StyleButton(choose);fields.Controls.Add(choose,2,2);
        root.Controls.Add(fields);
        var buttons=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,WrapContents=true,Margin=new Padding(0,8,0,6)};
        StyleButton(start,true);StyleButton(stop);StyleButton(download);StyleButton(refreshPool);
        foreach(var b in new[]{start,stop,download,refreshPool,updateButton,exportButton,importButton,Link("Веб-панель",Program.Panel),Link("Пул",Program.PoolPage),Link("Калькулятор PRL",Program.PoolPage+"/mining-calculator")}){if(b!=start)StyleButton(b);buttons.Controls.Add(b);}
        root.Controls.Add(buttons);state.ForeColor=Accent;gpu.ForeColor=Muted;root.Controls.Add(state);root.Controls.Add(gpu);
        root.Controls.Add(MarketAndEvents());
        root.Controls.Add(RowCards(("Локальный хешрейт",localRate),("GPU / температура",gpuTemp),("GPU / мощность",power),("Время сессии",elapsed)));
        root.Controls.Add(RowCards(("Воркеры онлайн",online),("Принято / отклонено¹",shares),("Подтв. баланс PRL¹",balance),("Хешрейт пула 30м¹",poolRate)));
        root.Controls.Add(poolStatus);root.Controls.Add(Caption("¹ Данные Kryptex: решения и хешрейт текущего воркера, баланс и онлайн — всего кошелька."));
        root.Controls.Add(RowCards(("На пуле всего · PRL",accrued),("Ожидает подтверждения · PRL",pending),("Выплаты · записей",paid),("До выплаты · PRL",payout)));
        root.Controls.Add(payoutBar);root.Controls.Add(payoutNote);
        root.Controls.Add(FleetPanel());
        root.Controls.Add(new Label{Text="ДОХОДНОСТЬ  /  ПРОГНОЗ 24/7",AutoSize=true,ForeColor=Accent,Font=new Font("Segoe UI",13,FontStyle.Bold),Margin=new Padding(0,12,0,4)});
        root.Controls.Add(RowCards(("За час · PRL / €",hour),("За сутки · PRL / €",day),("За 7 дней · PRL / €",week),("За 30 дней · PRL / €",month)));
        root.Controls.Add(RowCards(("Курс PRL · €",priceView),("Электричество / сутки · €",cost),("Чистыми / сутки · €",net)));
        root.Controls.Add(marketStatus);
        var inputs=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,WrapContents=true};
        foreach(var pair in new[]{("Цена вручную (0 = авто)",price),("Тариф €/кВт·ч (ввод)",tariff),("Весь ПК, Вт (ввод)",pcWatts)}){
            pair.Item2.BackColor=Surface;pair.Item2.ForeColor=Ink;inputs.Controls.Add(Caption(pair.Item1));inputs.Controls.Add(pair.Item2);
        }
        root.Controls.Add(inputs);root.Controls.Add(forecastStatus);
        root.Controls.Add(Caption("Прогноз текущего ПК при непрерывной работе: локальный TH/s × доля сети × награда × комиссии. Не начисления. Курс: Coinbase или CoinGecko. Введите тариф и замер всего ПК для расчёта чистой прибыли."));
        root.Controls.Add(Caption("Локальная сессия до 60 мин · запуск ≤60°C · стоп ≥75°C или потеря датчика · подтверждение владельца обязательно."));
        root.Controls.Add(new Label{Text="ЖУРНАЛ  /  LIVE",AutoSize=true,ForeColor=Accent,Font=new Font("Segoe UI",12,FontStyle.Bold),Margin=new Padding(0,12,0,4)});
        log.BackColor=Surface;log.ForeColor=Ink;log.BorderStyle=BorderStyle.None;log.Dock=DockStyle.Fill;log.MinimumSize=new Size(0,190);log.Height=190;
        root.Controls.Add(log);
    }
    void ReadMinerLine(string s){
        var rate=DashboardSelfTest.Rate(s);
        if(rate.HasValue){sessionRate=rate;localRateAt=DateTime.UtcNow;localRate.Text=rate.Value.ToString("0.00")+" TH/s";RenderForecast();}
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
        payoutBar.Value=0;payout.Text="—";payoutNote.Text="Порог выплаты: —";
        if(!confirmedBalance.HasValue||!payoutThreshold.HasValue||payoutThreshold.Value<=0)return;
        decimal t=payoutThreshold.Value,b=confirmedBalance.Value;
        payout.Text=Math.Max(0,t-b).ToString("0.########");
        payoutBar.Value=(int)(Math.Clamp(b/t,0,1)*1000);
        payoutNote.Text=b.ToString("0.########")+" / "+t.ToString("0.########")+" PRL подтверждено · "+(Math.Clamp(b/t,0,1)*100).ToString("0.0")+"% до порога. Автовыплаты раз в час после порога."+(maturationSeconds>0&&maturationSeconds<=604800?" Созревание по API ~"+(maturationSeconds.Value/3600).ToString("0.0")+" ч.":"");
    }
    void RenderForecast(){
        hour.Text=day.Text=week.Text=month.Text=net.Text=cost.Text="—";
        var n=DateTime.UtcNow-marketAt<TimeSpan.FromMinutes(15)?network:null;
        decimal? eur=price.Value>0?price.Value:DateTime.UtcNow-priceAt<TimeSpan.FromMinutes(15)?euroPrice:null;
        priceView.Text=eur.HasValue?eur.Value.ToString("0.0000")+" €":"—";
        RenderFleetEstimate(n,eur);
        marketStatus.Text=(n!=null?"Сеть "+(n.Hashrate/1000000000000000000m).ToString("0.00")+" EH/s · награда "+n.Reward.ToString("0.00")+" PRL · комиссия "+(n.Fee*100).ToString("0.0")+"% · "+marketAt.ToLocalTime().ToString("HH:mm"):"Данные сети недоступны")+
            " | "+(price.Value>0?"Курс вручную":eur.HasValue?priceSource+" · "+priceAt.ToLocalTime().ToString("HH:mm"):"Курс недоступен");
        if(pcWatts.Value>0&&tariff.Value>0)cost.Text=(pcWatts.Value*24m/1000m*tariff.Value).ToString("0.00")+" €";
        if(miner==null||!sessionRate.HasValue||DateTime.UtcNow-localRateAt>TimeSpan.FromMinutes(2)||n==null){
            forecastStatus.Text="Прогноз текущего ПК появится после запуска и получения свежего хешрейта/данных сети.";return;
        }
        decimal? daily=EarningsModel.Daily(sessionRate.Value,n);
        if(!daily.HasValue){forecastStatus.Text="Нет корректных данных для прогноза.";return;}
        decimal r=daily.Value;
        string Show(decimal coins)=>coins.ToString("0.000000")+" PRL"+(eur.HasValue?"\n"+(coins*eur.Value).ToString("0.0000")+" €":"");
        hour.Text=Show(r/24);day.Text=Show(r);week.Text=Show(r*7);month.Text=Show(r*30);
        forecastStatus.Text="Расчёт текущего ПК, 24/7, после комиссии пула и 2% SRBMiner. Доход меняется. Фактические начисления указаны выше.";
        if(r>0&&confirmedBalance.HasValue&&payoutThreshold>0&&payoutThreshold>confirmedBalance)forecastStatus.Text+=" До порога ~"+((payoutThreshold.Value-confirmedBalance.Value)/r).ToString("0.0")+" суток по локальному прогнозу + подтверждение.";
        if(eur.HasValue&&pcWatts.Value>0&&tariff.Value>0){
            decimal gross=r*eur.Value,expense=pcWatts.Value*24m/1000m*tariff.Value,profit=gross-expense;
            net.Text=profit.ToString("0.00")+" €";
            net.ForeColor=profit>=0?Accent:Color.Salmon;
            forecastStatus.Text+=" Чистыми: "+(profit/24).ToString("0.0000")+" €/ч · "+(profit*7).ToString("0.00")+" €/7 дн · "+(profit*30).ToString("0.00")+" €/30 дн.";
        }else forecastStatus.Text+=" Для чистой прибыли нужен курс, тариф и мощность всего ПК.";
    }
}
