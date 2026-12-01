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
    internal const string DefaultPaymentUri="ting:pay?to="+DefaultWallet+"&net=15d6549c";
    internal const string ChainId="15d6549cfacd816f835c632b4c67308d1c63e642f4cbf4049368430670705107";
    internal const string Genesis="24b76a52f3825b921373b6c6a41ced2a74de7dbdb34015669c10594996887459";
    internal const string Node="https://node1.ting-node.com/v1";
    // User's desktop RTX 3060 reference board: 170 W, no overclock or automatic power changes.
    internal static int MaxGpuLimit(Program.Gpu g)=>string.Equals(g.Name.Trim(),"NVIDIA GeForce RTX 3060",StringComparison.OrdinalIgnoreCase)?170:110;
    internal static int MaxObservedWatts(Program.Gpu g)=>MaxGpuLimit(g)==170?180:125;
    internal static int StartTemp(Program.Gpu g)=>MaxGpuLimit(g)==170?65:60;
    internal static int StopTemp(Program.Gpu g)=>MaxGpuLimit(g)==170?82:75;
    internal static bool WarmGpu(Program.Gpu g)=>MaxGpuLimit(g)==170&&g.Temp>=78&&g.Temp<StopTemp(g);
    internal static bool SafeGpu(Program.Gpu g,bool starting)=>g.Driver>=580&&g.Limit>=60&&g.Limit<=MaxGpuLimit(g)&&g.Watts<=MaxObservedWatts(g)&&(starting?g.Temp<=StartTemp(g):g.Temp<StopTemp(g));
    internal static int InitialPower(Program.Gpu g)=>Math.Min(150,(int)Math.Floor(g.Limit));
    internal static int? LowerPower(Program.Gpu g)=>MaxGpuLimit(g)==170&&g.Temp>=73&&g.Limit>100?Math.Max(100,(int)Math.Floor(g.Limit)-10):null;
    internal static bool CoolingNeeded(Program.Gpu g,bool controllable)=>MaxGpuLimit(g)==170&&(g.Temp>=79||(!controllable&&g.Temp>=76)||(g.Limit<=100&&g.Temp>=76));
    internal static int PacedDuty(int current,decimal temp,bool canRaise)=>temp>=77?Math.Max(30,current-20):temp>=73?Math.Max(30,current-10):canRaise&&temp<=65?Math.Min(75,current+5):current;
    internal const string Pool="crypto-connection.net:4073";
    internal const string PoolPage="https://crypto-connection.net/coin/daler";
    internal const string Api="https://crypto-connection.net/api/pools";
    internal const string Url="https://github.com/gacanga/crypto-connection-miner/releases/download/v0.10.2/CryptoConnectionMiner-v0.10.1-win64-cuda12.zip";
    internal const string Hash="90f4de35d66dd5d185c36c80cd5aada9e54bfbdd6069d9a743eb1e70c158fadd";
    internal const long Size=7163258;
    internal const string FileName="crypto-connection-miner.exe";
    internal static string? NormalizeAddress(string address){
        string input=address.Trim();
        if(Regex.IsMatch(input,@"\A[0-9a-fA-F]{64}\z"))return input.ToLowerInvariant();
        var match=Regex.Match(input,@"\Ating:pay\?to=(?<wallet>[0-9a-fA-F]{64})&net=15d6549c\z",RegexOptions.CultureInvariant);
        return match.Success?match.Groups["wallet"].Value.ToLowerInvariant():null;
    }
    internal static bool ValidAddress(string address)=>NormalizeAddress(address)!=null;
    internal static string[] Args(string address,string worker){
        var normalized=NormalizeAddress(address);
        if(normalized==null||!Regex.IsMatch(worker,@"\A[a-zA-Z0-9_-]{1,32}\z"))throw new ArgumentException("Нужен 64-символьный публичный адрес Ting и имя воркера.");
        return new[]{"--algo","ting","--pool",Pool,"--user",normalized+"."+worker,"--pass","x","--gpus","0","--stats","5"};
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
    internal static async Task VerifyProductionAsync(Action<string>? progress=null){
        using var http=ForecastModel.NewClient();
        progress?.Invoke("Проверка идентификатора Ting production и genesis");
        using var status=JsonDocument.Parse(await http.GetStringAsync(Node+"/status"));
        var s=status.RootElement;
        if(s.GetProperty("network").GetString()!="production"||s.GetProperty("chain_id").GetString()!=ChainId||s.GetProperty("genesis").GetString()!=Genesis)throw new IOException("Ting: идентификатор production/genesis не совпадает.");
        var h=s.GetProperty("height").GetInt64();
        progress?.Invoke("Проверка свежего блока Ting");
        using var block=JsonDocument.Parse(await http.GetStringAsync(Node+"/blocks/"+h.ToString(CultureInfo.InvariantCulture)));
        var b=block.RootElement;
        if(!b.GetProperty("canonical").GetBoolean()||b.GetProperty("status").GetString()!="valid"||!Fresh(DateTimeOffset.FromUnixTimeSeconds(b.GetProperty("timestamp").GetInt64())))throw new IOException("Ting: не подтверждён свежий production-блок.");
        progress?.Invoke("Проверка production-пула Crypto Connection");
        if(ParsePool(await http.GetStringAsync(Api))==null)throw new IOException("DLR: данные пула недоступны или не production.");
    }
    internal static bool SelfTest(){
        var v=ParseStats("12.34 MH/s (GPU 0: 12.34 ) | shares sent 9, accepted 8, rejected 1, cpu-invalid 0 | block candidates 0");
        var reported=Program.ParseGpu("42.2, 15.7, 170.0, 621.00, NVIDIA GeForce RTX 3060");
        if(!SafeGpu(reported,true)||!SafeGpu(reported with{Watts=170,Temp=74},false)||SafeGpu(reported with{Limit=171},true)||SafeGpu(reported with{Watts=181},false)||!SafeGpu(reported with{Temp=75,Watts=164.6m},false)||!SafeGpu(reported with{Temp=81.9m},false)||SafeGpu(reported with{Temp=82},false)||!SafeGpu(reported with{Temp=65},true)||SafeGpu(reported with{Temp=65.1m},true)||WarmGpu(reported with{Temp=77.9m})||!WarmGpu(reported with{Temp=78})||WarmGpu(reported with{Temp=82})||SafeGpu(reported with{Name="NVIDIA GeForce RTX 3060 Ti",Limit=100,Temp=75},false)||SafeGpu(reported with{Driver=579},true)||SafeGpu(reported with{Name="NVIDIA GeForce RTX 3060 Ti"},true)||SafeGpu(reported with{Limit=59},true))return false;
        var hot=reported with{Temp=82.1m,Watts=168.5m};
        if(SafeGpu(hot,false)||InitialPower(reported)!=150||InitialPower(reported with{Limit=120})!=120||LowerPower(reported with{Temp=73,Limit=150})!=140||LowerPower(reported with{Temp=72})!=null||LowerPower(reported with{Temp=75,Limit=100})!=null||!CoolingNeeded(reported with{Temp=76},false)||CoolingNeeded(reported with{Temp=76},true)||!CoolingNeeded(reported with{Temp=79},true))return false;
        if(PacedDuty(60,73,false)!=50||PacedDuty(60,77,false)!=40||PacedDuty(30,80,false)!=30||PacedDuty(60,64,true)!=65||PacedDuty(75,64,true)!=75||PacedDuty(60,69,true)!=60)return false;
        return ValidAddress(DefaultWallet)&&NormalizeAddress(DefaultPaymentUri)==DefaultWallet&&Args(DefaultPaymentUri,"worker")[5]==DefaultWallet+".worker"&&!ValidAddress(DefaultPaymentUri.Replace("15d6549c","00000000"))&&!ValidAddress(DefaultPaymentUri+"&amount=1")&&!ValidAddress("ting:pay?to="+DefaultWallet)&&!ValidAddress(new string('x',64))&&Args(DefaultWallet,"worker")[5]==DefaultWallet+".worker"&&v!=null&&v.Rate==12.34m&&v.Accepted==8&&v.Rejected==1&&ParseStats("invalid")==null&&ParsePool("{}")==null;
    }
}
internal sealed partial class Manager
{
    bool dalerCpuRequired,dalerFetching,dalerWarmWarning;
    bool dalerCooling,dalerAdaptive,dalerCanControl,dalerPaced;
    int dalerDuty=60;
    DateTime dalerCoolSince=DateTime.MinValue;
    void WriteDalerDuty(){
        if(dalerRunFolder==null)throw new IOException("Нет папки DLR.");
        string path=Path.Combine(dalerRunFolder,"hs-duty.txt"),tmp=path+".tmp";
        try{File.WriteAllText(tmp,dalerDuty.ToString(CultureInfo.InvariantCulture));File.Move(tmp,path,true);}finally{try{File.Delete(tmp);}catch{}}
    }
    string[]? dalerResumeArgs;
    DateTime dalerCoolingAt,dalerLastAdjust,dalerStartedAt;
    int dalerRapidPauses;
    long dalerAcceptedBase,dalerRejectedBase,dalerAcceptedRun,dalerRejectedRun;
    void DalerOutput(Process owner,string line){
        if(IsDisposed||Disposing)return;
        if(InvokeRequired){try{BeginInvoke((Action)(()=>DalerOutput(owner,line)));}catch{}return;}
        if(ReferenceEquals(miner,owner))Add(line);
    }
    void RecordDalerStats(DalerEngine.Stats v,string line){
        dalerAcceptedRun=Math.Max(dalerAcceptedRun,v.Accepted);dalerRejectedRun=Math.Max(dalerRejectedRun,v.Rejected);
        RecordSample(v.Rate.ToString(CultureInfo.InvariantCulture),(dalerAcceptedBase+dalerAcceptedRun).ToString(CultureInfo.InvariantCulture),(dalerRejectedBase+dalerRejectedRun).ToString(CultureInfo.InvariantCulture),line);
    }
    static void CheckDalerOtherMiners(){
        foreach(var name in new[]{Path.GetFileNameWithoutExtension(Program.EngineName),"cryptix-miner","crypto-connection-miner"}){
            var processes=Process.GetProcessesByName(name);
            try{if(processes.Length!=0)throw new InvalidOperationException("Другой майнер уже работает.");}
            finally{foreach(var p in processes)p.Dispose();}
        }
    }
    void LaunchDalerProcess(string exe,string[] args){
        var psi=new ProcessStartInfo(exe){WorkingDirectory=Path.GetDirectoryName(exe)!,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in args)psi.ArgumentList.Add(arg);
        activeCoin="DLR";job=new LifetimeJob();job.LimitCpu((uint)(dalerCpuRequired?dlrCpuCap.Value:Math.Min(dlrCpuCap.Value,50m))*100);
        var process=new Process{StartInfo=psi};
        process.OutputDataReceived+=(_,e)=>{if(e.Data!=null)DalerOutput(process,e.Data);};process.ErrorDataReceived+=(_,e)=>{if(e.Data!=null)DalerOutput(process,e.Data);};
        try{if(!process.Start())throw new IOException("Не удалось запустить DLR.");miner=process;job.Add(process);}
        catch{try{if(!process.HasExited)process.Kill(true);}catch{}if(miner==null)process.Dispose();throw;}
        dalerStartedAt=DateTime.UtcNow;dalerWarmWarning=false;dalerAcceptedRun=dalerRejectedRun=0;
        process.BeginOutputReadLine();process.BeginErrorReadLine();
    }
    async Task<Program.Gpu> SetDalerPower(Program.Gpu before,int target){
        if(target<60||target>DalerEngine.MaxGpuLimit(before))throw new IOException("Недопустимый лимит GPU.");
        using var p=new Process{StartInfo=new ProcessStartInfo(NvidiaSmiPath()){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true}};
        foreach(var arg in new[]{"-i","0","-pl",target.ToString(CultureInfo.InvariantCulture)})p.StartInfo.ArgumentList.Add(arg);
        if(!p.Start())throw new IOException("Не удалось запустить nvidia-smi.");
        var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
        using var cts=new CancellationTokenSource(3000);
        try{await p.WaitForExitAsync(cts.Token);}catch{try{p.Kill(true);}catch{}throw;}
        var output=await stdout;var error=await stderr;
        if(p.ExitCode!=0)throw new IOException("nvidia-smi: "+output.Trim()+" "+error.Trim());
        var g=await ReadGpu();
        if(g.Name!=before.Name||g.Limit!=target)throw new IOException("Лимит не подтверждён датчиком: "+g.Limit+" Вт.");
        return g;
    }
    async Task<Program.Gpu> TryLowerDalerPower(Program.Gpu g,int target,Process? owner=null){
        dalerLastAdjust=DateTime.UtcNow;
        try{
            var next=await SetDalerPower(g,target);
            if(IsDisposed||(owner!=null&&miner!=owner))return next;
            ShowGpu(next);Add("DLR Auto: лимит GPU подтверждён: "+next.Limit+" Вт.");return next;
        }catch(Exception e){
            dalerCanControl=false;
            if(IsDisposed||(owner!=null&&miner!=owner))return g;
            Add("DLR Auto: драйвер не изменил лимит; включены циклы охлаждения. "+DalerError(e));
            return await ReadGpu();
        }
    }
    void PauseDalerForCooling(Program.Gpu g){
        if(miner==null)return;
        if(DateTime.UtcNow-dalerStartedAt<TimeSpan.FromSeconds(20))dalerRapidPauses++;else dalerRapidPauses=0;
        if(dalerRapidPauses>=3){StopMining("DLR: три быстрых перегрева подряд. Проверь охлаждение GPU.");return;}
        try{
            job?.Dispose();job=null;
            if(!miner.HasExited){miner.Kill(true);if(!miner.WaitForExit(3000))throw new IOException("Майнер не завершился.");}
            miner.Dispose();miner=null;
        }catch(Exception e){StopMining("DLR: ошибка безопасной паузы: "+e.Message);return;}
        dalerAcceptedBase+=dalerAcceptedRun;dalerRejectedBase+=dalerRejectedRun;
        dalerCooling=true;dalerCoolingAt=DateTime.UtcNow;ClearLive();SetControls(true);
        state.Text=$"DLR AUTO · охлаждение {g.Temp:0.0} °C; возобновление ≤60 °C";
        Add(state.Text);
    }
    async Task CheckDalerCooling(){
        if(busy||!dalerCooling||IsDisposed)return;
        busy=true;
        try{
            var g=await ReadGpu();if(!dalerCooling||IsDisposed)return;ShowGpu(g);
            if(!DalerEngine.SafeGpu(g,false)){StopMining("DLR: аварийная температура, мощность или телеметрия во время охлаждения.");return;}
            var cpu=await CpuMonitor.ReadAsync();if(!dalerCooling||IsDisposed)return;
            if((dalerCpuRequired&&!cpu.HasValue)||(cpu.HasValue&&!CpuMonitor.Safe(cpu,false))){StopMining("DLR: перегрев CPU или потерян датчик.");return;}
            state.Text=$"DLR AUTO · охлаждение {g.Temp:0.0} °C; возобновление ≤60 °C";
            if(g.Temp>60||DateTime.UtcNow-dalerCoolingAt<TimeSpan.FromSeconds(30))return;
            if(cpu.HasValue&&!CpuMonitor.Safe(cpu,true))return;
            CheckDalerOtherMiners();
            await DalerEngine.VerifyProductionAsync();
            if(!dalerCooling||IsDisposed)return;
            // Revalidate the pinned archive and extract fresh binaries before every resume.
            CleanDalerFolder();
            var exe=await PrepareDaler();
            if(!dalerCooling||IsDisposed){CleanDalerFolder();return;}
            cpu=await CpuMonitor.ReadAsync();if(!dalerCooling||IsDisposed){CleanDalerFolder();return;}
            if((dalerCpuRequired&&!cpu.HasValue)||(cpu.HasValue&&!CpuMonitor.Safe(cpu,true))){StopMining("DLR: CPU не готов к безопасному возобновлению.");return;}
            g=await ReadGpu();if(!dalerCooling||IsDisposed){CleanDalerFolder();return;}ShowGpu(g);
            if(!DalerEngine.SafeGpu(g,true)||g.Temp>60){StopMining("DLR: условия безопасного возобновления изменились.");return;}
            CheckDalerOtherMiners();
            if(dalerResumeArgs==null)throw new IOException("Нет подтверждённого сеанса DLR.");
            if(dalerPaced){dalerDuty=Math.Min(dalerDuty,40);WriteDalerDuty();dalerCoolSince=DateTime.MinValue;dalerLastAdjust=DateTime.UtcNow;}
            LaunchDalerProcess(exe,dalerResumeArgs);dalerCooling=false;
            state.Text=dalerPaced?"Майнинг DLR · SMOOTH / CUDA":"Майнинг DLR · AUTO / CUDA";Add("DLR Auto: охлаждение завершено; возобновлён тот же сеанс.");
            displayTimer.Start();
        }catch(Exception e){if(dalerCooling||miner!=null)StopMining("DLR: возобновление отменено: "+DalerError(e));}
        finally{busy=false;if(!IsDisposed)SetControls(miner!=null||dalerCooling);}
    }
    async Task<bool> RegulateDaler(Program.Gpu g,Process current){
        if(!dalerAdaptive)return true;
        if(dalerPaced){
            if(g.Temp<=65){if(dalerCoolSince==DateTime.MinValue)dalerCoolSince=DateTime.UtcNow;}else dalerCoolSince=DateTime.MinValue;
            bool canRaise=dalerCoolSince!=DateTime.MinValue&&DateTime.UtcNow-dalerCoolSince>=TimeSpan.FromSeconds(60);
            int next=DalerEngine.PacedDuty(dalerDuty,g.Temp,canRaise);
            if(next!=dalerDuty&&(g.Temp>=77||DateTime.UtcNow-dalerLastAdjust>=TimeSpan.FromSeconds(8))){
                dalerDuty=next;WriteDalerDuty();dalerLastAdjust=DateTime.UtcNow;dalerCoolSince=DateTime.MinValue;
                Add("DLR Smooth: рабочий цикл "+dalerDuty+"% · "+g.Temp+" °C; соединение с пулом не прерывается.");
            }
            if(g.Temp>=79||(dalerDuty==30&&g.Temp>=77)){PauseDalerForCooling(g);return false;}
            state.Text=$"DLR SMOOTH · нагрузка {dalerDuty}% · {g.Temp:0.0} °C";
            return true;
        }
        if(dalerCanControl&&DalerEngine.LowerPower(g) is int target&&DateTime.UtcNow-dalerLastAdjust>=TimeSpan.FromSeconds(12)){
            g=await TryLowerDalerPower(g,target,current);
            if(miner!=current||IsDisposed)return false;
            ShowGpu(g);
            if(!DalerEngine.SafeGpu(g,false)){StopMining("DLR: аварийная остановка при регулировке GPU.");return false;}
        }
        if(DalerEngine.CoolingNeeded(g,dalerCanControl)){PauseDalerForCooling(g);return false;}
        return true;
    }
    void UpdateDalerThermal(Program.Gpu g){
        if(DalerEngine.WarmGpu(g)){state.Text=$"DLR · высокая температура {g.Temp:0.0} °C; остановка при {DalerEngine.StopTemp(g)} °C";if(!dalerWarmWarning){dalerWarmWarning=true;Add(state.Text+". AUTO снижает нагрузку или охлаждает карту.");}}
        else if(g.Temp<76&&dalerWarmWarning){dalerWarmWarning=false;state.Text=dalerAdaptive?"Майнинг DLR · AUTO / CUDA":"Майнинг DLR · CUDA / Pool";Add("DLR: температура снизилась.");}
    }
    string dalerStage="";
    void DalerStage(string stage){dalerStage=stage;state.Text="DLR: "+stage;Add(state.Text);}
    static string DalerGpuError(Program.Gpu g)=>$"{g.Name}: драйвер {g.Driver}, температура {g.Temp:0.0} °C, потребление {g.Watts:0.0} Вт, лимит {g.Limit:0.0} Вт. Требуется драйвер 580+, лимит 60–{DalerEngine.MaxGpuLimit(g)} Вт, потребление ≤{DalerEngine.MaxObservedWatts(g)} Вт, температура перед стартом ≤{DalerEngine.StartTemp(g)} °C.";
    static string DalerError(Exception e)=>e.GetType().Name+": "+e.Message+(e.InnerException is Exception inner?"\n"+inner.GetType().Name+": "+inner.Message:"");
    string? dalerRunFolder;
    DalerEngine.Network? dalerNetwork;
    void CleanDalerFolder(){if(dalerRunFolder is string folder){dalerRunFolder=null;try{Directory.Delete(folder,true);}catch{}}}
    async Task<string> PrepareDaler(){
        if(dalerPaced){
            // Trusted bytes embedded by the signed/checksummed installer build, no external executable substitution.
            using var resource=typeof(DalerEngine).Assembly.GetManifestResourceStream("HyperSearch.DalerPaced")??throw new IOException("DLR Smooth: в сборке отсутствует проверенное ядро.");
            string root=Path.Combine(dir,"daler-smooth");Directory.CreateDirectory(root);
            dalerRunFolder=Path.Combine(root,"run-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dalerRunFolder);
            string target=Path.Combine(dalerRunFolder,DalerEngine.FileName);
            using var memory=new MemoryStream();await resource.CopyToAsync(memory);byte[] bytes=memory.ToArray();
            if(bytes.Length<100000||bytes.Length>100_000_000)throw new IOException("DLR Smooth: неверный размер ядра.");
            await File.WriteAllBytesAsync(target,bytes);await using var check=File.OpenRead(target);
            byte[] expectedHash=SHA256.HashData(bytes);
            byte[] actualHash=await SHA256.HashDataAsync(check);
            if(!CryptographicOperations.FixedTimeEquals(expectedHash,actualHash))throw new IOException("DLR Smooth: проверка SHA-256 не пройдена.");
            WriteDalerDuty();return target;
        }
        string cache=Path.Combine(dir,"daler-v0.10.1");Directory.CreateDirectory(cache);string archive=Path.Combine(cache,"official.zip");
        DalerStage("Проверка архива майнера");
        if(!File.Exists(archive)){
            DalerStage("Загрузка официального CUDA-майнера");
            string temp=Path.Combine(cache,Guid.NewGuid().ToString("N")+".tmp");
            try{await VerifiedDownloads.DownloadAsync(DalerEngine.Url,temp,DalerEngine.Hash,20_000_000,DalerEngine.Size,p=>state.Text=p);File.Move(temp,archive,false);}
            finally{try{File.Delete(temp);}catch{}}
        }
        using var cancel=new CancellationTokenSource(30_000);
        await using var stream=new FileStream(archive,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length!=DalerEngine.Size||!Convert.ToHexString(await SHA256.HashDataAsync(stream,cancel.Token)).Equals(DalerEngine.Hash,StringComparison.OrdinalIgnoreCase))throw new IOException("DLR: SHA-256 не совпадает.");
        DalerStage("SHA-256 совпала; распаковка");
        stream.Position=0;dalerRunFolder=Path.Combine(cache,"run-"+Guid.NewGuid().ToString("N"));return CryptixEngine.Extract(stream,dalerRunFolder,DalerEngine.FileName);
    }
    async Task StartDaler(string address){
        if(busy||miner!=null||IsDisposed)return;
        busy=true;SetControls(false);
        try{
            DalerStage("Проверка адреса и других майнеров");
            var args=DalerEngine.Args(address,"hypersearch");
            address=DalerEngine.NormalizeAddress(address)!;
            CheckDalerOtherMiners();
            DalerStage("Проверка телеметрии GPU");
            var g=await ReadGpu();ShowGpu(g);
            if(!DalerEngine.SafeGpu(g,true))throw new IOException(DalerGpuError(g));
            DalerStage("Подтверждение пользователя");
            if(MessageBox.Show(this,"DLR CUDA / Pool (production)\nПолучатель: "+address+"\nПул: "+DalerEngine.Pool+" (Stratum без TLS).\nТекущий лимит GPU: "+g.Limit+" Вт. SMOOTH для RTX 3060: регулируемая нагрузка непосредственно в CUDA-ядре, без прав администратора. При недостаточном охлаждении возможна безопасная пауза и возобновление до 60 °C в этом сеансе. СТОП или закрытие окна отменяет возобновление.\nТемпературная остановка: "+DalerEngine.StopTemp(g)+" °C. Загрузить проверенный архив и начать локальный майнинг? Закрой другие майнеры. Доход не гарантирован.","Подтверждение DLR",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes){state.Text="DLR: отменено пользователем";Add(state.Text);return;}
            dalerPaced=DalerEngine.MaxGpuLimit(g)==170;dalerDuty=60;dalerCoolSince=DateTime.MinValue;
            await DalerEngine.VerifyProductionAsync(DalerStage);
            var exe=await PrepareDaler();
            if(IsDisposed)return;
            DalerStage("Проверка CPU");
            var cpu=await CpuMonitor.ReadAsync();dalerCpuRequired=cpu.HasValue;
            if(cpu.HasValue&&!CpuMonitor.Safe(cpu,true))throw new IOException("CPU слишком горячий перед запуском.");
            DalerStage("Повторная проверка GPU");
            g=await ReadGpu();ShowGpu(g);if(!DalerEngine.SafeGpu(g,true))throw new IOException(DalerGpuError(g));
            if(IsDisposed)return;
            dalerAdaptive=DalerEngine.MaxGpuLimit(g)==170;dalerCanControl=dalerAdaptive;dalerCooling=false;dalerRapidPauses=0;dalerLastAdjust=DateTime.MinValue;
            if(dalerAdaptive&&!dalerPaced&&g.Limit>150){DalerStage("AUTO: начальный лимит 150 Вт");g=await TryLowerDalerPower(g,DalerEngine.InitialPower(g));if(IsDisposed)return;ShowGpu(g);if(!DalerEngine.SafeGpu(g,true))throw new IOException(DalerGpuError(g));}
            dalerResumeArgs=args;dalerAcceptedBase=dalerRejectedBase=0;
            DalerStage("Запуск CUDA-майнера");
            LaunchDalerProcess(exe,args);
            ResetSessionMetrics();SetMetric(4,"0");SetMetric(5,"0");displayTimer.Start();
            state.Text=dalerPaced?"Майнинг DLR · SMOOTH / CUDA":"Майнинг DLR · CUDA / Pool";Add("DLR production и SHA-256 проверены. Получатель: "+address);timer.Start();_=RefreshDalerMarket();
        }catch(Exception e){if(!IsDisposed){string error="DLR: "+dalerStage+"\n"+DalerError(e);Add(error);bool stopped=StopMining("Запуск DLR отменён.");if(stopped)state.Text="DLR: ошибка — "+dalerStage;MessageBox.Show(this,error+"\n\nПодробности во вкладке Журнал. Не отключайте защиту Windows.","DLR — запуск не состоялся",MessageBoxButtons.OK,MessageBoxIcon.Warning);}}
        finally{busy=false;if(!IsDisposed)SetControls(miner!=null);else CleanDalerFolder();}
    }
    async Task ApplyDalerPower(){
        if(busy||miner!=null||IsDisposed)return;
        var target=(int)dlrGpuLimit.Value;
        if(target<60||target>170)return;
        busy=true;SetControls(false);
        try{
            var old=await ReadGpu();ShowGpu(old);
            if(target>DalerEngine.MaxGpuLimit(old))throw new IOException("Для этой модели допустим лимит не выше "+DalerEngine.MaxGpuLimit(old)+" Вт.");
            if(old.Limit==target){state.Text="DLR: лимит GPU уже "+target+" Вт";return;}
            if(MessageBox.Show(this,"Установить лимит мощности "+target+" Вт для "+old.Name+"? Текущий: "+old.Limit+" Вт. Майнинг не запускается. Необходимы права и поддержка драйвера.","DLR — лимит GPU",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            using var p=new Process{StartInfo=new ProcessStartInfo(NvidiaSmiPath()){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true}};
            foreach(var arg in new[]{"-i","0","-pl",target.ToString(CultureInfo.InvariantCulture)})p.StartInfo.ArgumentList.Add(arg);
            if(!p.Start())throw new IOException("Не удалось запустить nvidia-smi.");
            var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
            using var cts=new CancellationTokenSource(5000);
            try{await p.WaitForExitAsync(cts.Token);}catch{try{p.Kill(true);}catch{}throw;}
            var output=await stdout;var error=await stderr;
            if(p.ExitCode!=0)throw new IOException("nvidia-smi: "+output.Trim()+" "+error.Trim()+". Права или изменение лимита не поддерживаются; настройте Power Limit в утилите видеокарты.");
            var g=await ReadGpu();ShowGpu(g);
            if(g.Limit!=target)throw new IOException("Лимит не подтверждён датчиком: "+g.Limit+" Вт.");
            state.Text="DLR: подтверждённый лимит "+g.Limit+" Вт";Add(state.Text);
        }catch(Exception e){if(!IsDisposed){state.Text="DLR: лимит не изменён или не подтверждён";Add(DalerError(e));MessageBox.Show(this,DalerError(e),"DLR — настройка GPU",MessageBoxButtons.OK,MessageBoxIcon.Warning);}}
        finally{busy=false;if(!IsDisposed)SetControls(miner!=null);}
    }
    async Task RefreshDalerMarket(){
        if(dalerFetching||IsDisposed||(SelectedCoin!=4&&activeCoin!="DLR"))return;
        dalerFetching=true;var input=dlrWallet.Text.Trim();var address=DalerEngine.NormalizeAddress(input);
        try{
            using var http=ForecastModel.NewClient();
            dalerNetwork=DalerEngine.ParsePool(await http.GetStringAsync(DalerEngine.Api));
            string balance="Баланс пула: недоступен";
            if(address!=null){
                try{using var d=JsonDocument.Parse(await http.GetStringAsync(DalerEngine.Api+"/dlr1/miners/"+address.ToLowerInvariant()));var e=d.RootElement;var p=ForecastModel.Read(e,"pendingBalance");var paid=ForecastModel.Read(e,"totalPaid");if(p>=0&&paid>=0)balance=$"Не выплачено: {p:0.########} DLR; выплачено: {paid:0.########} DLR";}catch{}
            }
            if(!IsDisposed&&input==dlrWallet.Text.Trim())dlrDetails.Text=(dalerNetwork is { } n?$"Сеть: {n.Hashrate/1e9m:0.00} GH/s · сложность {n.Difficulty:0.##} · майнеров {n.Miners} · комиссия {n.Fee}% · минимум {n.Minimum} DLR\n":"Сеть недоступна\n")+balance+"\nБаланс кошелька, история выплат и позиция: в приложении пока недоступны.";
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
