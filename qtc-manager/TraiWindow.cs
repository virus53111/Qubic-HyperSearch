using System.Diagnostics;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

// Visible, local, isolated WebView2 session. Never auto-click Start or inject mining code.
internal sealed class TraiWindow : Form
{
    internal const string Origin="https://miner.tenrai-technologies.org/";
    readonly string address;
    readonly int parentId;
    readonly string profile;
    readonly WebView2[] views;
    readonly string mode;
    readonly Label temps=new(){AutoSize=true,ForeColor=Color.LightGreen};
    readonly System.Windows.Forms.Timer parentWatch=new(){Interval=1000};
    readonly Label status=new(){AutoSize=true,ForeColor=Color.Gainsboro};
    readonly Button load=new(){Text="Открыть майнер внутри HyperSearch",AutoSize=true};
    bool loading;
    CpuMonitor.Snapshot? lastSnapshot;
    readonly TraiTelemetryChannel channel;
    bool exitRecorded;
    void CloseWithReason(string reason){exitRecorded=true;channel.RecordExit(reason);Close();}
    internal static bool ValidAddress(string a)=>Regex.IsMatch(a,@"\Atrai1[ac-hj-np-z02-9]{20,170}\z");
    internal static bool AllowedNavigation(string s)=>Uri.TryCreate(s,UriKind.Absolute,out var u)&&u.Scheme=="https"&&u.Host=="miner.tenrai-technologies.org"&&u.IsDefaultPort&&string.IsNullOrEmpty(u.UserInfo);
    internal static bool SelfTest()=>ValidAddress(Program.DefaultTraiWallet)&&!ValidAddress("trai1;cmd")&&AllowedNavigation(Origin)&&!AllowedNavigation("https://miner.tenrai-technologies.org.evil.example/")&&!AllowedNavigation("http://miner.tenrai-technologies.org/")&&!AllowedNavigation("https://miner.tenrai-technologies.org:444/");
    internal TraiWindow(string recipient,int parent,string session,string selectedMode){
        mode=selectedMode;views=Enumerable.Range(0,mode=="hybrid"?2:1).Select(_=>new WebView2{Dock=DockStyle.Fill}).ToArray();
        channel=TraiTelemetryChannel.Open(session);address=recipient;parentId=parent;profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HyperSearchQuantus","trai-web-"+session);
        Text="HyperSearch / Tenrai • "+mode.ToUpperInvariant();Size=new Size(mode=="hybrid"?1500:1190,850);MinimumSize=new Size(820,600);BackColor=Color.FromArgb(21,15,34);ForeColor=Color.White;Font=new Font("Segoe UI",10);
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(8)};
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,128));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var top=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4};
        top.Controls.Add(new Label{Text=mode=="hybrid"?"HYBRID: слева CPU WASM, справа GPU WebGPU. Укажи разные имена воркеров (PC-CPU / PC-GPU).":"TRAI • "+mode.ToUpperInvariant()+" — выбери указанный режим на странице и нажми Start mining.",AutoSize=true,ForeColor=Color.White},0,0);
        top.Controls.Add(new TextBox{ReadOnly=true,Text=address,Dock=DockStyle.Fill},0,1);
        top.Controls.Add(status,0,2);status.Text="Не запущен. Проверь режим и адрес.";top.Controls.Add(temps,0,3);
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill};
        var copy=new Button{Text="Копировать адрес TRAI",AutoSize=true};copy.Click+=(_,_)=>{try{Clipboard.SetText(address);status.Text="Адрес скопирован. Вставь и проверь его в Mining address.";}catch{status.Text="Скопируй адрес из поля выше.";}};
        var stop=new Button{Text="СТОП / закрыть TRAI",AutoSize=true};stop.Click+=(_,_)=>CloseWithReason("Остановлено пользователем в окне TRAI.");
        buttons.Controls.Add(load);buttons.Controls.Add(copy);buttons.Controls.Add(stop);
        var panes=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=views.Length,RowCount=2};
        panes.RowStyles.Add(new RowStyle(SizeType.Absolute,32));panes.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        for(int i=0;i<views.Length;i++){
            panes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/views.Length));
            var role=mode=="hybrid"?(i==0?"CPU":"GPU"):mode.ToUpperInvariant();
            panes.Controls.Add(new Label{Text=role=="CPU"?"CPU • WASM  |  PC-CPU":"GPU • WebGPU  |  PC-GPU",Dock=DockStyle.Fill,ForeColor=role=="CPU"?Color.Plum:Color.LightGreen,Font=new Font("Segoe UI",11,FontStyle.Bold)},i,0);
            panes.Controls.Add(views[i],i,1);
        }
        layout.Controls.Add(top,0,0);layout.Controls.Add(buttons,0,1);layout.Controls.Add(panes,0,2);Controls.Add(layout);
        load.Click+=async(_,_)=>await LoadMiner();
        parentWatch.Tick+=(_,_)=>{
            try{using var p=Process.GetProcessById(parentId);if(p.HasExited){CloseWithReason("Родительский процесс завершён.");return;}}
            catch(Exception e){CloseWithReason("Родитель недоступен: "+e.Message);return;}
            string? readError=null;
            try{
                var s=channel.Latest();
                if(!CpuMonitor.FreshSafe(s,DateTimeOffset.UtcNow)){CloseWithReason("Недействительный или просроченный снимок температур (12 с).");return;}
                lastSnapshot=s;
            }catch(Exception e){readError=e.GetType().Name+": "+e.Message;}
            var latest=lastSnapshot;
            if(latest==null||!CpuMonitor.FreshSafe(latest,DateTimeOffset.UtcNow)){CloseWithReason("Телеметрия окна потеряна: "+(readError??"нет свежего снимка"));return;}
            temps.Text=(latest.Cpu.HasValue?$"CPU {latest.Cpu:0.0} °C":"CPU: — (нет датчика)")+$"  |  GPU {latest.Gpu:0.0} °C  |  GPU {latest.GpuWatts:0.0} W"+(latest.CpuRequired?"  |  защита CPU/GPU":"  |  GPU-защита · CPU до 50% · без таймера")+(readError!=null?"  |  повтор чтения":"");
        };
        Shown+=async(_,_)=>{parentWatch.Start();await LoadMiner();};
        FormClosing+=(_,_)=>{parentWatch.Stop();if(!exitRecorded)channel.RecordExit("Окно TRAI закрыто.");foreach(var v in views)try{v.Dispose();}catch{}};
        FormClosed+=(_,_)=>channel.Dispose();
    }
    async Task LoadMiner(){
        if(loading||IsDisposed)return;loading=true;load.Enabled=false;load.Text="Загрузка майнера…";
        try{
            for(int i=0;i<views.Length;i++){
            var view=views[i];var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(profile,"web-"+i));
            if(IsDisposed)return;
            await view.EnsureCoreWebView2Async(env);
            if(IsDisposed)return;var core=view.CoreWebView2;
            core.Settings.AreHostObjectsAllowed=false;core.Settings.IsWebMessageEnabled=false;
            core.Settings.AreDevToolsEnabled=false;core.Settings.AreDefaultContextMenusEnabled=false;
            core.NavigationStarting+=(_,e)=>{if(!AllowedNavigation(e.Uri))e.Cancel=true;};
            core.NewWindowRequested+=(_,e)=>e.Handled=true;
            core.DownloadStarting+=(_,e)=>e.Cancel=true;
            core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            core.ProcessFailed+=(_,e)=>{if(!IsDisposed)BeginInvoke((Action)(()=>CloseWithReason("WebView2: "+e.ProcessFailedKind)));};
            core.NavigationCompleted+=(_,e)=>{status.Text=e.IsSuccess?"Проверь адрес, режим и имя воркера. Запуск только кнопкой Start на странице.":"Ошибка загрузки официального майнера: "+e.WebErrorStatus;};
            core.Navigate(Origin);}load.Text="Майнер открыт";
        }catch(Exception e){if(!IsDisposed){status.Text="WebView2 недоступен: "+e.Message;MessageBox.Show(this,"Требуется исправный Microsoft Edge WebView2 Runtime. Майнинг не запущен.\n"+e.Message,"Tenrai",MessageBoxButtons.OK,MessageBoxIcon.Warning);Close();}}
    }
}
internal sealed partial class Manager
{
    string? traiWebProfile;
    TraiTelemetryChannel? traiChannel;
    bool traiCpuRequired;
    async Task StartTraiEmbedded(string address){
        if(busy||miner!=null||!TraiWindow.ValidAddress(address))return;
        busy=true;SetControls(false);
        try{
            foreach(var name in new[]{Path.GetFileNameWithoutExtension(Program.EngineName),"cryptix-miner","tenrai-miner"})
                foreach(var p in Process.GetProcessesByName(name)){p.Dispose();throw new InvalidOperationException("Другой майнер уже работает. Останови его.");}
            var selectedMode=traiMode.SelectedIndex switch{1=>"gpu",2=>"hybrid",_=>"cpu"};
            var g=await ReadGpu();ShowGpu(g);var cpu=await RefreshCpu();if(cpu.HasValue&&!CpuMonitor.Safe(cpu,true))throw new InvalidOperationException("CPU слишком горячий: старт только при ≤75 °C.");
            traiCpuRequired=cpu.HasValue;
            int cpuPercent=cpu.HasValue?100:50;
            int gpuLimit=(int)Math.Clamp(g.Limit,60m,110m);
            using(var settings=new Form{Text="TRAI — нагрузка CPU / GPU",Width=440,Height=245,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}){
                var layout=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(12)};
                var cpuChoice=new NumericUpDown{Minimum=25,Maximum=cpu.HasValue?100:50,Increment=5,Value=cpuPercent,Width=120};
                var gpuChoice=new NumericUpDown{Minimum=60,Maximum=110,Increment=5,Value=gpuLimit,Width=120};
                var ok=new Button{Text="Применить",DialogResult=DialogResult.OK,AutoSize=true};
                var cancel=new Button{Text="Отмена",DialogResult=DialogResult.Cancel,AutoSize=true};
                layout.Controls.Add(new Label{Text=cpu.HasValue?"CPU — лимит нагрузки (%)":"CPU — до 50% (нет датчика температуры)",AutoSize=true});
                layout.Controls.Add(cpuChoice);
                layout.Controls.Add(new Label{Text="GPU — лимит мощности (Вт), не разгон",AutoSize=true});
                layout.Controls.Add(gpuChoice);
                var buttons=new FlowLayoutPanel{AutoSize=true};buttons.Controls.Add(ok);buttons.Controls.Add(cancel);layout.Controls.Add(buttons);
                settings.Controls.Add(layout);settings.AcceptButton=ok;settings.CancelButton=cancel;
                if(settings.ShowDialog(this)!=DialogResult.OK)return;
                cpuPercent=(int)cpuChoice.Value;gpuLimit=(int)gpuChoice.Value;
            }
            if(g.Limit!=gpuLimit && Program.Safe(g with {Limit=gpuLimit},true)){
                if(MessageBox.Show(this,$"Лимит GPU сейчас {g.Limit:0.0} Вт. Установить {gpuLimit} Вт через NVIDIA? Windows может запросить права администратора. Настройка действует до сброса драйвера или перезагрузки.","Настройка мощности TRAI",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                var p1=Path.Combine(Environment.SystemDirectory,"nvidia-smi.exe");
                var p2=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"NVIDIA Corporation","NVSMI","nvidia-smi.exe");
                var tool=File.Exists(p1)?p1:File.Exists(p2)?p2:throw new IOException("nvidia-smi не найден.");
                using var adjust=Process.Start(new ProcessStartInfo(tool,"-pl "+gpuLimit.ToString(System.Globalization.CultureInfo.InvariantCulture)){UseShellExecute=true,Verb="runas"})??throw new IOException("Не удалось запустить настройку NVIDIA.");
                using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await adjust.WaitForExitAsync(deadline.Token);
                if(adjust.ExitCode!=0)throw new IOException("NVIDIA не приняла выбранный лимит. Проверь поддержку Power Limit в драйвере.");
                g=await ReadGpu();ShowGpu(g);
                if(g.Limit!=gpuLimit)throw new IOException("Выбранный лимит GPU не применён.");
            }
            if(!Program.Safe(g,true))throw new InvalidOperationException($"Старт запрещён. GPU: {g.Temp:0.0} °C (до 60), мощность {g.Watts:0.0} Вт (до 125), лимит {g.Limit:0.0} Вт (до 110), драйвер {g.Driver} (от 580).");
            if(MessageBox.Show(this,"Открыть TRAI в режиме "+selectedMode.ToUpperInvariant()+" (WebGPU/WASM, не нативный CUDA)?\n\nПолучатель: "+address+"\nПроверь адрес внутри майнера перед Start. Закрой другие майнеры. Подтверди разрешение владельца устройства. Электричество оплачивает владелец, доход не гарантирован. Защита NVIDIA активна. Если датчик CPU доступен, стоп при ≥85 °C или его потере. Без датчика CPU: ограничение CPU всего сеанса до 50% ; таймера нет, температура CPU неизвестна. Не оставляй CPU под длительной нагрузкой без проверки охлаждения. Для HYBRID вручную запусти CPU слева, GPU справа; не запускай два GPU-майнера.\nСТОП в HyperSearch закрывает весь этот сеанс.","Подтверждение TRAI",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            g=await ReadGpu();var measuredAt=DateTimeOffset.UtcNow;ShowGpu(g);cpu=await RefreshCpu();if(!Program.Safe(g,true)||(cpu.HasValue&&!CpuMonitor.Safe(cpu,true))||(traiCpuRequired&&!cpu.HasValue))throw new IOException("Условия безопасного старта изменились.");
            traiCpuRequired=cpu.HasValue;
            var executable=Environment.ProcessPath??throw new IOException("Не найден файл HyperSearch.");
            var session=Guid.NewGuid().ToString("N");traiWebProfile=Path.Combine(dir,"trai-web-"+session);traiChannel=TraiTelemetryChannel.Create(session);traiChannel.Write(cpu,g,traiCpuRequired,measuredAt);
            var psi=new ProcessStartInfo(executable){UseShellExecute=false};
            foreach(var arg in new[]{"--trai-window",address,Environment.ProcessId.ToString(),session,selectedMode})psi.ArgumentList.Add(arg);
            if(!cpu.HasValue && cpuPercent>50)throw new IOException("Датчик CPU недоступен: выбери не более 50%.");
            activeCoin="TRAI";job=new LifetimeJob();if(cpuPercent<100)job.LimitCpu((uint)(cpuPercent*100));var child=new Process{StartInfo=psi};
            try{if(!child.Start())throw new IOException("Не удалось открыть встроенный TRAI.");miner=child;job.Add(child);}
            catch{try{if(!child.HasExited)child.Kill(true);}catch{}if(miner==null)child.Dispose();throw;}
            traiLastGpuAt=measuredAt;ResetSessionMetrics();SetMetric(4,"—");SetMetric(5,"—");displayTimer.Start();timer.Start();state.Text="TRAI · "+selectedMode.ToUpperInvariant()+" · запусти майнер внутри";Add("TRAI WebView2: подтверждённый адрес "+address+"; ожидаем ручной Start.");
        }catch(Exception e){Add("TRAI: "+e.Message);StopMining("Запуск TRAI отменён.");MessageBox.Show(this,e.Message,"TRAI — не удалось запустить",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        finally{busy=false;SetControls(miner!=null);}
    }
    void CleanTraiProfile(){traiChannel?.Dispose();traiChannel=null;if(traiWebProfile is string p){traiWebProfile=null;try{Directory.Delete(p,true);}catch{}}}
    void RenderTraiEstimate(){
        SetMetric(0,"—");SetMetric(3,"—");SetMetric(4,"—");SetMetric(5,"—");SetMetric(7,"—");
        SetMetric(6,miner!=null?(DateTime.UtcNow-sessionAt).ToString(@"d\.hh\:mm\:ss"):"—");
        estimate.Text="TRAI: реальный локальный хешрейт H/s и shares видны в окне встроенного майнера. На вкладке Выплаты — баланс пула. Рыночная цена неизвестна; прогноз в евро не рассчитывается.";
        source.Text="WebView2 / официальный Tenrai Browser Miner. Нативное ядро CUDA пока недоступно. Защита GPU активна. CPU: датчик необязателен; без датчика нагрузка CPU ограничена 50%, таймера нет. HYBRID: два видимых независимых сеанса, суммарный пул на вкладке выплат.";
    }
}