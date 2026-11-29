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
    readonly Label localRate=Value(),gpuTemp=Value(),power=Value(),elapsed=Value(),online=Value(),shares=Value(),balance=Value(),poolRate=Value(),hour=Value(),day=Value(),month=Value(),net=Value();
    readonly Label poolStatus=new(){AutoSize=true,Text="Пул: введите кошелёк",ForeColor=Muted}, forecastStatus=new(){AutoSize=true,Text="Прогноз появится после накопления данных.",ForeColor=Muted};
    readonly Button refreshPool=new(){Text="Обновить пул",AutoSize=true};
    readonly NumericUpDown price=new(){DecimalPlaces=4,Maximum=1000000,Minimum=0,Increment=.01m,Width=100},tariff=new(){DecimalPlaces=3,Maximum=100,Minimum=0,Increment=.01m,Width=100},pcWatts=new(){Maximum=100000,Minimum=0,Increment=10,Width=100};
    readonly System.Windows.Forms.Timer poolTimer=new(){Interval=60000};
    readonly HttpClient poolHttp=new(){Timeout=TimeSpan.FromSeconds(10)};
    bool poolBusy;
    DateTime sessionStart,baseAt;
    string baseAddress="";
    decimal? baseBalance, hourlyRate,sessionRate;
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
        foreach(var b in new[]{start,stop,download,refreshPool,Link("Веб-панель",Program.Panel),Link("Пул",Program.PoolPage),Link("Калькулятор PRL",Program.PoolPage+"/mining-calculator")}){if(b!=start)StyleButton(b);buttons.Controls.Add(b);}
        root.Controls.Add(buttons);state.ForeColor=Accent;gpu.ForeColor=Muted;root.Controls.Add(state);root.Controls.Add(gpu);
        root.Controls.Add(RowCards(("Локальный хешрейт",localRate),("GPU / температура",gpuTemp),("GPU / мощность",power),("Время сессии",elapsed)));
        root.Controls.Add(RowCards(("Воркеры онлайн",online),("Принято / отклонено¹",shares),("Подтв. баланс PRL¹",balance),("Хешрейт пула 30м¹",poolRate)));
        root.Controls.Add(poolStatus);root.Controls.Add(Caption("¹ Данные Kryptex: решения и хешрейт текущего воркера, баланс и онлайн — всего кошелька."));
        root.Controls.Add(new Label{Text="ДОХОДНОСТЬ  /  ПРОГНОЗ 24/7",AutoSize=true,ForeColor=Accent,Font=new Font("Segoe UI",13,FontStyle.Bold),Margin=new Padding(0,12,0,4)});
        root.Controls.Add(RowCards(("За час · PRL",hour),("За сутки · PRL",day),("За 30 дней · PRL",month),("Чистыми / сутки · €",net)));
        var inputs=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,WrapContents=true};
        foreach(var pair in new[]{("Цена PRL, € (ввод)",price),("Тариф €/кВт·ч (ввод)",tariff),("Весь ПК, Вт (ввод)",pcWatts)}){
            pair.Item2.BackColor=Surface;pair.Item2.ForeColor=Ink;inputs.Controls.Add(Caption(pair.Item1));inputs.Controls.Add(pair.Item2);
        }
        root.Controls.Add(inputs);root.Controls.Add(forecastStatus);
        root.Controls.Add(Caption("Прогноз по приросту общего баланса за ≥15 мин; сбрасывается при выплате/смене адреса. Не гарантирует доход. Цена и расходы вводятся вручную; 0 = не задано."));
        root.Controls.Add(Caption("Локальная сессия до 60 мин · запуск ≤60°C · стоп ≥75°C или потеря датчика · подтверждение владельца обязательно."));
        root.Controls.Add(new Label{Text="ЖУРНАЛ  /  LIVE",AutoSize=true,ForeColor=Accent,Font=new Font("Segoe UI",12,FontStyle.Bold),Margin=new Padding(0,12,0,4)});
        log.BackColor=Surface;log.ForeColor=Ink;log.BorderStyle=BorderStyle.None;log.Dock=DockStyle.Fill;log.MinimumSize=new Size(0,190);log.Height=190;
        root.Controls.Add(log);
    }
    void ReadMinerLine(string s){
        var rate=DashboardSelfTest.Rate(s);
        if(rate.HasValue){sessionRate=rate;localRate.Text=rate.Value.ToString("0.00")+" TH/s";}
    }
    static decimal? Number(JsonElement e,string key){
        if(e.ValueKind!=JsonValueKind.Object||!e.TryGetProperty(key,out var v))return null;
        if(v.ValueKind==JsonValueKind.Number&&v.TryGetDecimal(out var n)&&n>=0)return n;
        if(v.ValueKind==JsonValueKind.String&&decimal.TryParse(v.GetString(),NumberStyles.Float,CultureInfo.InvariantCulture,out n)&&n>=0)return n;
        return null;
    }
    static string? Str(JsonElement e,string key)=>e.ValueKind==JsonValueKind.Object&&e.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
    void ResetPoolView(){
        baseAddress="";baseBalance=null;hourlyRate=null;online.Text=shares.Text=balance.Text=poolRate.Text="—";poolStatus.Text="Пул: обновите статистику.";RenderForecast();
    }
    async Task<JsonDocument> FetchPool(string route,string address){
        using var r=await poolHttp.GetAsync("https://pool.kryptex.com/prl/api/"+route+"/"+Uri.EscapeDataString(address));
        r.EnsureSuccessStatusCode();var raw=await r.Content.ReadAsStringAsync();
        if(raw.Length>2000000)throw new IOException("Слишком большой ответ пула");
        return JsonDocument.Parse(raw);
    }
    async Task RefreshPool(){
        if(poolBusy||IsDisposed)return;string address=wallet.Text.Trim().ToLowerInvariant();string name=worker.Text.Trim();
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
            var valid=Number(mine,"valid");var stale=Number(mine,"stale");var invalid=Number(mine,"invalid");
            shares.Text=valid.HasValue&&stale.HasValue&&invalid.HasValue?valid.Value.ToString("0")+" / "+(stale.Value+invalid.Value).ToString("0"):"—";
            var hash=Number(mine,"avg_hashrate_30m");poolRate.Text=hash.HasValue?(hash.Value/1000000000000m).ToString("0.00")+" TH/s":"—";
            var conf=Number(b.RootElement,"confirmed");var unconf=Number(b.RootElement,"unconfirmed");
            balance.Text=conf.HasValue?conf.Value.ToString("0.######"):"—";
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
    void RenderForecast(){
        hour.Text=day.Text=month.Text=net.Text="—";
        if(!hourlyRate.HasValue){forecastStatus.Text="Недостаточно начислений для оценки. Используйте официальный калькулятор PRL.";return;}
        decimal r=hourlyRate.Value;hour.Text=r.ToString("0.######");day.Text=(r*24).ToString("0.######");month.Text=(r*720).ToString("0.######");
        if(price.Value>0){
            decimal gross=r*24*price.Value;
            forecastStatus.Text="Выручка всего кошелька: "+(gross/24).ToString("0.0000")+" €/ч · "+gross.ToString("0.00")+" €/сут · "+(gross*30).ToString("0.00")+" €/30 дней.";
            if(pcWatts.Value>0&&tariff.Value>0){net.Text=(gross-pcWatts.Value*24m/1000m*tariff.Value).ToString("0.00");forecastStatus.Text+=" Чистыми только если указаны суммарные расходы всех воркеров.";}
        }else forecastStatus.Text="Оценка PRL по изменению баланса всего кошелька. Введите цену для пересчёта в евро.";
    }
}