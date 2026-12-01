using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;

internal static class QuinviumEngine
{
    internal const string Rpc="https://rpc.quinvium.com";
    internal const string Pool="https://pool.quinvium.com";
    internal const string Contract="0xd7B63BCE0E77E0e53D7309e7E64cA4346e0dF5c8";
    internal const string Url="https://github.com/Lakylife/quinvium/releases/download/v2.16.3/Quinvium-Node-Miner-2.16.3-Windows-x64.zip";
    internal const string Hash="57a6d9a8287a5ce49dd8fdfa8fc83d67ff46c20421656b2cd8c879607c7674d6";
    internal const long Size=40489269;
    internal const string FileName="quintium-miner.exe";
    internal static bool ValidAddress(string address)=>Regex.IsMatch(address,@"\A0x[0-9a-fA-F]{40}\z")&&!address[2..].All(c=>c=='0');
    internal static string[] Args(string address,int intensity){
        if(!ValidAddress(address)||intensity<30||intensity>90)throw new ArgumentException("QU: требуется публичный 0x-адрес и интенсивность 30–90%.");
        return new[]{"--address",address,"--node",Pool,"--pool",Contract,"--worker","hypersearch","--device","0","--intensity",intensity.ToString(CultureInfo.InvariantCulture),"--exit-with-parent"};
    }
    internal static bool SafeGpu(Program.Gpu g,bool start)=>DalerEngine.SafeGpu(g,start)&&(start||g.Temp<78);
    internal record Stats(decimal Rate,long Accepted,long Rejected);
    internal static Stats? Parse(string line){
        var m=Regex.Match(line,@"Hashrate\s+(\d+(?:\.\d+)?)\s+(MH/s|kH/s|H/s),\s+blocks found \d+,\s+stale \d+,\s+rejected (\d+),\s+shares (\d+)",RegexOptions.CultureInvariant);
        if(!m.Success||!decimal.TryParse(m.Groups[1].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var rate)||rate>1000000000||!long.TryParse(m.Groups[3].Value,out var bad)||!long.TryParse(m.Groups[4].Value,out var ok))return null;
        return new(rate*(m.Groups[2].Value=="MH/s"?1m:m.Groups[2].Value=="kH/s"?0.001m:0.000001m),ok,bad);
    }
    static async Task<JsonElement> Call(HttpClient h,string endpoint,string method,object[] args){
        using var request=new StringContent(JsonSerializer.Serialize(new{jsonrpc="2.0",id=1,method,@params=args}),Encoding.UTF8,"application/json");
        using var response=await h.PostAsync(endpoint,request);response.EnsureSuccessStatusCode();
        using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        if(!doc.RootElement.TryGetProperty("result",out var result)||result.ValueKind==JsonValueKind.Null)throw new IOException("QU RPC: "+method+" недоступен.");
        return result.Clone();
    }
    internal static async Task Verify(){
        using var h=ForecastModel.NewClient();
        var chain=await Call(h,Rpc,"eth_chainId",Array.Empty<object>());
        if(chain.GetString()?.ToLowerInvariant()!="0xccb1")throw new IOException("QU: chain ID не 52401.");
        var block=await Call(h,Rpc,"eth_getBlockByNumber",new object[]{"latest",false});
        var stamp=Convert.ToInt64(block.GetProperty("timestamp").GetString()![2..],16);
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if(stamp<now-600||stamp>now+120)throw new IOException("QU: нет свежего блока mainnet.");
        var code=await Call(h,Rpc,"eth_getCode",new object[]{Contract,"latest"});
        if((code.GetString()?.Length??0)<20)throw new IOException("QU: контракт пула не подтверждён.");
        var poolChain=await Call(h,Pool,"eth_chainId",Array.Empty<object>());
        if(poolChain.GetString()?.ToLowerInvariant()!="0xccb1")throw new IOException("QU: сервер пула не mainnet.");
    }
    static bool RejectIntensity(string address,int intensity){try{Args(address,intensity);return false;}catch(ArgumentException){return true;}}
    internal static bool SelfTest(){
        var address="0x"+new string('a',40);
        var s=Parse("Hashrate 32.50 MH/s, blocks found 0, stale 0, rejected 1, shares 12");
        return ValidAddress(address)&&!ValidAddress("0x"+new string('0',40))&&!ValidAddress("0x123")&&Args(address,60).Contains(Contract)&&Args(address,90).Contains("90")&&RejectIntensity(address,91)&&RejectIntensity(address,29)&&s!=null&&s.Rate==32.5m&&s.Accepted==12&&s.Rejected==1&&Parse("bad")==null;
    }
}
internal sealed partial class Manager
{
    string? quFolder;
    bool quCpuRequired;
    void CleanQuFolder(){if(quFolder is string folder){quFolder=null;try{Directory.Delete(folder,true);}catch{}}}
    async Task<string> PrepareQu(){
        string cache=Path.Combine(dir,"qu-v2.16.3");Directory.CreateDirectory(cache);
        string archive=Path.Combine(cache,"official.zip");
        if(!File.Exists(archive)){
            string temp=Path.Combine(cache,Guid.NewGuid().ToString("N")+".tmp");
            try{await VerifiedDownloads.DownloadAsync(QuinviumEngine.Url,temp,QuinviumEngine.Hash,60_000_000,QuinviumEngine.Size,p=>state.Text=p);File.Move(temp,archive,false);}
            finally{try{File.Delete(temp);}catch{}}
        }
        await using var stream=File.OpenRead(archive);
        using var cancel=new CancellationTokenSource(30_000);
        if(stream.Length!=QuinviumEngine.Size||!Convert.ToHexString(await SHA256.HashDataAsync(stream,cancel.Token)).Equals(QuinviumEngine.Hash,StringComparison.OrdinalIgnoreCase))throw new IOException("QU: SHA-256 не совпадает.");
        stream.Position=0;quFolder=Path.Combine(cache,"run-"+Guid.NewGuid().ToString("N"));return CryptixEngine.Extract(stream,quFolder,QuinviumEngine.FileName);
    }
    async Task StartQu(string address){
        if(busy||miner!=null||dalerCooling||IsDisposed)return;
        if(!QuinviumEngine.ValidAddress(address)){MessageBox.Show(this,"В Кошельках укажи публичный адрес MetaMask: 0x и 40 hex-символов. Сеть Quinvium 52401.");return;}
        busy=true;SetControls(false);
        try{
            int intensity=(int)quIntensity.Value;
            var args=QuinviumEngine.Args(address,intensity);
            CheckDalerOtherMiners();
            foreach(var name in new[]{"quintium-miner","quinvium"}){var processes=Process.GetProcessesByName(name);try{if(processes.Length>0)throw new IOException("Закрой другой QU майнер.");}finally{foreach(var p in processes)p.Dispose();}}
            var g=await ReadGpu();ShowGpu(g);
            if(intensity>80&&DalerEngine.MaxGpuLimit(g)!=170)throw new IOException("QU: профиль 81–90% пока разрешён только для настольной RTX 3060.");
            if(!QuinviumEngine.SafeGpu(g,true))throw new IOException("QU: GPU не готов к безопасному старту. "+DalerGpuError(g));
            if(MessageBox.Show(this,"QU Mainnet 52401 / Ethash\nПолучатель: "+address+"\nПул: "+QuinviumEngine.Pool+"\nИнтенсивность: "+intensity+"%. Загрузить проверенный официальный майнер и начать локальную добычу? Закрой другие майнеры. Доход не гарантирован.","QU — подтверждение",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes){state.Text="QU: отменено";return;}
            state.Text="QU: проверка mainnet и пула";await QuinviumEngine.Verify();
            state.Text="QU: проверка архива";var exe=await PrepareQu();
            var cpu=await CpuMonitor.ReadAsync();quCpuRequired=cpu.HasValue;
            if(cpu.HasValue&&!CpuMonitor.Safe(cpu,true))throw new IOException("QU: CPU слишком горячий.");
            g=await ReadGpu();ShowGpu(g);if(!QuinviumEngine.SafeGpu(g,true))throw new IOException("QU: условия старта изменились.");
            var psi=new ProcessStartInfo(exe){WorkingDirectory=Path.GetDirectoryName(exe)!,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in args)psi.ArgumentList.Add(arg);
            activeCoin="QU";job=new LifetimeJob();job.LimitCpu(5000);
            var process=new Process{StartInfo=psi};
            process.OutputDataReceived+=(_,e)=>{if(e.Data!=null)DalerOutput(process,e.Data);};process.ErrorDataReceived+=(_,e)=>{if(e.Data!=null)DalerOutput(process,e.Data);};
            try{if(!process.Start())throw new IOException("QU: не удалось запустить майнер.");miner=process;job.Add(process);}
            catch{try{if(!process.HasExited)process.Kill(true);}catch{}if(miner==null)process.Dispose();throw;}
            ResetSessionMetrics();displayTimer.Start();process.BeginOutputReadLine();process.BeginErrorReadLine();
            state.Text="QU · Ethash / Pool · "+intensity+"%";Add("QU: mainnet и архив SHA-256 проверены; "+address);timer.Start();
        }catch(Exception e){if(!IsDisposed){string error="QU: "+DalerError(e);Add(error);StopMining(error);MessageBox.Show(this,error,"QU — запуск не состоялся",MessageBoxButtons.OK,MessageBoxIcon.Warning);}}
        finally{busy=false;if(!IsDisposed)SetControls(miner!=null);}
    }
    void RenderQuEstimate(){
        bool fresh=miner!=null&&activeCoin=="QU"&&rateNow.HasValue&&DateTime.UtcNow-rateAt<TimeSpan.FromSeconds(30);
        if(!fresh)SetMetric(0,"—");
        SetMetric(3,fresh&&wattsNow>0?(rateNow!.Value/wattsNow!.Value).ToString("0.00"):"—");
        SetMetric(6,miner!=null&&activeCoin=="QU"?(DateTime.UtcNow-sessionAt).ToString(@"d\.hh\:mm\:ss"):"—");
        SetMetric(7,"—");estimate.Text="QU · Ethash / Mainnet\nКурс, чистая доходность и начисления не подтверждены.\nБаланс и Claim — на странице контракта пула.";
        source.Text="https://explorer.quinvium.com/pools";
    }
}
