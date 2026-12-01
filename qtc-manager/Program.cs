using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

internal static class Program
{
    internal const string Version = "0.1.32";
    internal const string EngineUrl = "https://quantusminer.com/downloads/qpow-cuda-windows-x86_64.exe";
    // Public payout address supplied by the campaign owner specifically for distribution.
    // Public receiving address explicitly provided by campaign owner; editable before launch.
    internal const string DefaultTraiWallet = "trai1qyq44gxlpp0wv2wehu3ld83j8r68l97anqj9n9w69pdeq8zcm06m2q6v6s0n0nc0dstq5kqv0k";
    internal const string DefaultCpayWallet = "cryptix:qq9dhzunkanvg3c6f98x0e2c76xs9z40u3qunk3kuy5knld4ktyjgj3nax9z8";
    internal const string DefaultWallet = "qzkGSm6uiaVEKsDoncNdSMk2i1GCHmHAmLSKR2Ubv65k1YUYQ";
    internal const string EngineName = "qpow-cuda-windows-x86_64.exe";
    internal const string EngineHash = "23e75ec94886c1f42787404b2387d796672de41150365b44275bb74f908f2a4b";
    internal const string Pool = "ws://quantusminer.com:9901";
    internal const string Docs = "https://quantusminer.com/native";
    internal const string Updates = "https://github.com/virus53111/Qubic-HyperSearch/releases?q=qtc-v";
    internal const string Browser = "https://quantusminer.com/mine.html";
    internal static bool ValidAddress(string s) => Regex.IsMatch(s, @"\Aqz[1-9A-HJ-NP-Za-km-z]{35,70}\z");
    internal static bool ValidWorker(string s) => Regex.IsMatch(s, @"\A[A-Za-z0-9_-]{1,32}\z");
    internal record Gpu(decimal Temp, decimal Watts, decimal Limit, int Driver, string Name);
    internal static Gpu ParseGpu(string output)
    {
        var rows=output.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
        if(rows.Length!=1)throw new FormatException("Первая версия поддерживает ровно одну NVIDIA GPU.");
        var f=rows[0].Split(',').Select(x=>x.Trim()).ToArray();
        if(f.Length!=5)throw new FormatException("Ошибка формата телеметрии.");
        decimal Num(string s) {
            if(!Regex.IsMatch(s,@"\A[0-9]{1,4}(\.[0-9]{1,6})?\z")||
                !decimal.TryParse(s,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var n))
                throw new FormatException("Нет достоверной телеметрии GPU.");
            return n;
        }
        var t=Num(f[0]); var w=Num(f[1]); var l=Num(f[2]);
        if(t>120||w>1500||l<=0||l>1500||!int.TryParse(f[3].Split('.')[0],out int driver)||string.IsNullOrWhiteSpace(f[4]))
            throw new FormatException("Телеметрия вне допустимого диапазона.");
        return new(t,w,l,driver,f[4]);
    }
    internal static string[] Args(string address,string worker)
    {
        if(!ValidAddress(address)||!ValidWorker(worker))throw new ArgumentException("Некорректный адрес или имя.");
        return new[]{"pool",Pool,address,worker,"0.2","1"};
    }
    internal static bool Safe(Gpu g, bool starting) => g.Driver>=580 && g.Limit<=110 && g.Watts<=125 && (starting?g.Temp<=60:g.Temp<75);
    [STAThread] static int Main(string[] args)
    {
        if(args.SequenceEqual(new[]{"--self-test"}))
        {
            if(!ValidAddress(DefaultWallet)||ValidAddress("qz;evil")||ValidWorker("a & b")||!ValidWorker("pc-native"))return 1;
            var g=ParseGpu("36.31, 98.25, 100.00, 581.15, NVIDIA GeForce RTX 3060");
            if(g.Temp!=36.31m||g.Watts!=98.25m||!Safe(g,true)||Safe(g with{Limit=170},true)||Safe(g with{Temp=75},false)||Safe(g with{Driver=579},true))return 2;
            foreach(var bad in new[]{"","N/A, 20, 100, 581, RTX","20, 20, 100, 581, RTX\n20, 20, 100, 581, RTX","20, 20, N/A, 581, RTX"})
            {
                try{ParseGpu(bad);return 3;}catch(FormatException){}
            }
            if(Args(DefaultWallet,"pc-native").Length!=6||Args(DefaultWallet,"pc-native")[2]!=DefaultWallet)return 4;
            if(!CryptixEngine.ValidAddress(DefaultCpayWallet))return 6;
            if(!VerifiedDownloads.SelfTest()||!ForecastModel.SelfTest()||!PoolBalance.SelfTest()||!CryptixEngine.SelfTest()||!CryptixStats.SelfTest()||!TraiWindow.SelfTest()||!CpuMonitor.SelfTest()||!CmfdSetup.SelfTest()||!DalerEngine.SelfTest()||!QuinviumEngine.SelfTest()||!QuipSetup.SelfTest())return 5;
            return 0;
        }
        ApplicationConfiguration.Initialize();
        if(args.Length==5&&args[0]=="--trai-window"){
            if(!TraiWindow.ValidAddress(args[1])||!int.TryParse(args[2],out var pid)||pid<=0||!Guid.TryParseExact(args[3],"N",out _)||args[4] is not ("cpu" or "gpu" or "hybrid"))return 7;
            try{using var parent=Process.GetProcessById(pid);if(parent.HasExited||!string.Equals(parent.ProcessName,"HyperSearchQuantus",StringComparison.OrdinalIgnoreCase))return 7;}catch{return 7;}
            try{Application.Run(new TraiWindow(args[1],pid,args[3],args[4]));return 0;}catch(Exception){return 8;}
        }
        if(args.Length!=0)return 7;
        Application.Run(new Manager());
        return 0;
    }
}

internal sealed class LifetimeJob: IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct Basic
    {
        public long PerProcessUserTimeLimit,PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize,MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass,SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)] struct IoCounters { public ulong A,B,C,D,E,F; }
    [StructLayout(LayoutKind.Sequential)] struct Extended
    {
        public Basic BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit,JobMemoryLimit,PeakProcessMemoryUsed,PeakJobMemoryUsed;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateJobObject(IntPtr attributes,string? name);
    [DllImport("kernel32.dll",SetLastError=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetInformationJobObject(SafeFileHandle h,int cls,ref Extended data,uint size);
    [DllImport("kernel32.dll",SetLastError=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool AssignProcessToJobObject(SafeFileHandle h,IntPtr process);
    [StructLayout(LayoutKind.Sequential)] struct CpuRate { public uint ControlFlags,CpuRateValue; }
    [DllImport("kernel32.dll",EntryPoint="SetInformationJobObject",SetLastError=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetCpuRate(SafeFileHandle h,int cls,ref CpuRate data,uint size);
    public void LimitCpu(uint rate){
        if(rate<1||rate>10000)throw new ArgumentOutOfRangeException(nameof(rate));
        var v=new CpuRate{ControlFlags=0x1|0x4,CpuRateValue=rate};
        if(!SetCpuRate(handle,15,ref v,(uint)Marshal.SizeOf<CpuRate>()))throw new IOException("Windows не смог ограничить нагрузку CPU. Запуск без датчика отменён.",new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
    }
    readonly SafeFileHandle handle;
    public LifetimeJob()
    {
        handle=CreateJobObject(IntPtr.Zero,null);
        var e=new Extended{BasicLimitInformation=new Basic{LimitFlags=0x2000}};
        if(handle.IsInvalid||!SetInformationJobObject(handle,9,ref e,(uint)Marshal.SizeOf<Extended>()))
        {var err=Marshal.GetLastWin32Error();handle.Dispose();throw new System.ComponentModel.Win32Exception(err);}
    }
    public void Add(Process p) {
        if(!AssignProcessToJobObject(handle,p.Handle))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }
    public void Dispose()=>handle.Dispose();
}

internal sealed partial class Manager : Form
{
    readonly TextBox wallet=new(){Width=470,Text=Program.DefaultWallet,MaxLength=80};
    readonly TextBox worker=new(){Width=240,MaxLength=32};
    readonly TextBox engine=new(){Width=470,ReadOnly=true,PlaceholderText="Ядро будет загружено при первом запуске"};
    readonly RichTextBox log=new(){Dock=DockStyle.Fill,ReadOnly=true,BackColor=Color.FromArgb(21,27,30),ForeColor=Color.Gainsboro,Font=new Font("Consolas",10)};
    readonly Label state=new(){AutoSize=true,Text="Остановлен"};
    readonly Label telemetry=new(){AutoSize=true,Text="GPU: —"};
    readonly Label stats=new(){AutoSize=true,Text="Хешрейт: — | Accepted: — | Rejected: —"};
    readonly Button start=new(){Text="ПУСК",AutoSize=true};
    readonly Button stop=new(){Text="СТОП",AutoSize=true,Enabled=false};
    readonly Button choose=new(){Text="Сайт разработчика ядра",AutoSize=true};
    readonly Button docs=new(){Text="Подготовить ядро",AutoSize=true};
    readonly Button update=new(){Text="Обновление программы",AutoSize=true};
    readonly Button browser=new(){Text="Браузерный майнинг",AutoSize=true};
    readonly Button pool=new(){Text="Статистика пула",AutoSize=true};
    readonly System.Windows.Forms.Timer timer=new(){Interval=3000};
    Process? miner;
    LifetimeJob? job;
    bool busy;
    static readonly string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HyperSearchQuantus");
    static string EnginePath=>Path.Combine(dir,"engine-v1.0.8",Program.EngineName);
    static string WorkerName(){
        try{
            Directory.CreateDirectory(dir);
            var file=Path.Combine(dir,"worker.txt");
            if(File.Exists(file)){var s=File.ReadAllText(file).Trim();if(Program.ValidWorker(s))return s;}
            var name="pc-"+Guid.NewGuid().ToString("N")[..10]+"-native";
            File.WriteAllText(file,name);
            return name;
        }catch{return "pc-"+Guid.NewGuid().ToString("N")[..10]+"-native";}
    }
    static Label Caption(string text)=>new(){Text=text,AutoSize=true,Margin=new Padding(3,8,3,3)};
    public Manager()
    {
        Text="HyperSearch / Quantus Mining "+Program.Version;
        worker.Text=WorkerName();
        engine.Text=File.Exists(EnginePath)?EnginePath:"";
        BuildDashboard();
        docs.Click+=async(_,_)=>await PrepareEngine();
        update.Click+=async(_,_)=>await UpdateProgram();
        browser.Click+=(_,_)=>OpenSelectedBrowser();
        pool.Click+=(_,_)=>OpenSelectedPool();
        choose.Click+=(_,_)=>Open(Program.Docs);
        start.Click+=async(_,_)=>await StartSelectedMining();
        stop.Click+=(_,_)=>StopMining("Остановлено пользователем.");
        timer.Tick+=async(_,_)=>await CheckMining();
        Shown+=async(_,_)=>{try{ShowGpu(await ReadGpu());}catch(Exception e){Add(e.Message);}if(!IsDisposed){marketTimer.Start();balanceTimer.Start();_ = RefreshBalance();_ = RefreshCpayBalance();_ = RefreshCpayMarket();_ = RefreshTraiPayout();_ = RefreshCpu();await RefreshMarket();}};
        FormClosing+=(_,e)=>{if(busy&&miner==null&&!dalerCooling){e.Cancel=true;return;}if(!StopMining("Закрытие окна.")){e.Cancel=true;return;}marketTimer.Stop();displayTimer.Stop();balanceTimer.Stop();};
        Add("Майнинг не запущен. Перед стартом остановите другие майнеры, включая браузер.");
    }
    void Open(string url){try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch(Exception e){Add(e.Message);}}
    void Add(string s)
    {
        if(IsDisposed||Disposing)return;
        if(InvokeRequired){try{BeginInvoke((Action)(()=>Add(s)));}catch{}return;}
        if(log.TextLength>100000)log.Clear();
        log.AppendText(s+Environment.NewLine);
        log.SelectionStart=log.TextLength;log.ScrollToCaret();
        if(miner==null||activeCoin=="TRAI")return;
        if(activeCoin=="QU"){var q=QuinviumEngine.Parse(s);if(q!=null)RecordSample(q.Rate.ToString(CultureInfo.InvariantCulture),q.Accepted.ToString(),q.Rejected.ToString(),s);return;}
        if(activeCoin=="DLR"){var v=DalerEngine.ParseStats(s);if(v!=null)RecordDalerStats(v,s);return;}
        if(activeCoin=="CPAY"){var counts=CryptixStats.ParseShares(s);if(counts!=null){cpayShares=counts;SetMetric(4,counts.Accepted.ToString());SetMetric(5,counts.Rejected.ToString());}var cpayRate=CryptixEngine.ParseRate(s);if(cpayRate.HasValue)RecordSample(cpayRate.Value.ToString(CultureInfo.InvariantCulture),cpayShares?.Accepted.ToString()??"—",cpayShares?.Rejected.ToString()??"—",s);return;}
        var rate=Regex.Match(s,@"([0-9]+(?:\.[0-9]+)?)\s+MH/s",RegexOptions.CultureInvariant);
        var ok=Regex.Match(s,@"\baccepted=(\d+)");
        var bad=Regex.Match(s,@"\brejected=(\d+)");
        if(rate.Success&&ok.Success&&bad.Success)RecordSample(rate.Groups[1].Value,ok.Groups[1].Value,bad.Groups[1].Value,s);
    }
    async Task EnsureEngine()
    {
        if(File.Exists(EnginePath)){engine.Text=EnginePath;return;}
        string folder=Path.GetDirectoryName(EnginePath)!;
        Directory.CreateDirectory(folder);
        string temporary=Path.Combine(folder,"download-"+Guid.NewGuid().ToString("N")+".tmp");
        state.Text="Загрузка официального CUDA-ядра…";
        try
        {
            await VerifiedDownloads.DownloadAsync(Program.EngineUrl,temporary,Program.EngineHash,200_000_000,null,progress=>state.Text=progress);
            File.Move(temporary,EnginePath,false);
            engine.Text=EnginePath;
            Add("CUDA-ядро получено с сайта пула; SHA-256 совпала.");
        }
        finally{try{File.Delete(temporary);}catch{}}
    }
    async Task PrepareEngine()
    {
        if(busy||miner!=null)return;
        if(MessageBox.Show(this,"Загрузить официальный CUDA-майнер Quantus Pool v1.0.8 и проверить SHA-256? Майнинг не будет запущен.","Подготовка ядра",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        busy=true;SetControls(false);
        try{await EnsureEngine();Add("Ядро подготовлено. Для майнинга нажмите ПУСК.");}
        catch(Exception e){Add("Загрузка отменена: "+e.Message+". Не отключайте защиту Windows.");}
        finally{state.Text="Остановлен";busy=false;SetControls(false);}
    }
    async Task UpdateProgram()
    {
        if(busy||miner!=null)return;
        busy=true;SetControls(false);
        try
        {
            state.Text="Проверка обновлений…";
            var release=await VerifiedDownloads.FindUpdateAsync();
            if(release==null){Add("Новых версий нет.");return;}
            if(MessageBox.Show(this,"Доступна версия "+release.Version+". Загрузить проверенный установщик и открыть обычный мастер установки? Майнинг не запускается автоматически.","Обновление",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            string folder=Path.Combine(dir,"updates");Directory.CreateDirectory(folder);
            string temp=Path.Combine(folder,"download-"+Guid.NewGuid().ToString("N")+".tmp");
            string target=Path.Combine(folder,"HyperSearchQuantus-Setup-"+release.Version+".exe");
            try
            {
                await VerifiedDownloads.DownloadAsync(release.Url,temp,release.Hash,250_000_000,release.Size,p=>state.Text=p);
                File.Move(temp,target,true);
                Process.Start(new ProcessStartInfo(target){UseShellExecute=true});
                Add("Мастер установки открыт.");
                busy=false;Close();
            }finally{try{File.Delete(temp);}catch{}}
        }catch(Exception e){Add("Обновление отменено: "+e.Message+". Не отключайте защиту Windows.");}
        finally{busy=false;if(!IsDisposed){state.Text="Остановлен";SetControls(false);}}
    }
    void ShowGpu(Program.Gpu g){telemetry.Text=$"{g.Name} | {g.Temp:0.0} °C | {g.Watts:0.0} W | лимит {g.Limit:0} W | драйвер {g.Driver}";RecordGpu(g);}
    static string NvidiaSmiPath(){
        var p1=Path.Combine(Environment.SystemDirectory,"nvidia-smi.exe");
        var p2=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"NVIDIA Corporation","NVSMI","nvidia-smi.exe");
        return File.Exists(p1)?p1:File.Exists(p2)?p2:throw new InvalidOperationException("nvidia-smi не найден. Проверьте драйвер NVIDIA.");
    }
    static async Task<Program.Gpu> ReadGpu(){
        string tool=NvidiaSmiPath();
        using var p=new Process{StartInfo=new ProcessStartInfo(tool){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true}};
        p.StartInfo.ArgumentList.Add("--query-gpu=temperature.gpu,power.draw,power.limit,driver_version,name");
        p.StartInfo.ArgumentList.Add("--format=csv,noheader,nounits");
        if(!p.Start())throw new IOException("Не удалось запустить nvidia-smi.");
        var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
        using var cts=new CancellationTokenSource(3000);
        try{await p.WaitForExitAsync(cts.Token);}catch(OperationCanceledException e){try{p.Kill(true);}catch{}throw new TimeoutException("nvidia-smi не ответил за 3 секунды.",e);}catch{try{p.Kill(true);}catch{}throw;}
        var output=await stdout;var error=await stderr;
        if(p.ExitCode!=0)throw new IOException("nvidia-smi код "+p.ExitCode+": "+error.Trim().Substring(0,Math.Min(300,error.Trim().Length)));
        return Program.ParseGpu(output);
    }
    void SetControls(bool active){active=active||dalerCooling;start.Enabled=!active&&!busy;stop.Enabled=active;wallet.Enabled=worker.Enabled=choose.Enabled=docs.Enabled=update.Enabled=browser.Enabled=!active&&!busy;coinChoice.Enabled=cpayWallet.Enabled=traiWallet.Enabled=traiMode.Enabled=dlrWallet.Enabled=boundWallet.Enabled=xmzWallet.Enabled=dlrCpuCap.Enabled=dlrGpuLimit.Enabled=dlrApplyPower.Enabled=quWallet.Enabled=quIntensity.Enabled=!active&&!busy;RefreshCoinControls();}
    async Task StartMining()
    {
        if(busy||miner!=null)return;
        busy=true;SetControls(false);
        try{
            var address=wallet.Text.Trim();var name=worker.Text.Trim();
            var arguments=Program.Args(address,name);
            foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Program.EngineName))){p.Dispose();throw new InvalidOperationException("CUDA майнер уже работает. Остановите его.");}
            var g=await ReadGpu();ShowGpu(g);
            if(!Program.Safe(g,true))throw new InvalidOperationException("Старт запрещён: требуется драйвер 580+, GPU до 60 °C, установленный лимит до 110 Вт и мощность до 125 Вт.");
            if(MessageBox.Show(this,"Начать добычу QTC на этом компьютере?\n\nВсе начисления: "+address+"\nВоркер: "+name+"\n\nПри первом запуске официальный CUDA-майнер будет загружен с сайта Quantus Pool и проверен. Подтвердите разрешение владельца устройства. Майнинг расходует электричество и может быть убыточным. Закройте браузерный майнер. СТОП доступен всегда. Майнинг продолжается до нажатия СТОП или закрытия программы; защитная остановка при перегреве, нарушении лимитов или потере телеметрии остаётся.","Подтверждение майнинга",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            await EnsureEngine();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await using var stream=new FileStream(EnginePath,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(stream.Length<=0||stream.Length>200_000_000)throw new IOException("Недопустимый размер ядра.");
            var hash=Convert.ToHexString(await SHA256.HashDataAsync(stream,timeout.Token)).ToLowerInvariant();
            if(hash!=Program.EngineHash)throw new IOException("SHA-256 не совпадает. Запуск запрещён.");
            g=await ReadGpu();ShowGpu(g);
            if(!Program.Safe(g,true))throw new IOException("Условия безопасного старта изменились.");
            var psi=new ProcessStartInfo(EnginePath){WorkingDirectory=Path.GetDirectoryName(EnginePath)!,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in arguments)psi.ArgumentList.Add(arg);
            job=new LifetimeJob();
            var process=new Process{StartInfo=psi};
            process.OutputDataReceived+=(_,e)=>{if(e.Data!=null)Add(e.Data);};
            process.ErrorDataReceived+=(_,e)=>{if(e.Data!=null)Add(e.Data);};
            try{if(!process.Start())throw new IOException("Не удалось запустить ядро.");miner=process;job.Add(process);}
            catch{try{if(!process.HasExited)process.Kill(true);}catch{}if(miner==null)process.Dispose();throw;}
            process.BeginOutputReadLine();process.BeginErrorReadLine();
            state.Text="Майнинг QTC — локальный сеанс";
            ResetSessionMetrics();displayTimer.Start();
            Add("SHA-256 совпала. Получатель подтверждён: "+address);
            timer.Start();
        }catch(Exception e){Add("Старт: "+e.Message+". Не отключайте защиту Windows.");StopMining("Запуск отменён.");}
        finally{busy=false;SetControls(miner!=null);}
    }
    DateTimeOffset traiLastGpuAt;
    async Task CheckMining(){
        if(dalerCooling){await CheckDalerCooling();return;}
        if(busy||miner==null)return;
        busy=true;var current=miner;string stage="проверка процесса";
        try{
            if(current.HasExited){
                string reason="Ядро завершилось (код "+current.ExitCode+").";
                if(activeCoin=="TRAI"&&traiChannel!=null){try{reason+=" "+(traiChannel.ExitReason()??"Причина дочернего процесса недоступна.");}catch{}}
                bool wasDaler=activeCoin=="DLR";
                if(wasDaler){var lines=log.Lines;var tail=string.Join("\n",lines.Skip(Math.Max(0,lines.Length-8)));reason="DLR: "+reason+"\n"+tail;}
                bool stopped=StopMining(reason);
                if(wasDaler&&!IsDisposed){if(stopped)state.Text="DLR: майнер завершился; см. Журнал";MessageBox.Show(this,reason,"DLR — завершение процесса",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
                return;
            }
            stage="nvidia-smi";
            Program.Gpu g;
            try{g=await ReadGpu();}
            catch(Exception e) when(activeCoin=="TRAI" && miner==current && DateTimeOffset.UtcNow-traiLastGpuAt<TimeSpan.FromSeconds(8)){
                Add("Телеметрия GPU: "+e.GetType().Name+": "+e.Message+" Повторный опрос в пределах 12 с.");
                state.Text="TRAI · повторный опрос GPU";
                g=await ReadGpu();
            }
            var measuredAt=DateTimeOffset.UtcNow;
            if(miner!=current||IsDisposed)return;ShowGpu(g);
            if(!(activeCoin=="QU"?QuinviumEngine.SafeGpu(g,false):activeCoin=="DLR"?DalerEngine.SafeGpu(g,false):Program.Safe(g,false))){StopMining($"Защитная остановка GPU: {g.Temp:0.0} °C, {g.Watts:0.0} Вт, лимит {g.Limit:0.0} Вт, драйвер {g.Driver}.");return;}
            if(activeCoin=="QU"){stage="CPU QU";var cpu=await CpuMonitor.ReadAsync();if(miner!=current||IsDisposed)return;if((quCpuRequired&&!cpu.HasValue)||(cpu.HasValue&&!CpuMonitor.Safe(cpu,false))){StopMining("QU: перегрев CPU или потерян датчик.");return;}}
            if(activeCoin=="DLR"){stage="AUTO GPU DLR";if(!await RegulateDaler(g,current))return;if(miner!=current||IsDisposed)return;if(!dalerPaced)UpdateDalerThermal(g);stage="датчик CPU DLR";var cpu=await CpuMonitor.ReadAsync();if(miner!=current||IsDisposed)return;if((dalerCpuRequired&&!cpu.HasValue)||(cpu.HasValue&&!CpuMonitor.Safe(cpu,false))){StopMining("DLR: перегрев CPU или потерян датчик.");return;}}
            if(activeCoin=="TRAI"){
                traiLastGpuAt=measuredAt;stage="датчик CPU";
                var cpu=await RefreshCpu();if(miner!=current||IsDisposed)return;
                if((traiCpuRequired&&!cpu.HasValue)||(cpu.HasValue&&!CpuMonitor.Safe(cpu,false))||traiChannel==null){StopMining("Защитная остановка: CPU ≥85 °C или датчик потерян.");return;}
                stage="передача телеметрии окну TRAI";
                traiChannel.Write(cpu,g,traiCpuRequired,measuredAt);
                if(miner!=current||IsDisposed)return;
                state.Text="TRAI · окно активно";
            }
        }catch(Exception e){if(miner==current)StopMining("Потерян контроль телеметрии ["+stage+"]: "+e.GetType().Name+": "+e.Message);}
        finally{busy=false;if(!IsDisposed)SetControls(miner!=null);}
    }
    bool StopMining(string reason){
        dalerCooling=false;dalerResumeArgs=null;
        timer.Stop();
        if(activeCoin=="TRAI"&&miner!=null){try{if(!miner.HasExited&&miner.CloseMainWindow())miner.WaitForExit(2000);}catch{}}
        job?.Dispose();job=null;
        if(miner!=null){
            try{
                if(!miner.HasExited){miner.Kill(true);if(!miner.WaitForExit(3000))throw new IOException("Майнер ещё работает.");}
            }catch(Exception e){Add("СТОП: "+e.Message);state.Text="Ошибка остановки";timer.Start();return false;}
            miner.Dispose();miner=null;
        }
        bool wasDaler=activeCoin=="DLR"||activeCoin=="QU";activeCoin="QTC";CleanCryptixFolder();CleanTraiProfile();CleanDalerFolder();CleanQuFolder();state.Text=wasDaler?reason:"Остановлен";displayTimer.Stop();ClearLive();SetControls(false);Add(reason);return true;
    }
}
