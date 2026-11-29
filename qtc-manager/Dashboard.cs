using System.Drawing;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Windows.Forms;
internal sealed partial class Manager
{
    static readonly Color Bg=Color.FromArgb(18,13,28), PanelColor=Color.FromArgb(38,27,54), Ink=Color.FromArgb(229,240,244), Muted=Color.FromArgb(156,180,191), Accent=Color.FromArgb(197,160,255);
    readonly Label[] metrics=Enumerable.Range(0,8).Select(_=>new Label()).ToArray();
    readonly Label estimate=new(){Dock=DockStyle.Fill,ForeColor=Ink,Font=new Font("Segoe UI",11),Padding=new Padding(8)};
    readonly Label source=new(){Dock=DockStyle.Fill,ForeColor=Muted,Padding=new Padding(8)};
    readonly Label gpuSummary=new(){Dock=DockStyle.Fill,ForeColor=Muted,Padding=new Padding(8)};
    readonly NumericUpDown tariff=new(){DecimalPlaces=3,Maximum=10,Increment=0.01m,Width=95};
    readonly NumericUpDown pcWatts=new(){Maximum=3000,Increment=10,Width=95};
    readonly NumericUpDown manualPrice=new(){DecimalPlaces=2,Maximum=1000000,Increment=1,Width=110};
    readonly System.Windows.Forms.Timer marketTimer=new(){Interval=60000};
    readonly System.Windows.Forms.Timer displayTimer=new(){Interval=3000};
    readonly List<decimal> samples=new();
    readonly Panel graph=new BufferedGraph(){Dock=DockStyle.Fill,BackColor=PanelColor};
    decimal? rateNow,wattsNow;
    DateTime rateAt,sessionAt;
    ForecastModel.Network? network;
    ForecastModel.Quote? quote;
    bool fetching;
    string priceError="",networkError="";
    sealed class BufferedGraph:Panel{public BufferedGraph(){DoubleBuffered=true;ResizeRedraw=true;}}
    static Label Info(string s)=>new(){Text=s,AutoSize=true,ForeColor=Muted,Margin=new Padding(5,9,5,4)};
    static void ThemeButton(Button b)
    {
        b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderColor=Color.FromArgb(64,85,97);
        b.BackColor=PanelColor;b.ForeColor=Ink;b.Padding=new Padding(9,4,9,4);b.Margin=new Padding(4);b.AutoSize=true;
    }
    static TabPage Page(string title)=>new(title){BackColor=Bg,ForeColor=Ink,Padding=new Padding(10)};
    void BuildDashboard()
    {
        SuspendLayout();Text="HyperSearch / Quantus Mining "+Program.Version;
        Size=new Size(1040,750);MinimumSize=new Size(780,600);Font=new Font("Segoe UI",10);BackColor=Bg;ForeColor=Ink;
        var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Padding=new Padding(14)};
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,42));root.RowStyles.Add(new RowStyle(SizeType.Absolute,76));root.RowStyles.Add(new RowStyle(SizeType.Absolute,52));root.RowStyles.Add(new RowStyle(SizeType.Absolute,48));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var heading=new Label{Text="HYPERSEARCH  /  MINING STUDIO  •  "+Program.Version,Font=new Font("Segoe UI",16,FontStyle.Bold),ForeColor=Accent,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
        root.Controls.Add(heading,0,0);
        root.Controls.Add(BuildCoinSelector(),0,1);
        var toolbar=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,AutoScroll=true};
        foreach(var b in new[]{start,stop,update,pool,browser}){ThemeButton(b);toolbar.Controls.Add(b);}
        start.BackColor=Accent;start.ForeColor=Bg;stop.BackColor=Color.FromArgb(102,44,48);
        root.Controls.Add(toolbar,0,2);
        state.AutoSize=false;state.Dock=DockStyle.Fill;state.ForeColor=Accent;state.TextAlign=ContentAlignment.MiddleLeft;state.Font=new Font("Segoe UI",11,FontStyle.Bold);root.Controls.Add(state,0,3);
        var tabs=new TabControl{Dock=DockStyle.Fill};root.Controls.Add(tabs,0,4);
        var overview=Page("Обзор");var earnings=Page("Доходность");var settings=Page("Настройки");var journal=Page("Журнал");
        var balances=Page("Баланс QTC");var multi=Page("Кошельки");tabs.TabPages.AddRange(new[]{overview,multi,balances,earnings,settings,journal});BuildBalance(balances);BuildMultiMining(multi);
        var main=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3};main.RowStyles.Add(new RowStyle(SizeType.Absolute,210));main.RowStyles.Add(new RowStyle(SizeType.Absolute,48));main.RowStyles.Add(new RowStyle(SizeType.Percent,100));overview.Controls.Add(main);
        var tiles=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4,RowCount=2};
        for(int i=0;i<4;i++)tiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,25));
        for(int i=0;i<2;i++)tiles.RowStyles.Add(new RowStyle(SizeType.Percent,50));
        string[] labels={"Хешрейт · MH/s","Температура GPU","Мощность GPU","MH/s на ватт","Принято shares","Отклонено shares","Время сеанса","Прогноз € / 24 ч"};
        for(int i=0;i<8;i++){
            var tile=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,BackColor=PanelColor,Margin=new Padding(4),Padding=new Padding(8)};
            tile.RowStyles.Add(new RowStyle(SizeType.Absolute,30));tile.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            tile.Controls.Add(new Label{Text=labels[i],Dock=DockStyle.Fill,ForeColor=Muted,TextAlign=ContentAlignment.MiddleLeft},0,0);
            var v=metrics[i];v.Dock=DockStyle.Fill;v.Text="—";v.ForeColor=Accent;v.Font=new Font("Segoe UI",18,FontStyle.Bold);v.TextAlign=ContentAlignment.MiddleLeft;v.AutoEllipsis=true;tile.Controls.Add(v,0,1);
            tiles.Controls.Add(tile,i%4,i/4);
        }
        main.Controls.Add(tiles,0,0);main.Controls.Add(gpuSummary,0,1);main.Controls.Add(graph,0,2);
        graph.Paint+=(_,e)=>{
            var g=e.Graphics;var rect=graph.ClientRectangle;if(rect.Width<100||rect.Height<60)return;
            using var brush=new SolidBrush(Muted);using var pen=new Pen(Color.FromArgb(60,78,88));using var line=new Pen(Accent,2);
            g.DrawString("Хешрейт · текущий сеанс (до 120 замеров)",Font,brush,10,8);
            int left=60,top=35,w=rect.Width-75,h=rect.Height-55;if(w<=0||h<=0)return;
            decimal max=samples.Count==0?1:Math.Max(1,samples.Max()*1.1m);
            for(int i=0;i<=4;i++){float y=top+h*i/4f;g.DrawLine(pen,left,y,left+w,y);g.DrawString((max*(4-i)/4).ToString("0.#"),Font,brush,3,y-9);}
            if(samples.Count>1){var pts=samples.Select((v,i)=>new PointF(left+w*i/(float)(samples.Count-1),top+h*(1-(float)(v/max)))).ToArray();g.DrawLines(line,pts);}
        };
        var ep=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4};
        ep.RowStyles.Add(new RowStyle(SizeType.Absolute,72));ep.RowStyles.Add(new RowStyle(SizeType.Percent,100));ep.RowStyles.Add(new RowStyle(SizeType.Absolute,80));ep.RowStyles.Add(new RowStyle(SizeType.Absolute,46));
        var inputs=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=true,AutoScroll=true};
        inputs.Controls.AddRange(new Control[]{Info("€ / кВт·ч"),tariff,Info("Весь ПК, Вт"),pcWatts,Info("Цена QTC € (0 = авто)"),manualPrice});
        ep.Controls.Add(inputs,0,0);ep.Controls.Add(estimate,0,1);ep.Controls.Add(source,0,2);
        var refresh=new Button{Text="Обновить данные сети и курса",AutoSize=true};ThemeButton(refresh);refresh.Click+=async(_,_)=>await RefreshMarket();ep.Controls.Add(refresh,0,3);earnings.Controls.Add(ep);
        var cfg=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true};
        foreach(var t in new[]{wallet,worker,engine}){t.BackColor=PanelColor;t.ForeColor=Ink;t.BorderStyle=BorderStyle.FixedSingle;t.Width=620;}
        cfg.Controls.Add(Info("Получатель QTC (подтверждается перед запуском)"));cfg.Controls.Add(wallet);cfg.Controls.Add(Info("Имя воркера"));cfg.Controls.Add(worker);
        cfg.Controls.Add(Info("Официальное ядро CUDA 1.0.8"));cfg.Controls.Add(engine);ThemeButton(docs);ThemeButton(choose);cfg.Controls.Add(docs);cfg.Controls.Add(choose);
        cfg.Controls.Add(Info("Без лимита времени · лимит GPU ≤110 Вт · стоп при 75 °C."));
        cfg.Controls.Add(Info("Баланс, воркеры и выплаты: кнопка «Статистика пула»."));
        settings.Controls.Add(cfg);journal.Controls.Add(log);log.Dock=DockStyle.Fill;
        Controls.Add(root);RefreshCoinControls();
        LoadEconomy();foreach(var n in new[]{tariff,pcWatts,manualPrice}){n.BackColor=PanelColor;n.ForeColor=Ink;n.ValueChanged+=(_,_)=>{SaveEconomy();RenderEstimate();};}
        marketTimer.Tick+=async(_,_)=>await RefreshMarket();displayTimer.Tick+=(_,_)=>RenderEstimate();ResumeLayout();
    }
    record Economy(decimal Tariff,decimal Watts,decimal Price);
    string EconomyFile=>Path.Combine(dir,"economy.json");
    void LoadEconomy(){try{if(File.Exists(EconomyFile)){var e=JsonSerializer.Deserialize<Economy>(File.ReadAllText(EconomyFile));if(e!=null){tariff.Value=Math.Clamp(e.Tariff,0,tariff.Maximum);pcWatts.Value=Math.Clamp(e.Watts,0,pcWatts.Maximum);manualPrice.Value=Math.Clamp(e.Price,0,manualPrice.Maximum);}}}catch{}}
    void SaveEconomy(){try{Directory.CreateDirectory(dir);File.WriteAllText(EconomyFile,JsonSerializer.Serialize(new Economy(tariff.Value,pcWatts.Value,manualPrice.Value)));}catch{}}
    void SetMetric(int i,string text){if(metrics[i].Text!=text)metrics[i].Text=text;}
    void RecordGpu(Program.Gpu g){wattsNow=g.Watts;SetMetric(1,g.Temp.ToString("0.0")+" °C");SetMetric(2,g.Watts.ToString("0.0")+" W");gpuSummary.Text=g.Name+"  |  лимит "+g.Limit+" W  |  драйвер "+g.Driver;RenderEstimate();}
    void RecordSample(string rate,string ok,string bad,string raw)
    {
        if(!decimal.TryParse(rate,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var m)||m<0||m>1000000)return;
        rateNow=m;rateAt=DateTime.UtcNow;
        SetMetric(0,m.ToString("0.00"));SetMetric(4,ok);SetMetric(5,bad);
        samples.Add(m);if(samples.Count>120)samples.RemoveAt(0);graph.Invalidate();RenderEstimate();
    }
    void ResetSessionMetrics(){samples.Clear();graph.Invalidate();rateNow=null;sessionAt=DateTime.UtcNow;SetMetric(4,"0");SetMetric(5,"0");RenderEstimate();}
    void ClearLive(){rateNow=null;SetMetric(0,"—");SetMetric(3,"—");SetMetric(6,"—");SetMetric(7,"—");RenderEstimate();}
    async Task RefreshMarket()
    {
        if(fetching||IsDisposed)return;fetching=true;
        using var http=ForecastModel.NewClient();
        try{try{var s=await http.GetStringAsync("https://qtcscan.com/explorer-data.json");network=ForecastModel.ParseNetwork(s,DateTimeOffset.UtcNow);networkError=network==null?"Нет свежих данных сети":"";}catch{network=null;networkError="Сеть API недоступна";}
            try{var s=await http.GetStringAsync("https://api.coingecko.com/api/v3/simple/price?ids=quantus&vs_currencies=eur&include_last_updated_at=true");quote=ForecastModel.ParseQuote(s,DateTimeOffset.UtcNow);priceError=quote==null?"Нет свежего курса":"";}catch{quote=null;priceError="Курс API недоступен";}
        }finally{fetching=false;if(!IsDisposed)RenderEstimate();}
    }
    void RenderEstimate()
    {
        if(IsDisposed)return;
        if(activeCoin=="CPAY"){
            bool live=miner!=null&&rateNow.HasValue&&DateTime.UtcNow-rateAt<TimeSpan.FromSeconds(30);
            if(!live)SetMetric(0,"—");
            SetMetric(3,live&&wattsNow>0?(rateNow!.Value/wattsNow!.Value).ToString("0.00"):"—");
            SetMetric(6,miner!=null?(DateTime.UtcNow-sessionAt).ToString(@"d\.hh\:mm\:ss"):"—");SetMetric(7,"—");
            estimate.Text="CPAY: расчёт доступен в Multi Mining на сайте. Прогноз QTC к CPAY не применяется. Shares и баланс CPAY проверяйте в официальном пуле.";
            source.Text="Данные хешрейта CPAY из официального ядра; температура и мощность из nvidia-smi.";return;
        }
        bool fresh=miner!=null&&rateNow.HasValue&&DateTime.UtcNow-rateAt<TimeSpan.FromSeconds(30);
        if(!fresh)SetMetric(0,"—");
        SetMetric(3,fresh&&wattsNow>0?(rateNow!.Value/wattsNow!.Value).ToString("0.00"):"—");
        SetMetric(6,miner!=null?(DateTime.UtcNow-sessionAt).ToString(@"d\.hh\:mm\:ss"):"—");
        var n=network!=null&&ForecastModel.FreshNetwork(network)?network:null;
        decimal? price=manualPrice.Value>0?manualPrice.Value:quote!=null&&ForecastModel.FreshQuote(quote)?quote.Eur:null;
        decimal? daily=null;if(fresh&&n!=null&&rateNow!.Value*1000000m<=n.Hashrate)daily=ForecastModel.Daily(rateNow.Value,n);
        decimal? gross=daily*price;
        decimal? cost=pcWatts.Value>0&&tariff.Value>0?ForecastModel.Cost(pcWatts.Value,tariff.Value):null;
        SetMetric(7,gross.HasValue?gross.Value.ToString("0.000")+" €":"—");
        string fmt(decimal? v,string pattern="0.00")=>v.HasValue?v.Value.ToString(pattern):"—";
        estimate.Text="ОЦЕНКА ДЛЯ НЕПРЕРЫВНЫХ 24 ЧАСОВ, НЕ НАЧИСЛЕНИЯ\n\n"+
            "Добыча: "+fmt(daily,"0.000000")+" QTC / сутки   |   "+fmt(daily*30,"0.0000")+" QTC / 30 дней\n\n"+
            "Валовой доход: "+fmt(gross,"0.000")+" € / сутки   |   "+fmt(gross*30)+" € / 30 дней\n\n"+
            "Электричество (весь ПК): "+fmt(cost)+" € / сутки   |   "+fmt(cost*30)+" € / 30 дней\n\n"+
            "После электричества: "+fmt(gross-cost)+" € / сутки   |   "+fmt((gross-cost)*30)+" € / 30 дней\n\n"+
            "Введи тариф и замер всей системы из розетки. Ноль означает неизвестно. Комиссии и удача PPLNS не учтены. Сеанс продолжается до ручной или защитной остановки.";
        source.Text=(n!=null?$"Сеть: {n.Hashrate/1e12m:0.00} TH/s · {n.Reward:0.0000} QTC/блок · {n.Seconds:0.0} с (qtcscan, {n.Observed.ToLocalTime():HH:mm:ss})":networkError+" / устарело")+"\n"+(price.HasValue?$"QTC: {price:0.00} € · "+(manualPrice.Value>0?"вручную":"CoinGecko") :priceError+" / введите цену вручную")+"\nРеальные начисления — на вкладке «Баланс», история выплат — на сайте пула.";
    }
}
