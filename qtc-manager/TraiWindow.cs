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
    readonly WebView2 view=new(){Dock=DockStyle.Fill};
    readonly System.Windows.Forms.Timer parentWatch=new(){Interval=1000};
    readonly Label status=new(){AutoSize=true,ForeColor=Color.Gainsboro};
    readonly Button load=new(){Text="Открыть майнер внутри HyperSearch",AutoSize=true};
    bool loading;
    internal static bool ValidAddress(string a)=>Regex.IsMatch(a,@"\Atrai1[ac-hj-np-z02-9]{20,170}\z");
    internal static bool AllowedNavigation(string s)=>Uri.TryCreate(s,UriKind.Absolute,out var u)&&u.Scheme=="https"&&u.Host=="miner.tenrai-technologies.org"&&u.IsDefaultPort&&string.IsNullOrEmpty(u.UserInfo);
    internal static bool SelfTest()=>ValidAddress(Program.DefaultTraiWallet)&&!ValidAddress("trai1;cmd")&&AllowedNavigation(Origin)&&!AllowedNavigation("https://miner.tenrai-technologies.org.evil.example/")&&!AllowedNavigation("http://miner.tenrai-technologies.org/")&&!AllowedNavigation("https://miner.tenrai-technologies.org:444/");
    internal TraiWindow(string recipient,int parent,string session){
        address=recipient;parentId=parent;profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HyperSearchQuantus","trai-web-"+session);
        Text="HyperSearch / Tenrai • встроенный WebGPU / WASM";Size=new Size(1190,850);MinimumSize=new Size(820,600);BackColor=Color.FromArgb(21,15,34);ForeColor=Color.White;Font=new Font("Segoe UI",10);
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(8)};
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var top=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3};
        top.Controls.Add(new Label{Text="TRAI • официальный майнер в окне программы. Выбери GPU WebGPU, проверь адрес и нажми Start mining.",AutoSize=true,ForeColor=Color.White},0,0);
        top.Controls.Add(new TextBox{ReadOnly=true,Text=address,Dock=DockStyle.Fill},0,1);
        top.Controls.Add(status,0,2);status.Text="Не запущен. Для CPU нет температурной телеметрии; рекомендуем GPU.";
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill};
        var copy=new Button{Text="Копировать адрес TRAI",AutoSize=true};copy.Click+=(_,_)=>{try{Clipboard.SetText(address);status.Text="Адрес скопирован. Вставь и проверь его в Mining address.";}catch{status.Text="Скопируй адрес из поля выше.";}};
        var stop=new Button{Text="СТОП / закрыть TRAI",AutoSize=true};stop.Click+=(_,_)=>Close();
        buttons.Controls.Add(load);buttons.Controls.Add(copy);buttons.Controls.Add(stop);
        layout.Controls.Add(top,0,0);layout.Controls.Add(buttons,0,1);layout.Controls.Add(view,0,2);Controls.Add(layout);
        load.Click+=async(_,_)=>await LoadMiner();
        parentWatch.Tick+=(_,_)=>{try{using var p=Process.GetProcessById(parentId);if(p.HasExited)Close();}catch{Close();}};
        Shown+=(_,_)=>{parentWatch.Start();};
        FormClosing+=(_,_)=>{parentWatch.Stop();try{view.Dispose();}catch{}};
    }
    async Task LoadMiner(){
        if(loading||IsDisposed)return;loading=true;load.Enabled=false;
        try{
            var env=await CoreWebView2Environment.CreateAsync(null,profile);
            if(IsDisposed)return;
            await view.EnsureCoreWebView2Async(env);
            if(IsDisposed)return;var core=view.CoreWebView2;
            core.Settings.AreHostObjectsAllowed=false;core.Settings.IsWebMessageEnabled=false;
            core.Settings.AreDevToolsEnabled=false;core.Settings.AreDefaultContextMenusEnabled=false;
            core.NavigationStarting+=(_,e)=>{if(!AllowedNavigation(e.Uri))e.Cancel=true;};
            core.NewWindowRequested+=(_,e)=>e.Handled=true;
            core.DownloadStarting+=(_,e)=>e.Cancel=true;
            core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            core.ProcessFailed+=(_,_)=>{if(!IsDisposed)BeginInvoke((Action)(()=>{status.Text="WebView2 завершился с ошибкой. Закрой сеанс.";Close();}));};
            core.NavigationCompleted+=(_,e)=>{status.Text=e.IsSuccess?"Проверь адрес и выбери GPU WebGPU. Запуск только кнопкой Start на странице.":"Ошибка загрузки официального майнера: "+e.WebErrorStatus;};
            core.Navigate(Origin);
        }catch(Exception e){if(!IsDisposed){status.Text="WebView2 недоступен: "+e.Message;MessageBox.Show(this,"Требуется исправный Microsoft Edge WebView2 Runtime. Майнинг не запущен.\n"+e.Message,"Tenrai",MessageBoxButtons.OK,MessageBoxIcon.Warning);Close();}}
    }
}
internal sealed partial class Manager
{
    string? traiWebProfile;
    async Task StartTraiEmbedded(string address){
        if(busy||miner!=null||!TraiWindow.ValidAddress(address))return;
        busy=true;SetControls(false);
        try{
            foreach(var name in new[]{Path.GetFileNameWithoutExtension(Program.EngineName),"cryptix-miner","tenrai-miner"})
                foreach(var p in Process.GetProcessesByName(name)){p.Dispose();throw new InvalidOperationException("Другой майнер уже работает. Останови его.");}
            var g=await ReadGpu();ShowGpu(g);
            if(!Program.Safe(g,true))throw new InvalidOperationException("Старт запрещён: NVIDIA GPU ≤60 °C, лимит ≤110 Вт, мощность ≤125 Вт, драйвер 580+.");
            if(MessageBox.Show(this,"Открыть официальный TRAI-майнер в отдельном окне HyperSearch (WebGPU/WASM, не нативный CUDA)?\n\nПолучатель: "+address+"\nПроверь адрес внутри майнера перед Start. Закрой другие майнеры. Подтверди разрешение владельца устройства. Электричество оплачивает владелец, доход не гарантирован. Защита NVIDIA активна, температура CPU не контролируется.\nСТОП в HyperSearch закрывает весь этот сеанс.","Подтверждение TRAI",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            var executable=Environment.ProcessPath??throw new IOException("Не найден файл HyperSearch.");
            var session=Guid.NewGuid().ToString("N");traiWebProfile=Path.Combine(dir,"trai-web-"+session);
            var psi=new ProcessStartInfo(executable){UseShellExecute=false};
            foreach(var arg in new[]{"--trai-window",address,Environment.ProcessId.ToString(),session})psi.ArgumentList.Add(arg);
            activeCoin="TRAI";job=new LifetimeJob();var child=new Process{StartInfo=psi};
            try{if(!child.Start())throw new IOException("Не удалось открыть встроенный TRAI.");miner=child;job.Add(child);}
            catch{try{if(!child.HasExited)child.Kill(true);}catch{}if(miner==null)child.Dispose();throw;}
            ResetSessionMetrics();SetMetric(4,"—");SetMetric(5,"—");displayTimer.Start();timer.Start();state.Text="TRAI · окно открыто; запусти майнер внутри";Add("TRAI WebView2: подтверждённый адрес "+address+"; ожидаем ручной Start.");
        }catch(Exception e){Add("TRAI: "+e.Message);StopMining("Запуск TRAI отменён.");}
        finally{busy=false;SetControls(miner!=null);}
    }
    void CleanTraiProfile(){if(traiWebProfile is string p){traiWebProfile=null;try{Directory.Delete(p,true);}catch{}}}
    void RenderTraiEstimate(){
        SetMetric(0,"—");SetMetric(3,"—");SetMetric(4,"—");SetMetric(5,"—");SetMetric(7,"—");
        SetMetric(6,miner!=null?(DateTime.UtcNow-sessionAt).ToString(@"d\.hh\:mm\:ss"):"—");
        estimate.Text="TRAI: реальный локальный хешрейт H/s и shares видны в окне встроенного майнера. На вкладке Выплаты — баланс пула. Рыночная цена неизвестна; прогноз в евро не рассчитывается.";
        source.Text="WebView2 / официальный Tenrai Browser Miner. Нативное ядро CUDA пока недоступно. GPU-защита HyperSearch активна; CPU температура не контролируется.";
    }
}