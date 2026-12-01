using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;

// Pinned upstream pool CUDA executable. Never run its restarting BAT wrapper.
internal static class DalerEngine
{
    internal const string DefaultWallet="94dcf83df30c716d483b4fde6473a1e9dcbcafd1bd6bbf6797302b852df98589";
    internal const string ChainId="15d6549cfacd816f835c632b4c67308d1c63e642f4cbf4049368430670705107";
    internal const string Genesis="24b76a52f3825b921373b6c6a41ced2a74de7dbdb34015669c10594996887459";
    internal const string Node="https://node1.ting-node.com/v1";
    internal const string Pool="crypto-connection.net:4073";
    internal const string PoolPage="https://crypto-connection.net/coin/daler";
    internal const string Api="https://crypto-connection.net/api/pools";
    internal const string Url="https://github.com/gacanga/crypto-connection-miner/releases/download/v0.10.2/CryptoConnectionMiner-v0.10.1-win64-cuda12.zip";
    internal const string Hash="90f4de35d66dd5d185c36c80cd5aada9e54bfbdd6069d9a743eb1e70c158fadd";
    internal const long Size=7163258;
    internal const string FileName="crypto-connection-miner.exe";
    internal static bool ValidAddress(string address)=>Regex.IsMatch(address,@"\A[0-9a-fA-F]{64}\z");
    internal static string[] Args(string address,string worker){
        if(!ValidAddress(address)||!Regex.IsMatch(worker,@"\A[a-zA-Z0-9_-]{1,32}\z"))throw new ArgumentException("Нужен 64-символьный публичный адрес Ting и имя воркера.");
        return new[]{"--algo","ting","--pool",Pool,"--user",address.ToLowerInvariant()+"."+worker,"--pass","x","--gpus","0","--stats","5"};
    }
    internal record Stats(decimal Rate,long Accepted,long Rejected);
    internal static Stats? ParseStats(string line){
        var m=Regex.Match(line,@"(?<rate>\d+(?:\.\d+)?)\s+MH/s\s+\([^\r\n]*?\)\s*\|\s*shares sent \d+, accepted (?<a>\d+), rejected (?<r>\d+),",RegexOptions.CultureInvariant);
        return m.Success&&decimal.TryParse(m.Groups["rate"].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var rate)&&rate<=1000000m&&long.TryParse(m.Groups["a"].Value,out var a)&&long.TryParse(m.Groups["r"].Value,out var r)?new(rate,a,r):null;
    }
    internal record Network(decimal Hashrate,decimal Difficulty,decimal Fee,decimal Minimum,int Miners,DateTimeOffset Observed);
    internal static bool Fresh(DateTimeOffset t)=>t>=DateTimeOffset.UtcNow.AddMinutes(-10)&&t<=DateTimeOffset.UtcNow.AddMinutes(2);
    internal static Network? ParsePool(string json){
        try{
            using var d=JsonDocument.Parse(json);
            foreach(var p in d.RootElement.GetProperty("pools").EnumerateArray()){
                if(p.GetProperty("id").GetString()!="dlr1")continue;
                var c=p.GetProperty("coin");var n=p.GetProperty("networkStats");
                if(c.GetProperty("symbol").GetString()!="DLR"||c.GetProperty("family").GetString()!="ting"||n.GetProperty("networkType").GetString()!="production")return null;
                var h=n.GetProperty("networkHashrate").GetDecimal();var diff=n.GetProperty("networkDifficulty").GetDecimal();var t=n.GetProperty("lastNetworkBlockTime").GetDateTimeOffset();
                var fee=p.GetProperty("poolFeePercent").GetDecimal();var min=p.GetProperty("paymentProcessing").GetProperty("minimumPayment").GetDecimal();var count=p.GetProperty("poolStats").GetProperty("connectedMiners").GetInt32();
                return h>0&&h<1e24m&&diff>0&&fee>=0&&fee<=100&&min>=0&&count>=0&&Fresh(t)?new(h,diff,fee,min,count,t):null;
            }
        }catch{}
        return null;
    }
    internal static async Task VerifyProductionAsync(){
        using var http=ForecastModel.NewClient();
        using var status=JsonDocument.Parse(await http.GetStringAsync(Node+"/status"));
        var s=status.RootElement;
        if(s.GetProperty("network").GetString()!="production"||s.GetProperty("chain_id").GetString()!=ChainId||s.GetProperty("genesis").GetString()!=Genesis)throw new IOException("Ting: идентификатор production/genesis не совпадает.");
        var h=s.GetProperty("height").GetInt64();
        using var block=JsonDocument.Parse(await http.GetStringAsync(Node+"/blocks/"+h.ToString(CultureInfo.InvariantCulture)));
        var b=block.RootElement;
        if(!b.GetProperty("canonical").GetBoolean()||b.GetProperty("status").GetString()!="valid"||!Fresh(DateTimeOffset.FromUnixTimeSeconds(b.GetProperty("timestamp").GetInt64())))throw new IOException("Ting: не подтверждён свежий production-блок.");
        if(ParsePool(await http.GetStringAsync(Api))==null)throw new IOException("DLR: данные пула недоступны или не production.");
    }
    internal static bool SelfTest(){
        var v=ParseStats("12.34 MH/s (GPU 0: 12.34 ) | shares sent 9, accepted 8, rejected 1, cpu-invalid 0 | block candidates 0");
        return ValidAddress(DefaultWallet)&&!ValidAddress("ting:pay?to="+DefaultWallet)&&!ValidAddress(new string('x',64))&&Args(DefaultWallet,"worker")[5]==DefaultWallet+".worker"&&v!=null&&v.Rate==12.34m&&v.Accepted==8&&v.Rejected==1&&ParseStats("invalid")==null&&ParsePool("{}")==null;
    }
}
internal sealed partial class Manager
{
    bool dalerCpuRequired,dalerFetching;
    string? dalerRunFolder;
    DalerEngine.Network? dalerNetwork;
    void CleanDalerFolder(){if(dalerRunFolder is string folder){dalerRunFolder=null;try{Directory.Delete(folder,true);}catch{}}}
    async Task<string> PrepareDaler(){
        string cache=Path.Combine(dir,"daler-v0.10.1");Directory.CreateDirectory(cache);string archive=Path.Combine(cache,"official.zip");
        if(!File.Exists(archive)){
            string temp=Path.Combine(cache,Guid.NewGuid().ToString("N")+".tmp");
            try{await VerifiedDownloads.DownloadAsync(DalerEngine.Url,temp,DalerEngine.Hash,20_000_000,DalerEngine.Size,p=>state.Text=p);File.Move(temp,archive,false);}
            finally{try{File.Delete(temp);}catch{}}
        }
        using var cancel=new CancellationTokenSource(30_000);
        await using var stream=new FileStream(archive,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length!=DalerEngine.Size||!Convert.ToHexString(await SHA256.HashDataAsync(stream,cancel.Token)).Equals(DalerEngine.Hash,StringComparison.OrdinalIgnoreCase))throw new IOException("DLR: SHA-256 не совпадает.");
        stream.Position=0;dalerRunFolder=Path.Combine(cache,"run-"+Guid.NewGuid().ToString("N"));return CryptixEngine.Extract(stream,dalerRunFolder,DalerEngine.FileName);
    }
    async Task StartDaler(string address){
        if(busy||miner!=null||IsDisposed)return;
        busy=true;SetControls(false);
        try{
            var args=DalerEngine.Args(address,"hypersearch");
            foreach(var name in new[]{Path.GetFileNameWithoutExtension(Program.EngineName),"cryptix-miner","crypto-connection-miner"})
                foreach(var p in Process.GetProcessesByName(name)){p.Dispose();throw new InvalidOperationException("Другой майнер уже работает.");}
            var g=await ReadGpu();ShowGpu(g);
            if(!Program.Safe(g,true)||g.Limit<60)throw new IOException("DLR: нужна NVIDIA GPU с лимитом 60–110 Вт и температурой ≤60 °C.");
            if(MessageBox.Show(this,"DLR CUDA / Pool (production)\nПолучатель: "+address+"\nПул: "+DalerEngine.Pool+" (Stratum без TLS). Загрузить проверенный архив и начать локальный майнинг? Закрой другие майнеры. Доход не гарантирован.","Подтверждение DLR",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            state.Text="Проверка production DLR и SHA-256…";
            await DalerEngine.VerifyProductionAsync();
            var exe=await PrepareDaler();
            if(IsDisposed)return;
            var cpu=await CpuMonitor.ReadAsync();dalerCpuRequired=cpu.HasValue;
            if(cpu.HasValue&&!CpuMonitor.Safe(cpu,true))throw new IOException("CPU слишком горячий перед запуском.");
            g=await ReadGpu();ShowGpu(g);if(!Program.Safe(g,true)||g.Limit<60)throw new IOException("Условия безопасного старта изменились.");
            if(IsDisposed)return;
            var psi=new ProcessStartInfo(exe){WorkingDirectory=Path.GetDirectoryName(exe)!,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in args)psi.ArgumentList.Add(arg);
            activeCoin="DLR";job=new LifetimeJob();job.LimitCpu((uint)(dalerCpuRequired?dlrCpuCap.Value:Math.Min(dlrCpuCap.Value,50m))*100);
            var process=new Process{StartInfo=psi};
            process.OutputDataReceived+=(_,e)=>{if(e.Data!=null)Add(e.Data);};process.ErrorDataReceived+=(_,e)=>{if(e.Data!=null)Add(e.Data);};
            try{if(!process.Start())throw new IOException("Не удалось запустить DLR.");miner=process;job.Add(process);}
            catch{try{if(!process.HasExited)process.Kill(true);}catch{}if(miner==null)process.Dispose();throw;}
            ResetSessionMetrics();SetMetric(4,"—");SetMetric(5,"—");displayTimer.Start();
            process.BeginOutputReadLine();process.BeginErrorReadLine();
            state.Text="Майнинг DLR · CUDA / Pool";Add("DLR production и SHA-256 проверены. Получатель: "+address);timer.Start();_=RefreshDalerMarket();
        }catch(Exception e){if(!IsDisposed){Add("DLR: "+e.Message+". Не отключайте защиту Windows.");StopMining("Запуск DLR отменён.");}}
        finally{busy=false;if(!IsDisposed)SetControls(miner!=null);else CleanDalerFolder();}
    }
    async Task RefreshDalerMarket(){
        if(dalerFetching||IsDisposed||(SelectedCoin!=4&&activeCoin!="DLR"))return;
        dalerFetching=true;var address=dlrWallet.Text.Trim();
        try{
            using var http=ForecastModel.NewClient();
            dalerNetwork=DalerEngine.ParsePool(await http.GetStringAsync(DalerEngine.Api));
            string balance="Баланс пула: недоступен";
            if(DalerEngine.ValidAddress(address)){
                try{using var d=JsonDocument.Parse(await http.GetStringAsync(DalerEngine.Api+"/dlr1/miners/"+address.ToLowerInvariant()));var e=d.RootElement;var p=ForecastModel.Read(e,"pendingBalance");var paid=ForecastModel.Read(e,"totalPaid");if(p>=0&&paid>=0)balance=$"Не выплачено: {p:0.########} DLR; выплачено: {paid:0.########} DLR";}catch{}
            }
            if(!IsDisposed&&address==dlrWallet.Text.Trim())dlrDetails.Text=(dalerNetwork is { } n?$"Сеть: {n.Hashrate/1e9m:0.00} GH/s · сложность {n.Difficulty:0.##} · майнеров {n.Miners} · комиссия {n.Fee}% · минимум {n.Minimum} DLR\n":"Сеть недоступна\n")+balance+"\nБаланс кошелька, история выплат и позиция: в приложении пока недоступны.";
        }catch{dalerNetwork=null;if(!IsDisposed)dlrDetails.Text="DLR: данные недоступны";}
        finally{dalerFetching=false;if(!IsDisposed&&SelectedCoin==4)RenderDalerEstimate();}
    }
    void RenderDalerEstimate(){
        if(SelectedCoin!=4&&activeCoin!="DLR"){estimate.Text="Майнинг пока недоступен; цена и прогноз не подтверждены.";source.Text="См. официальные ресурсы на вкладке Кошельки.";SetMetric(7,"—");return;}
        bool fresh=miner!=null&&activeCoin=="DLR"&&rateNow.HasValue&&DateTime.UtcNow-rateAt<TimeSpan.FromSeconds(30);
        if(!fresh)SetMetric(0,"—");
        SetMetric(3,fresh&&wattsNow>0?(rateNow!.Value/wattsNow!.Value).ToString("0.00"):"—");
        SetMetric(6,miner!=null&&activeCoin=="DLR"?(DateTime.UtcNow-sessionAt).ToString(@"hh\:mm\:ss"):"—");
        var n=dalerNetwork;decimal? daily=fresh&&n!=null&&DalerEngine.Fresh(n.Observed)&&rateNow!.Value*1e6m<=n.Hashrate?rateNow.Value*1e6m/n.Hashrate*1440m*100m*(1-n.Fee/100m):null;
        SetMetric(7,"—");
        estimate.Text="DLR: оценка монет, не начисления\n"+(daily.HasValue?$"{daily:0.####} DLR / сутки (100 DLR, 60 с, после комиссии пула)":"Прогноз недоступен без свежего хешрейта и данных сети")+"\nСредний хешрейт (до 120 замеров): "+(fresh&&samples.Count>0?samples.Average().ToString("0.00")+" MH/s":"—")+"\nРыночная цена не подтверждена; EUR/USD не рассчитываются.";
        source.Text="Источник: Crypto Connection DLR production. Баланс пула — вкладка Кошельки.";
    }
}
