using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;

internal static class FleetModel {
    internal sealed record Candle(long Time,decimal Open,decimal High,decimal Low,decimal Close);
    internal sealed record Worker(string Name,string Status,decimal? Th,decimal? Accepted,string Agent,string Country);
    internal sealed record Update(Version Version,string Url,string Sha,long Size);
    internal static decimal? Read(JsonElement e,string k)=>EarningsModel.Read(e,k);
    internal static string Text(JsonElement e,string k)=>e.ValueKind==JsonValueKind.Object&&e.TryGetProperty(k,out var v)&&v.ValueKind==JsonValueKind.String?(v.GetString()??""):"";
    internal static List<Candle> Candles(JsonElement e){
        if(e.ValueKind!=JsonValueKind.Array||e.GetArrayLength()>300)throw new FormatException("Формат OHLC");
        var list=new List<Candle>();
        long prior=0;
        foreach(var row in e.EnumerateArray()){
            if(row.ValueKind!=JsonValueKind.Array||row.GetArrayLength()!=5||!row[0].TryGetInt64(out long t)||t<=prior||t>253402300799999L||
              !row[1].TryGetDecimal(out var o)||!row[2].TryGetDecimal(out var h)||!row[3].TryGetDecimal(out var l)||!row[4].TryGetDecimal(out var c)||
              l<=0||h>1000000||h<Math.Max(o,c)||l>Math.Min(o,c))throw new FormatException("Неверная свеча");
            list.Add(new(t,o,h,l,c));prior=t;
        }
        return list;
    }
    internal static List<Worker> Workers(JsonElement rows){
        var list=new List<Worker>();
        if(rows.ValueKind!=JsonValueKind.Array)throw new FormatException("Воркеры");
        foreach(var x in rows.EnumerateArray()){
            string name=Text(x,"worker");if(name.Length==0)continue;
            var rate=Read(x,"avg_hashrate_30m");if(rate<0||rate>1e24m)rate=null;
            var valid=Read(x,"valid");if(valid<0)valid=null;
            string status=Text(x,"status");
            list.Add(new(name,status,rate.HasValue?rate.Value/1e12m:null,valid,Text(x,"agent"),Text(x,"country")));
        }
        return list;
    }
    internal static decimal? Total(List<Worker> rows){
        var active=rows.Where(x=>x.Status=="online").ToArray();
        return active.Any(x=>!x.Th.HasValue)?null:active.Sum(x=>x.Th!.Value);
    }
    internal static Update? Release(JsonElement list,Version installed){
        if(list.ValueKind!=JsonValueKind.Array)return null;
        Update? best=null;
        foreach(var r in list.EnumerateArray()){
            if(!r.TryGetProperty("draft",out var draft)||draft.ValueKind!=JsonValueKind.False||!r.TryGetProperty("prerelease",out var pre)||pre.ValueKind!=JsonValueKind.False)continue;
            string tag=Text(r,"tag_name");
            if(!Regex.IsMatch(tag,@"\Apearl-v[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z")||!Version.TryParse(tag[7..],out var ver)||ver<=installed||(best!=null&&ver<=best.Version))continue;
            if(!r.TryGetProperty("assets",out var assets)||assets.ValueKind!=JsonValueKind.Array)continue;
            foreach(var a in assets.EnumerateArray()){
                if(Text(a,"name")!="PearlMiningManager-Setup.exe")continue;
                string url=Text(a,"browser_download_url"),sha=Text(a,"digest");
                if(url!="https://github.com/virus53111/Qubic-HyperSearch/releases/download/"+tag+"/PearlMiningManager-Setup.exe"||
                   !Regex.IsMatch(sha,@"\Asha256:[a-f0-9]{64}\z")||!a.TryGetProperty("size",out var s)||!s.TryGetInt64(out long size)||size<100000||size>200000000)continue;
                best=new(ver,url,sha[7..],size);
            }
        }
        return best;
    }
    internal static string WalletFrom(JsonElement j){
        if(j.ValueKind!=JsonValueKind.Object||Text(j,"format")!="pearl-wallet-v1")throw new FormatException("Неверный формат файла");
        string wallet=Text(j,"wallet");
        if(!Program.ValidAddress(wallet))throw new FormatException("Нет публичного адреса PRL");
        return wallet;
    }
    internal static bool SelfTest(){
        using var a=JsonDocument.Parse("""[[1795926600000,1.55,1.55,1.54,1.55],[1795928400000,1.55,1.56,1.54,1.54]]""");
        if(Candles(a.RootElement).Count!=2)return false;
        using var b=JsonDocument.Parse("""[{"worker":"pc1","status":"online","avg_hashrate_30m":"45000000000000","valid":1},{"worker":"pc2","status":"offline","avg_hashrate_30m":"50000000000000"}]""");
        if(Total(Workers(b.RootElement))!=45m)return false;
        using var c=JsonDocument.Parse("""[{"worker":"pc","status":"online"}]""");if(Total(Workers(c.RootElement))!=null)return false;
        using var rel=JsonDocument.Parse("""[{"tag_name":"v9.0.0","draft":false,"prerelease":false,"assets":[]},{"tag_name":"pearl-v0.1.6","draft":false,"prerelease":false,"assets":[{"name":"PearlMiningManager-Setup.exe","browser_download_url":"https://github.com/virus53111/Qubic-HyperSearch/releases/download/pearl-v0.1.6/PearlMiningManager-Setup.exe","digest":"sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","size":49250000}]}]""");
        if(Release(rel.RootElement,new Version("0.1.5"))?.Version!=new Version("0.1.6")||Release(rel.RootElement,new Version("0.1.6"))!=null)return false;
        using var w=JsonDocument.Parse(JsonSerializer.Serialize(new{format="pearl-wallet-v1",wallet="prl1"+new string('a',32)}));
        return WalletFrom(w.RootElement)=="prl1"+new string('a',32);
    }
}
internal sealed class CandlePanel:Panel {
    List<FleetModel.Candle> items=new();
    string status="Запрашиваем CoinGecko…";
    internal CandlePanel(){DoubleBuffered=true;BackColor=Color.FromArgb(25,34,38);MinimumSize=new Size(220,160);Dock=DockStyle.Fill;}
    internal void Set(List<FleetModel.Candle> data,string text){items=data;status=text;Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);var g=e.Graphics;g.Clear(BackColor);
        var fg=Color.FromArgb(156,177,177);
        using var font=new Font("Segoe UI",8);
        using var brush=new SolidBrush(fg);
        g.DrawString(status,font,brush,8,7);
        if(items.Count<2||Width<180||Height<100)return;
        float x0=10,y0=30,w=Width-72,h=Height-53;
        decimal lo=items.Min(c=>c.Low),hi=items.Max(c=>c.High),pad=Math.Max((hi-lo)*.08m,hi*.001m);lo-=pad;hi+=pad;
        float Y(decimal value)=>y0+h*(float)((hi-value)/(hi-lo));
        using var grid=new Pen(Color.FromArgb(45,58,62));
        for(int i=0;i<4;i++){float y=y0+h*i/3;g.DrawLine(grid,x0,y,x0+w,y);g.DrawString((hi-(hi-lo)*i/3).ToString("0.000"),font,brush,x0+w+4,y-6);}
        float step=w/items.Count;
        for(int i=0;i<items.Count;i++){var c=items[i];float x=x0+(i+.5f)*step;var color=c.Close>=c.Open?Color.FromArgb(151,241,185):Color.Salmon;
            using var pen=new Pen(color);using var fill=new SolidBrush(color);
            g.DrawLine(pen,x,Y(c.High),x,Y(c.Low));float top=Math.Min(Y(c.Open),Y(c.Close));float bh=Math.Max(1,Math.Abs(Y(c.Open)-Y(c.Close)));g.FillRectangle(fill,x-Math.Max(1,step*.3f),top,Math.Max(2,step*.6f),bh);}
        g.DrawString(DateTimeOffset.FromUnixTimeMilliseconds(items[0].Time).ToLocalTime().ToString("HH:mm"),font,brush,x0,Height-20);
        g.DrawString(DateTimeOffset.FromUnixTimeMilliseconds(items[^1].Time).ToLocalTime().ToString("HH:mm"),font,brush,Math.Max(x0,x0+w-35),Height-20);
    }
}
internal sealed partial class Manager {
    readonly Button updateButton=new(){Text="Обновить программу",AutoSize=true}, exportButton=new(){Text="Файл кошелька",AutoSize=true}, importButton=new(){Text="Подключить кошелёк из файла",AutoSize=true};
    readonly CandlePanel candles=new();
    readonly ListBox recent=new(){Dock=DockStyle.Fill,IntegralHeight=false};
    readonly ListView fleetList=new(){View=View.Details,FullRowSelect=true,Dock=DockStyle.Fill,HideSelection=false};
    readonly Label fleetTotal=Value(),fleetEstimate=Value();
    List<FleetModel.Worker>? fleetRows;
    DateTime fleetAt,candleAt;
    bool candleBusy,updating;
    Control MarketAndEvents(){
        var panel=Stack(2);panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,60));panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,40));
        var left=Stack();left.Controls.Add(Caption("PEARL · свечи за 24 часа · валюта и источник ниже"));candles.Height=176;left.Controls.Add(candles);
        var right=Stack();right.Controls.Add(Caption("ПОСЛЕДНИЕ СОБЫТИЯ"));
        recent.Height=176;recent.MinimumSize=new Size(160,176);recent.BackColor=Surface;recent.ForeColor=Ink;recent.BorderStyle=BorderStyle.None;right.Controls.Add(recent);
        panel.Controls.Add(left,0,0);panel.Controls.Add(right,1,0);return panel;
    }
    Control FleetPanel(){
        var panel=Stack();
        panel.Controls.Add(new Label{Text="СЕТЬ / ВСЕ ВОРКЕРЫ КОШЕЛЬКА",ForeColor=Accent,Font=new Font("Segoe UI",13,FontStyle.Bold),AutoSize=true,Margin=new Padding(0,8,0,4)});
        panel.Controls.Add(RowCards(("Пул · суммарно онлайн 30м",fleetTotal),("Сеть · оценка TH/s / PRL в сутки",fleetEstimate)));
        fleetList.Height=176;fleetList.MinimumSize=new Size(0,176);fleetList.BackColor=Surface;fleetList.ForeColor=Ink;fleetList.BorderStyle=BorderStyle.FixedSingle;
        foreach(var col in new[]{("Воркер",190),("Статус",85),("TH/s (30м)",105),("Решения",90),("Агент пула",190),("Страна пула",110)})fleetList.Columns.Add(col.Item1,col.Item2);
        panel.Controls.Add(fleetList);panel.Controls.Add(Caption("GPU/ОС удалённых устройств: укажите в имени воркера добровольно (например home-win-3060). Страна и агент — только если предоставлены пулом; нет IP/GPS или удалённого управления."));
        return panel;
    }
    void AddEvent(string line){
        if(line.Length==0)return;
        if(!Regex.IsMatch(line,@"accepted|rejected|job received|error|ошиб|запущ|останов|блокир|загруз|обнов|подключ|connected|share|SHA-256",RegexOptions.IgnoreCase))return;
        // Never repeat the wallet or a local filesystem path in the compact feed.
        var text=Regex.Replace(line,@"prl1[a-z0-9]{20,110}","[адрес]",RegexOptions.IgnoreCase);
        text=Regex.Replace(text,@"[A-Za-z]:\\[^\r\n]+","[локальный путь]");
        recent.Items.Insert(0,DateTime.Now.ToString("HH:mm:ss")+"  "+(text.Length>180?text[..180]:text));
        while(recent.Items.Count>40)recent.Items.RemoveAt(recent.Items.Count-1);
    }
    async Task RefreshCandles(){
        if(candleBusy||IsDisposed||DateTime.UtcNow-candleAt<TimeSpan.FromMinutes(5))return;
        candleBusy=true;
        try{
            List<FleetModel.Candle> list;string source;
            try{
                using var j=await FetchMarket("https://api.exchange.coinbase.com/products/PEARL-USD/candles?granularity=900");
                list=MarketModel.CoinbaseCandles(j.RootElement,DateTimeOffset.UtcNow);source="USD · Coinbase PEARL/USD";
                if(list.Count<2)throw new FormatException("Нет свечей");
            }catch{
                using var j=await FetchMarket("https://api.coingecko.com/api/v3/coins/pearl-2/ohlc?vs_currency=eur&days=1");
                list=FleetModel.Candles(j.RootElement);source="EUR · CoinGecko";
            }
            if(list.Count<2)throw new FormatException("Нет свечей");
            if(IsDisposed||Disposing)return;
            candleAt=DateTime.UtcNow;
            candles.Set(list,source+" · "+list[^1].Close.ToString("0.0000")+" · "+list.Count+" свечей");
        }catch{if(!IsDisposed&&!Disposing)candles.Set(new(),"Свечи Coinbase/CoinGecko недоступны");}
        finally{candleBusy=false;}
    }
    void ClearFleet(){fleetRows=null;fleetAt=DateTime.MinValue;fleetList.Items.Clear();fleetTotal.Text=fleetEstimate.Text="—";}
    void ReadFleet(JsonElement rows){
        var latest=FleetModel.Workers(rows);fleetAt=DateTime.UtcNow;
        if(fleetRows!=null&&fleetRows.SequenceEqual(latest))return;
        fleetRows=latest;
        fleetList.BeginUpdate();try{
            fleetList.Items.Clear();
            foreach(var w in fleetRows.OrderByDescending(x=>x.Status=="online").ThenBy(x=>x.Name,StringComparer.Ordinal).Take(10000)){
                var item=new ListViewItem(w.Name);
                foreach(var cell in new[]{w.Status,w.Th?.ToString("0.00")??"—",w.Accepted?.ToString("0")??"—",string.IsNullOrEmpty(w.Agent)?"—":w.Agent,string.IsNullOrEmpty(w.Country)?"—":w.Country})item.SubItems.Add(cell);
                fleetList.Items.Add(item);
            }
        }finally{fleetList.EndUpdate();}
    }
    void RenderFleetEstimate(EarningsModel.Network? n,decimal? eur){
        if(fleetRows==null||DateTime.UtcNow-fleetAt>TimeSpan.FromMinutes(3)){SetLabel(fleetTotal,"—");SetLabel(fleetEstimate,"—");return;}
        var th=FleetModel.Total(fleetRows);
        if(!th.HasValue){SetLabel(fleetTotal,"—");SetLabel(fleetEstimate,"—");return;}
        SetLabel(fleetTotal,th.Value.ToString("0.00")+" TH/s");
        // Replace only our own pool row in a separately labelled estimate. Other workers use their pool averages.
        decimal estimated=th.Value;
        var own=fleetRows.Where(w=>w.Name==worker.Text.Trim()&&w.Status=="online").ToArray();
        bool local=miner!=null&&sessionRate.HasValue&&DateTime.UtcNow-localRateAt<TimeSpan.FromMinutes(2)&&own.Length==1&&own[0].Th.HasValue;
        if(local)estimated=estimated-own[0].Th!.Value+sessionRate!.Value;
        if(n==null){SetLabel(fleetEstimate,estimated.ToString("0.00")+" TH/s");return;}
        var prl=EarningsModel.Daily(estimated,n);
        if(!prl.HasValue){SetLabel(fleetEstimate,"—");return;}
        SetLabel(fleetEstimate,estimated.ToString("0.00")+" TH/s\n"+prl.Value.ToString("0.0000")+" PRL"+(eur.HasValue?" / "+(prl.Value*eur.Value).ToString("0.00")+" €":""));
    }
    void ExportWallet(){
        string address=wallet.Text.Trim().ToLowerInvariant();
        if(!Program.ValidAddress(address)){Add("Введите публичный адрес PRL.");return;}
        using var dialog=new SaveFileDialog{Filter="Файл публичного кошелька (*.json)|*.json",FileName="PearlWallet.json"};
        if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        try{
            File.WriteAllText(dialog.FileName,JsonSerializer.Serialize(new{format="pearl-wallet-v1",wallet=address}));
            Add("Файл публичного кошелька сохранён. Другой владелец должен сам импортировать адрес и подтвердить ПУСК.");
        }catch(Exception e){Add("Ошибка сохранения файла: "+e.Message);}
    }
    async Task ImportWallet(){
        if(miner!=null||checking||updating)return;
        using var dialog=new OpenFileDialog{Filter="Файл публичного кошелька (*.json)|*.json",CheckFileExists=true};
        if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        try{
            if(new FileInfo(dialog.FileName).Length>4096)throw new FormatException("Файл слишком большой.");
            using var j=JsonDocument.Parse(File.ReadAllText(dialog.FileName));
            string address=FleetModel.WalletFrom(j.RootElement);
            if(MessageBox.Show(this,"Получатель всей добычи на этом ПК:\n\n"+address+"\n\nПринять адрес? Это не запускает майнинг. Владелец компьютера должен согласиться с получателем и расходами.","Публичный адрес PRL",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            if(wallet.Text.Trim()!=address||!Program.ValidWorker(worker.Text))worker.Text="pc-"+Guid.NewGuid().ToString("N")[..10];
            wallet.Text=address;SaveSettings();Add("Кошелёк подключён. Для добычи нажмите ПУСК.");await RefreshPool();
        }catch(Exception e){Add("Ошибка импорта: "+e.Message);}
    }
    async Task UpdateProgram(){
        if(miner!=null||checking||updating){Add("Остановите майнинг перед обновлением.");return;}
        updating=true;updateButton.Enabled=start.Enabled=download.Enabled=choose.Enabled=importButton.Enabled=false;
        string? installer=null;bool launched=false;
        try{
            using var http=new HttpClient{Timeout=TimeSpan.FromMinutes(3)};
            http.DefaultRequestHeaders.UserAgent.ParseAdd("PearlMiningManager/"+Program.Version);
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(4));
            using var response=await http.GetAsync("https://api.github.com/repos/virus53111/Qubic-HyperSearch/releases?per_page=100",cancel.Token);
            response.EnsureSuccessStatusCode();string raw=await response.Content.ReadAsStringAsync(cancel.Token);
            if(raw.Length>10000000)throw new IOException("Слишком большой список релизов");
            using var j=JsonDocument.Parse(raw);
            var update=FleetModel.Release(j.RootElement,new Version(Program.Version));
            if(IsDisposed||Disposing)return;
            if(update==null){Add("Нет доступной новой версии Pearl с SHA-256.");MessageBox.Show(this,"Нового проверяемого релиза Pearl нет.","Обновление");return;}
            if(MessageBox.Show(this,"Найдена версия "+update.Version+".\nСкачать "+(update.Size/1000000)+" МБ с официального GitHub проекта, проверить SHA-256 и открыть обычный установщик?\nУстановщик без цифровой подписи. Майнинг автоматически не запускается.","Обновить программу",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            var dir=Path.Combine(data,"updates",update.Version+"-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);installer=Path.Combine(dir,"PearlMiningManager-Setup.exe");
            using var downloadResponse=await http.GetAsync(update.Url,HttpCompletionOption.ResponseHeadersRead,cancel.Token);
            downloadResponse.EnsureSuccessStatusCode();
            await using(var src=await downloadResponse.Content.ReadAsStreamAsync(cancel.Token))
            await using(var dst=new FileStream(installer,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                byte[] buffer=new byte[65536];long total=0;int len;
                while((len=await src.ReadAsync(buffer,cancel.Token))>0){total+=len;if(total>update.Size)throw new IOException("Размер релиза не совпадает");await dst.WriteAsync(buffer.AsMemory(0,len),cancel.Token);}
                if(total!=update.Size)throw new IOException("Неполная загрузка");
            }
            await using(var file=File.OpenRead(installer)){
                string hash=Convert.ToHexString(await SHA256.HashDataAsync(file,cancel.Token)).ToLowerInvariant();
                if(hash!=update.Sha)throw new IOException("SHA-256 не совпадает. Запуск запрещён.");
            }
            if(IsDisposed||Disposing||miner!=null)return;
            // Keep the normal, visible installation wizard and Windows security checks.
            Add("Обновление проверено. Открывается установщик.");SaveSettings();
            using var process=Process.Start(new ProcessStartInfo(installer){UseShellExecute=true});
            if(process==null)throw new IOException("Установщик не запустился");
            launched=true;Close();
        }catch(Exception e){Add(Program.SecurityBlocked(e)?"Windows заблокировала обновление. Не отключайте защиту.":"Ошибка обновления: "+e.Message);}
        finally{
            if(!launched&&installer!=null)try{File.Delete(installer);}catch{}
            updating=false;if(!IsDisposed&&!Disposing){updateButton.Enabled=start.Enabled=download.Enabled=choose.Enabled=importButton.Enabled=true;}
        }
    }
}