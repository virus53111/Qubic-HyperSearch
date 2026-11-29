using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Net.Http;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Drawing;

internal static class Program
{
    internal const string Version = "0.1.2";
    internal const string Panel = "https://qubic-hypersearch.hatchable.site";
    internal const string WalletPage = "https://github.com/pearl-research-labs/pearl/releases";
    internal const string MinerPage = "https://github.com/doktor83/SRBMiner-Multi/releases";
    internal const string PoolPage = "https://pool.kryptex.com/ru/prl";
    internal static bool ValidAddress(string s) => Regex.IsMatch(s, @"\Aprl1[a-z0-9]{20,110}\z");
    internal static bool ValidWorker(string s) => Regex.IsMatch(s, @"\A[A-Za-z0-9_-]{1,32}\z");
    internal static decimal ParseTemperature(string output){
        var rows=output.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
        if(rows.Length==0)throw new FormatException("Датчик GPU не вернул температуру.");
        decimal highest=0;
        foreach(var row in rows){
            var value=row.Trim();
            // The driver can report decimal degrees; never interpret a decimal separator as thousands.
            if(!Regex.IsMatch(value,@"\A[0-9]{1,3}([.,][0-9]{1,6})?\z")||
                !decimal.TryParse(value.Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var degrees)||
                degrees<0||degrees>120)throw new FormatException("Некорректное показание температуры GPU: "+value);
            highest=Math.Max(highest,degrees);
        }
        return highest;
    }
    internal static bool SecurityBlocked(Exception e){
        for(Exception? x=e;x!=null;x=x.InnerException){
            if(x is System.ComponentModel.Win32Exception w && w.NativeErrorCode is 225 or 226)return true;
            if((uint)x.HResult is 0x800700E1u or 0x800700E2u)return true;
        }
        return false;
    }
    internal static string[] Args(string wallet, string worker) {
        if(!ValidAddress(wallet)||!ValidWorker(worker)) throw new ArgumentException("Некорректный адрес или воркер.");
        return new[]{"--disable-cpu","--algorithm","pearlhash","--pool","prl.kryptex.network:8048","--tls","true","--wallet",wallet+"."+worker};
    }
    [STAThread] static int Main(string[] args) {
        if(args.Length==1 && args[0]=="--self-test") {
            if(ValidAddress("")||ValidAddress("prl1x;evil")||ValidWorker("a b")||ValidWorker("a&b")||!ValidWorker("rig-1"))return 1;
            var a=Args("prl1"+new string('a',32),"rig-1");
            if(a.Length!=9||a[^1]!="prl1"+new string('a',32)+".rig-1")return 2;
            if(ParseTemperature("36.31")!=36.31m||ParseTemperature("36,31\r\n61.25\r\n")!=61.25m||ParseTemperature("75.01")<=75m||ParseTemperature("60.01")<=60m)return 3;
            foreach(var bad in new[]{"","N/A","NaN","-1","120.01","36.3.1","36\nN/A","1,234.5"}){
                try{ParseTemperature(bad);return 4;}catch(FormatException){}
            }
            if(!SecurityBlocked(new System.ComponentModel.Win32Exception(225))||!SecurityBlocked(new IOException("blocked",unchecked((int)0x800700E1u))))return 5;
            return 0;
        }
        ApplicationConfiguration.Initialize();Application.Run(new Manager());return 0;
    }
}
internal sealed class Manager : Form {
    readonly TextBox wallet=new(){Dock=DockStyle.Fill,PlaceholderText="prl1…",MaxLength=120};
    readonly TextBox worker=new(){Dock=DockStyle.Fill,Text="rig-1",MaxLength=32};
    readonly TextBox exe=new(){Dock=DockStyle.Fill,ReadOnly=true,PlaceholderText="Выберите официальный SRBMiner-MULTI.exe"};
    readonly RichTextBox log=new(){Dock=DockStyle.Fill,ReadOnly=true,BackColor=Color.FromArgb(21,27,24),ForeColor=Color.FromArgb(220,236,220),Font=new Font("Consolas",10)};
    readonly Label state=new(){AutoSize=true,Text="Остановлен · кошелёк не задан"};
    readonly Button start=new(){Text="ПУСК",AutoSize=true};
    readonly Button stop=new(){Text="СТОП",AutoSize=true,Enabled=false};
    readonly Button choose=new(){Text="Выбрать EXE",AutoSize=true};
    readonly Button download=new(){Text="Скачать официальный майнер",AutoSize=true};
    readonly Label gpu=new(){AutoSize=true,Text="Проверка NVIDIA…"};
    static readonly string data=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PearlMiningManager");
    static string SettingsFile=>Path.Combine(data,"settings.json");
    static string EngineDir=>Path.Combine(data,"SRBMiner-3.9.1");
    const string EngineUrl="https://github.com/doktor83/SRBMiner-Multi/releases/download/3.9.1/SRBMiner-Multi-3-9-1-win64.zip";
    const string EngineSha="4279c95b03eadeb1798becee3810743ad5dfec1eba3d12d71cfb4f107ca2dd02";
    readonly System.Windows.Forms.Timer timer=new(){Interval=5000};
    Process? miner;
    bool checking;
    DateTime deadline;
    public Manager() {
        Text="Pearl Mining Manager "+Program.Version;Width=900;Height=650;MinimumSize=new Size(650,500);StartPosition=FormStartPosition.CenterScreen;
        var root=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(16),ColumnCount=1,RowCount=7};
        for(int i=0;i<6;i++)root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        Controls.Add(root);
        var title=new Label{Text="PEARL  /  MINING MANAGER",Font=new Font("Segoe UI",21,FontStyle.Bold),AutoSize=true,Margin=new Padding(0,0,0,10)};
        root.Controls.Add(title);
        var fields=new TableLayoutPanel{ColumnCount=3,AutoSize=true,Dock=DockStyle.Top};
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,140));fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fields.Controls.Add(new Label{Text="Получатель PRL",AutoSize=true},0,0);fields.Controls.Add(wallet,1,0);fields.Controls.Add(Link("Кошелёк",Program.WalletPage),2,0);
        fields.Controls.Add(new Label{Text="Имя воркера",AutoSize=true},0,1);fields.Controls.Add(worker,1,1);
        fields.Controls.Add(new Label{Text="Майнер",AutoSize=true},0,2);fields.Controls.Add(exe,1,2);fields.Controls.Add(choose,2,2);
        root.Controls.Add(fields);
        var links=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Top};
        links.Controls.Add(download);links.Controls.Add(Link("Источник SRBMiner",Program.MinerPage));links.Controls.Add(Link("Веб-панель",Program.Panel));links.Controls.Add(Link("Пул Kryptex",Program.PoolPage));root.Controls.Add(links);
        root.Controls.Add(new Label{Text="Только локальный запуск. Сессия до 60 минут. NVIDIA: старт ≤60°C, остановка ≥75°C или при потере датчика. Получатель виден перед запуском. Никакого автозапуска.",AutoSize=true,MaximumSize=new Size(700,0),Margin=new Padding(0,8,0,8)});
        var controls=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Top};controls.Controls.Add(start);controls.Controls.Add(stop);controls.Controls.Add(state);controls.Controls.Add(gpu);root.Controls.Add(controls);
        root.Controls.Add(new Label{Text="Журнал майнера",AutoSize=true});
        root.Controls.Add(log);
        choose.Click+=(_,_)=>{using var f=new OpenFileDialog{Filter="SRBMiner-MULTI.exe|SRBMiner-MULTI.exe",CheckFileExists=true};if(f.ShowDialog(this)==DialogResult.OK)exe.Text=f.FileName;};
        LoadSettings();
        var installed=FindEngine();if(installed!=null)exe.Text=installed;
        wallet.Leave+=(_,_)=>SaveSettings();worker.Leave+=(_,_)=>SaveSettings();
        download.Click+=async(_,_)=>await DownloadEngine();
        Shown+=async(_,_)=>{try{gpu.Text="NVIDIA: "+await QueryGpu("name");}catch{gpu.Text="NVIDIA: не обнаружена";}};
        start.Click+=async(_,_)=>await StartMining();
        stop.Click+=(_,_)=>StopMining("Остановлено владельцем.");
        timer.Tick+=async(_,_)=>await CheckMining();
        FormClosing+=(_,e)=>{timer.Stop();if(!StopMining("Закрытие программы.")){e.Cancel=true;MessageBox.Show(this,"Не удалось остановить майнер. Завершите его через Диспетчер задач.");}};
    }

    record Settings(string Wallet,string Worker);
    void LoadSettings(){
        worker.Text="pc-"+Guid.NewGuid().ToString("N")[..10];
        try{
            if(!File.Exists(SettingsFile))return;
            var s=JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsFile));
            if(s!=null){if(Program.ValidAddress(s.Wallet))wallet.Text=s.Wallet;if(Program.ValidWorker(s.Worker))worker.Text=s.Worker;}
        }catch(Exception e){Add("Настройки: "+e.Message);}
    }
    void SaveSettings(){
        try{
            if(!Program.ValidWorker(worker.Text.Trim()))return;
            string address=wallet.Text.Trim().ToLowerInvariant();
            if(address.Length!=0&&!Program.ValidAddress(address))return;
            Directory.CreateDirectory(data);
            string tmp=SettingsFile+".tmp";
            File.WriteAllText(tmp,JsonSerializer.Serialize(new Settings(address,worker.Text.Trim())));
            File.Move(tmp,SettingsFile,true);
        }catch(Exception e){Add("Сохранение: "+e.Message);}
    }
    static string? FindEngine(){
        if(!Directory.Exists(EngineDir))return null;
        return Directory.EnumerateFiles(EngineDir,"SRBMiner-MULTI.exe",SearchOption.AllDirectories).SingleOrDefault();
    }
    async Task DownloadEngine(){
        if(miner!=null||checking)return;
        if(MessageBox.Show(this,"Загрузить официальный SRBMiner-MULTI 3.9.1 с GitHub (39 МБ)?\nБудет проверена SHA-256. Майнинг сам не запустится.","Загрузка майнера",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        checking=true;download.Enabled=start.Enabled=choose.Enabled=false;
        string stage=Path.Combine(data,"download-"+Guid.NewGuid().ToString("N"));
        try{
            Directory.CreateDirectory(stage);
            string zip=Path.Combine(stage,"engine.zip");
            using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(3));
            using var http=new HttpClient{Timeout=TimeSpan.FromMinutes(3)};
            using var response=await http.GetAsync(EngineUrl,HttpCompletionOption.ResponseHeadersRead,cancel.Token);
            response.EnsureSuccessStatusCode();
            if(response.Content.Headers.ContentLength is long size && size!=38909376)throw new IOException("Размер архива не совпадает.");
            await using(var src=await response.Content.ReadAsStreamAsync(cancel.Token))
            await using(var dest=File.Create(zip)){
                byte[] buffer=new byte[65536];long total=0;int n;
                while((n=await src.ReadAsync(buffer,cancel.Token))>0){
                    total+=n;if(total>38909376)throw new IOException("Архив превышает ожидаемый размер.");
                    await dest.WriteAsync(buffer.AsMemory(0,n),cancel.Token);
                }
                if(total!=38909376)throw new IOException("Архив загружен не полностью.");
            }
            await using(var stream=File.OpenRead(zip)){
                string hash=Convert.ToHexString(await SHA256.HashDataAsync(stream,cancel.Token)).ToLowerInvariant();
                if(hash!=EngineSha)throw new IOException("SHA-256 не совпадает. Запуск запрещён.");
            }
            string payload=Path.Combine(stage,"payload");Directory.CreateDirectory(payload);
            using(var archive=ZipFile.OpenRead(zip)){
                long expanded=0;foreach(var e in archive.Entries){
                    expanded+=e.Length;if(expanded>250_000_000)throw new IOException("Архив слишком большой.");
                }
            }
            ZipFile.ExtractToDirectory(zip,payload,false);
            var files=Directory.GetFiles(payload,"SRBMiner-MULTI.exe",SearchOption.AllDirectories);
            if(files.Length!=1)throw new IOException("Исполняемый файл не найден или неоднозначен.");
            if(IsDisposed||Disposing)return;
            if(Directory.Exists(EngineDir))throw new IOException("Ядро уже установлено. Выберите его кнопкой «Выбрать EXE».");
            Directory.Move(payload,EngineDir);exe.Text=FindEngine()??throw new IOException("Ядро не найдено");
            Add("Официальный SRBMiner 3.9.1 загружен, SHA-256 совпала. Для добычи нажмите ПУСК.");
        }catch(Exception e){
            Add(Program.SecurityBlocked(e)?"Windows заблокировала файл майнера. Загрузка и запуск отменены. Не отключайте защиту; проверьте предупреждение в журнале безопасности Windows.":"Загрузка: "+e.Message);
        }
        finally{
            try{if(Directory.Exists(stage))Directory.Delete(stage,true);}catch{}
            checking=false;if(!IsDisposed){download.Enabled=start.Enabled=choose.Enabled=true;}
        }
    }

    Button Link(string label,string url){var b=new Button{Text=label,AutoSize=true};b.Click+=(_,_)=>{try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch(Exception e){Add(e.Message);}};return b;}
    void Add(string s){if(IsDisposed||Disposing)return;if(InvokeRequired){try{BeginInvoke((Action)(()=>Add(s)));}catch{}return;}if(log.TextLength>160000)log.Clear();log.AppendText(s+Environment.NewLine);}
    static async Task<string> QueryGpu(string field){
        // NVIDIA tool must be present in PATH; no downloads or driver changes.
        var system=Path.Combine(Environment.SystemDirectory,"nvidia-smi.exe");
        var vendor=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"NVIDIA Corporation","NVSMI","nvidia-smi.exe");
        var tool=File.Exists(system)?system:File.Exists(vendor)?vendor:throw new InvalidOperationException("nvidia-smi не найден. Установите официальный драйвер NVIDIA.");
        using var p=new Process{StartInfo=new ProcessStartInfo(tool){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true}};
        p.StartInfo.ArgumentList.Add("--query-gpu="+field);
        p.StartInfo.ArgumentList.Add("--format=csv,noheader,nounits");
        if(!p.Start())throw new InvalidOperationException("nvidia-smi не запустился");
        var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
        using var cancel=new CancellationTokenSource(3000);
        try{await p.WaitForExitAsync(cancel.Token);}catch{try{p.Kill(true);}catch{}throw;}
        var output=await stdout;await stderr;
        if(p.ExitCode!=0)throw new InvalidOperationException("Не удалось прочитать температуру GPU");
        return output.Trim();
    }
    static async Task<decimal> Temperature()=>Program.ParseTemperature(await QueryGpu("temperature.gpu"));
    async Task StartMining(){
        if(miner!=null||checking)return;
        if(!Program.ValidAddress(wallet.Text.Trim().ToLowerInvariant())||!Program.ValidWorker(worker.Text.Trim())){Add("Введите публичный адрес PRL и корректное имя воркера.");return;}
        if(!File.Exists(exe.Text)){
            // User-initiated standard download only; failed/blocked downloads never retry or launch.
            if(Directory.Exists(EngineDir)){Add("Установленное ядро отсутствует. Проверьте журнал безопасности Windows; запуск отменён.");return;}
            await DownloadEngine();
            if(IsDisposed||Disposing||!File.Exists(exe.Text))return;
        }
        checking=true;start.Enabled=false;
        try{
            var address=wallet.Text.Trim().ToLowerInvariant();var name=worker.Text.Trim();
            SaveSettings();
            var arguments=Program.Args(address,name);
            if(!File.Exists(exe.Text)||!string.Equals(Path.GetFileName(exe.Text),"SRBMiner-MULTI.exe",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Выберите скачанный с официальной страницы майнер.");
            foreach(var existing in Process.GetProcessesByName("SRBMiner-MULTI")){existing.Dispose();throw new InvalidOperationException("SRBMiner уже запущен. Сначала остановите его.");}
            decimal temp=await Temperature();
            if(IsDisposed||Disposing)return;
            if(temp>60)throw new InvalidOperationException("GPU горячее 60°C. Дождитесь охлаждения.");
            if(MessageBox.Show(this,"Запустить добычу PRL на этом компьютере?\n\nПолучатель: "+address+"\nВоркер: "+name+"\n\nДобыча расходует электричество, нагревает GPU и может быть убыточной. Вы подтверждаете разрешение владельца устройства. Остановка доступна в любое время.","Подтверждение майнинга",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            temp=await Temperature();
            if(IsDisposed||Disposing)return;
            if(temp>60)throw new InvalidOperationException("GPU горячее 60°C.");
            var info=new ProcessStartInfo(exe.Text){WorkingDirectory=Path.GetDirectoryName(exe.Text)!,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=false};
            foreach(var arg in arguments)info.ArgumentList.Add(arg);
            var p=new Process{StartInfo=info};
            p.OutputDataReceived+=(_,e)=>{if(e.Data!=null)Add(e.Data);};
            p.ErrorDataReceived+=(_,e)=>{if(e.Data!=null)Add(e.Data);};
            if(!p.Start()){p.Dispose();throw new InvalidOperationException("Не удалось запустить майнер");}
            miner=p;
            p.BeginOutputReadLine();p.BeginErrorReadLine();
            deadline=DateTime.UtcNow.AddHours(1);state.Text="Майнинг · GPU "+temp+"°C";wallet.Enabled=worker.Enabled=choose.Enabled=download.Enabled=false;stop.Enabled=true;timer.Start();
            Add("Запущено по подтверждению владельца. Получатель: "+address+" / "+name);
        }catch(Exception e){Add(Program.SecurityBlocked(e)?"Windows заблокировала майнер. Запуск отменён. Не отключайте защиту.":e.Message);StopMining("Ошибка запуска.");}
        finally{checking=false;if(!IsDisposed&&miner==null)start.Enabled=true;}
    }
    async Task CheckMining(){
        if(checking||miner==null)return;checking=true;
        var current=miner;
        try{
            if(current.HasExited){StopMining("Майнер завершился.");return;}
            if(DateTime.UtcNow>=deadline){StopMining("Лимит сессии 60 минут.");return;}
            var temp=await Temperature();
            if(IsDisposed||miner!=current)return;
            if(temp>=75){StopMining("Температура достигла "+temp+"°C.");return;}
            state.Text="Майнинг · GPU "+temp+"°C";
        }catch{if(miner==current)StopMining("Потерян контроль температуры.");}
        finally{checking=false;if(!IsDisposed&&miner==null)start.Enabled=true;}
    }
    bool StopMining(string reason){
        timer.Stop();
        if(miner!=null){
            try{if(!miner.HasExited){miner.Kill(true);if(!miner.WaitForExit(3000))throw new Exception("Майнер ещё работает");}}
            catch(Exception e){Add("СТОП: "+e.Message);state.Text="Ошибка остановки";timer.Start();return false;}
            miner.Dispose();miner=null;
        }
        state.Text="Остановлен";wallet.Enabled=worker.Enabled=choose.Enabled=download.Enabled=true;stop.Enabled=false;start.Enabled=!checking;Add(reason);return true;
    }
}