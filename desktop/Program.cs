using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HyperSearch;
static class Program {
 [STAThread] static void Main(string[] args) {
  if(args.Contains("--self-test")) { Environment.ExitCode = Dashboard.SelfTest()&&ReleaseUpdater.SelfTest()&&GpuSafety.SelfTest()&&JetSkiFallback.SelfTest()&&SessionStats.SelfTest()&&EfficiencyView.SelfTest()&&BatchEvidence.SelfTest()&&PoolProbe.SelfTest()&&RootCapture.SelfTest()&&OwnMiner.SelfTest()?0:1; return; }
  ApplicationConfiguration.Initialize();
  using var mutex = new Mutex(true,"Local\\QubicHyperSearch",out bool first);
  if(!first){MessageBox.Show("HyperSearch уже открыт.");return;}
  Application.Run(new Dashboard());
 }
}
sealed record Config(string Address="",string Worker="HyperSearch-PC",bool Gpu=true,bool Cpu=false,int Threads=6,decimal Tariff=.20m,decimal ExtraWatts=60m,decimal Gross=0m);
sealed class Dashboard:Form {
 const string Repo="virus53111/Qubic-HyperSearch", Tag="v3.14.1.0";
 const string ArchiveHash="89fae4071a40afcc3c2b2e20ba0a96262687205518b66556ba338ed1ae31350e";
 const string EngineHash="a21cff5a119634654eaa4517f790cf9e99c59691dc0cdb0140ee45db8011b39a";
 const string Releases="https://github.com/"+Repo+"/releases";
 static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"QubicHyperSearch");
 static readonly string Engine=Path.Combine(Root,"engine",Tag), SettingsPath=Path.Combine(Root,"settings.json");
 static readonly string Ver=Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);
 static readonly Color Bg=Color.FromArgb(13,20,32), Surface=Color.FromArgb(24,35,51), Ink=Color.FromArgb(233,241,250), Muted=Color.FromArgb(151,168,190), Accent=Color.FromArgb(55,212,162);
 static readonly HttpClient Http=new(){Timeout=TimeSpan.FromSeconds(45)};
 readonly TextBox wallet=new(),worker=new(),log=new();
 readonly CheckBox gpu=new(),cpu=new();
 readonly NumericUpDown threads=new(),tariff=new(),extra=new(),gross=new();
 readonly Label state=new(),rate=new(),shares=new(),telemetry=new(),net=new(),balance=new(),uptime=new(),average=new(),energy=new(),efficiency=new();
 readonly SessionStats stats=new();
 readonly Label activeEngine=new(),computeGain=new(),paidGain=new();
 EfficiencyView.CudaResult? lastCuda;
 readonly Button start=new(),stop=new(),install=new(),update=new(),repair=new(),jet=new(),benchmark=new(),cudaTest=new(),poolProbe=new();
 CancellationTokenSource? ownCancel; bool researchActive,batchResearch; Task<string>? researchOut,researchErr;
 long testDeadline;
 readonly System.Windows.Forms.Timer timer=new(){Interval=2000};
 Process? miner; IntPtr job=IntPtr.Zero;
 bool busy,polling,closing,jetActive,balancePolling; DateTime started, lastRate, lastBalance;
 decimal? gpuWatts; string? lastGpu; int generation, missedTelemetry;
 string? sessionFile, diagnosticFile, lastDiagnosticFile; DateTime lastSample, lastPositiveRate; bool warnedZero;
 static Dashboard(){Http.DefaultRequestHeaders.UserAgent.ParseAdd("QubicHyperSearch/"+Ver);}
 public Dashboard(){
  Directory.CreateDirectory(Root); Text="Qubic HyperSearch  •  v"+Ver; BackColor=Bg; ForeColor=Ink; Font=new Font("Segoe UI",10);
  Size=new Size(1190,900); MinimumSize=new Size(1000,800); StartPosition=FormStartPosition.CenterScreen;
  var main=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Padding=new Padding(20)};
  foreach(var h in new[]{58,304,158,112}) main.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
  main.RowStyles.Add(new RowStyle(SizeType.Percent,100)); Controls.Add(main);
  var title=Row(); title.Controls.Add(new Label{Text="QUBIC / HYPERSEARCH",Font=new Font("Segoe UI",22,FontStyle.Bold),ForeColor=Accent,AutoSize=true});state.Text="Остановлен";state.AutoSize=true;state.ForeColor=Muted;state.Margin=new Padding(20,12,0,0);title.Controls.Add(state);main.Controls.Add(title);
  var cards=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=4,Margin=new Padding(0,0,0,10)};
  for(int i=0;i<3;i++)cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,33.33f));for(int i=0;i<4;i++)cards.RowStyles.Add(new RowStyle(SizeType.Percent,25f));
  cards.Controls.Add(Card("СКОРОСТЬ • it/s",rate),0,0);cards.Controls.Add(Card("SHARES • ЖУРНАЛ ДВИЖКА",shares),1,0);cards.Controls.Add(Card("ВИДЕОКАРТА • °C / Вт / %",telemetry),2,0);
  cards.Controls.Add(Card("БАЛАНС КОШЕЛЬКА • QU",balance),0,1);cards.Controls.Add(Card("ОЦЕНКА €/ДЕНЬ • ВРУЧНУЮ",net),1,1);cards.Controls.Add(Card("ВРЕМЯ СЕАНСА",uptime),2,1);cards.Controls.Add(Card("СРЕДНЯЯ СКОРОСТЬ • ДВИЖОК",average),0,2);cards.Controls.Add(Card("ЭНЕРГИЯ GPU • кВт·ч / €",energy),1,2);cards.Controls.Add(Card("SHARES (2) / кВт·ч GPU",efficiency),2,2);
  cards.Controls.Add(Card("АКТИВНЫЙ АЛГОРИТМ",activeEngine),0,3);cards.Controls.Add(Card("CUDA / CPU • ТЕСТ",computeGain),1,3);cards.Controls.Add(Card("ДОБЫЧА / JETSKI • QU/кВт·ч ПК",paidGain),2,3);main.Controls.Add(cards);
  var settings=Section();settings.Controls.Add(Caption("01   КОШЕЛЁК И ПУЛ  /  JETSKI PPLNS",true));
  var a=Row();a.Controls.Add(Caption("Адрес (60 букв)"));wallet.Width=550;wallet.MaxLength=60;a.Controls.Add(wallet);a.Controls.Add(Link("Создать кошелёк",()=>Open("https://wallet.qubic.org/")));settings.Controls.Add(a);
  var b=Row();b.Controls.Add(Caption("Имя ПК"));worker.Width=170;worker.MaxLength=40;b.Controls.Add(worker);gpu.Text="NVIDIA CUDA";gpu.AutoSize=true;b.Controls.Add(gpu);cpu.Text="CPU AVX2";cpu.AutoSize=true;b.Controls.Add(cpu);b.Controls.Add(Caption("Потоки CPU"));Num(threads,1,12,6,0);b.Controls.Add(threads);settings.Controls.Add(b);
  Num(tariff,0,10,.20m,3);Num(extra,0,1500,60,0);Num(gross,0,100000,0,2);
  var c=Row();c.Controls.Add(Link("Расчёт прибыли (необязательно)",ShowEconomics));c.Controls.Add(Caption("Для запуска достаточно адреса и выбранного устройства."));settings.Controls.Add(c);settings.Controls.Add(Caption("Только публичный адрес! Seed и приватные ключи никогда не вводите.")); main.Controls.Add(settings);
  var actions=Section();var buttons=Row();
  ButtonStyle(install,"Установить QLI",false);install.Click+=async(_,_)=>await InstallEngine();
  ButtonStyle(start,"▶  ПУСК JetSki",true);start.Click+=async(_,_)=>await LaunchJetSki();
  ButtonStyle(stop,"■  СТОП",false);stop.Click+=(_,_)=>Stop("Остановлен");
  ButtonStyle(update,"Обновить программу",false);update.Click+=async(_,_)=>await UpdateProgram();
  foreach(var x in new[]{start,stop,update})buttons.Controls.Add(x);
  buttons.Controls.Add(Link("Личный кабинет пула",()=>Open("https://qubic.jetskipool.ai/")));ButtonStyle(poolProbe,"ПУСК HyperSearch",true);poolProbe.AccessibleName="Запустить собственный майнер PoolPay";poolProbe.Click+=async(_,_)=>await LaunchOwn();buttons.Controls.Add(poolProbe);actions.Controls.Add(buttons);
  var reportRow=Row();reportRow.Controls.Add(Link("Открыть отчёты",()=>{Directory.CreateDirectory(Path.Combine(Root,"benchmarks"));Open(Path.Combine(Root,"benchmarks"));}));reportRow.Controls.Add(Link("Копировать диагностику",async()=>await CopyDiagnostics()));ButtonStyle(benchmark,"Тест GPU 15 мин",false);benchmark.Click+=async(_,_)=>{if(!gpu.Checked||cpu.Checked){MessageBox.Show(this,"Для сравнимого теста выберите только NVIDIA CUDA.");return;}if(MessageBox.Show(this,"Запустить обычный JetSki PPLNS на 15 минут? Автоматическая остановка, лимит GPU и температурная защита сохранены. Это платный по электричеству тест, не экспериментальное ядро.","Контрольный тест",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;await LaunchJetSki(true);};reportRow.Controls.Add(benchmark);ButtonStyle(cudaTest,"Тест своего CUDA",false);cudaTest.Click+=async(_,_)=>{var choice=MessageBox.Show(this,"Да — новый тест 128 траекторий. Нет — прежний тест CPU/CUDA. Отмена — ничего не запускать.","Выбор CUDA теста",MessageBoxButtons.YesNoCancel);if(choice==DialogResult.Yes)await LaunchCudaTest(true);else if(choice==DialogResult.No)await LaunchCudaTest();};reportRow.Controls.Add(cudaTest);reportRow.Controls.Add(Link("Что значит ×?",ShowEfficiency));actions.Controls.Add(reportRow);main.Controls.Add(actions);
  log.Dock=DockStyle.Fill;log.Multiline=true;log.ReadOnly=true;log.ScrollBars=ScrollBars.Vertical;log.WordWrap=false;log.BackColor=Surface;log.ForeColor=Ink;log.Font=new Font("Consolas",10);main.Controls.Add(log);
  LoadConfig();lastCuda=EfficiencyView.LoadLatest(Path.Combine(Root,"benchmarks"));ShowEfficiencyCards();RefreshControls();timer.Tick+=async(_,_)=>await Poll();timer.Start();
  FormClosing+=(_,e)=>{if(busy){ownCancel?.Cancel();e.Cancel=true;return;}closing=true;timer.Stop();Stop("Остановлен");Save();};
  foreach(var n in new[]{tariff,extra,gross})n.ValueChanged+=(_,_)=>Profit();
  Append("ПУСК JetSki запускает обычный майнер. Собственный CUDA работает только в тесте; ускорение добычи не измерено. Для GPU требуется проверенный лимит мощности не выше 110 Вт; остановка при 75°C, запуск только после охлаждения до 60°C.");
 }
 static FlowLayoutPanel Row()=>new(){AutoSize=true,WrapContents=false,Margin=new Padding(0,2,0,2)};
 static FlowLayoutPanel Section()=>new(){Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,BackColor=Surface,Padding=new Padding(10),Margin=new Padding(0,0,0,8)};
 static Label Caption(string text,bool strong=false)=>new(){Text=text,AutoSize=true,ForeColor=strong?Accent:Muted,Margin=new Padding(3,5,5,2)};
 static Panel Card(string title,Label value){var p=new Panel{Dock=DockStyle.Fill,BackColor=Surface,Padding=new Padding(10),Margin=new Padding(0,0,6,6)};
  var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=new Padding(0),Padding=new Padding(0)};
  layout.RowStyles.Add(new RowStyle(SizeType.Percent,42));layout.RowStyles.Add(new RowStyle(SizeType.Percent,58));
  var label=Caption(title);label.Dock=DockStyle.Fill;label.AutoSize=false;label.Margin=new Padding(0);label.TextAlign=ContentAlignment.MiddleLeft;label.AutoEllipsis=true;
  value.Text="—";value.Font=new Font("Segoe UI",14,FontStyle.Bold);value.Dock=DockStyle.Fill;value.Margin=new Padding(0);value.TextAlign=ContentAlignment.MiddleLeft;value.AutoEllipsis=true;
  layout.Controls.Add(label,0,0);layout.Controls.Add(value,0,1);p.Controls.Add(layout);return p;}
 void ShowEfficiencyCards(){
  activeEngine.Text=ownCancel!=null?"HyperSearch • PoolPay":researchActive?"CUDA • только тест":miner!=null?(jetActive?"JetSki • обычный":"QLI • обычный"):"Остановлен";
  computeGain.Text=researchActive?"Измеряется…":lastCuda is { } r?"×"+r.Multiplier.ToString("0.00")+" • 9/9":"Нет замера";
  paidGain.Text="Не измерено";
  activeEngine.ForeColor=researchActive?Accent:Ink;computeGain.ForeColor=lastCuda!=null&&!researchActive?Accent:Ink;paidGain.ForeColor=Muted;
 }
 void ShowEfficiency(){
  using var dialog=new Form{Text="Эффективность HyperSearch",StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(610,470),BackColor=Bg,ForeColor=Ink,Font=Font,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false};
  var body=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(16),ColumnCount=1,RowCount=5};
  foreach(var h in new[]{66,84,86,114})body.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
  body.RowStyles.Add(new RowStyle(SizeType.Percent,100));
  void Add(string heading,string detail,int row){
   var p=new TableLayoutPanel{Dock=DockStyle.Fill,BackColor=Surface,Padding=new Padding(8),ColumnCount=1,RowCount=2,Margin=new Padding(0,0,0,6)};
   p.RowStyles.Add(new RowStyle(SizeType.Absolute,24));p.RowStyles.Add(new RowStyle(SizeType.Percent,100));
   p.Controls.Add(new Label{Text=heading,ForeColor=Accent,Dock=DockStyle.Fill,Font=new Font(Font,FontStyle.Bold)},0,0);
   p.Controls.Add(new Label{Text=detail,ForeColor=Ink,Dock=DockStyle.Fill},0,1);body.Controls.Add(p,0,row);
  }
  Add("1. Что сейчас работает",activeEngine.Text+". ПУСК JetSki не включает собственное ядро.",0);
  Add("2. Ускорение вычислений",lastCuda is { } r?$"Последний успешный локальный тест: ×{r.Multiplier:0.00} относительно последовательного CPU. CPU {r.Cpu:0.00} с; GPU {r.Gpu:0.00} с. 9/9; это НЕ доход.":"Нет завершённого локального теста 9/9. Не подставляем чужие замеры.",1);
  Add("3. Реальная добыча: ×?", "Не измерено. Нужны подтверждённые выплаты пула в QU и энергия всего ПК в кВт·ч за сопоставимые периоды для обоих движков.",2);
  Add("4. Цели (не прогноз)","×300 и ×1000 по QU/кВт·ч всего ПК относительно JetSki. SHARES в журнале, it/s, оценка €/день и энергия только GPU не доказывают эту эффективность.",3);
  var ok=new Button{DialogResult=DialogResult.OK};ButtonStyle(ok,"Понятно",true);ok.Anchor=AnchorStyles.Right|AnchorStyles.Bottom;body.Controls.Add(ok,0,4);dialog.AcceptButton=ok;dialog.Controls.Add(body);dialog.ShowDialog(this);
 }
 void ShowEconomics(){
  using var dialog=new Form{Text="Расчёт прибыли (необязательно)",StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(500,290),BackColor=Bg,ForeColor=Ink,Font=Font,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false};
  var panel=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(16),ColumnCount=2,RowCount=5};
  panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,70));panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,30));
  var explanation=new Label{Text="Эти поля не нужны для майнинга. Доход вводится вручную по данным пула, расход электричества вычитается автоматически.",Dock=DockStyle.Fill,ForeColor=Muted};
  panel.RowStyles.Add(new RowStyle(SizeType.Absolute,78));panel.Controls.Add(explanation,0,0);panel.SetColumnSpan(explanation,2);
  var t=new NumericUpDown();Num(t,0,10,tariff.Value,3);
  var e=new NumericUpDown();Num(e,0,1500,extra.Value,0);
  var g=new NumericUpDown();Num(g,0,100000,gross.Value,2);
  int row=1;
  foreach(var item in new[]{(Caption("Цена электричества, €/кВт·ч"),t),(Caption("Остальной ПК, Вт (оценка)"),e),(Caption("Валовый доход пула, €/день"),g)}){
   panel.RowStyles.Add(new RowStyle(SizeType.Absolute,39));panel.Controls.Add(item.Item1,0,row);panel.Controls.Add(item.Item2,1,row++);
  }
  var ok=new Button{Text="Сохранить",DialogResult=DialogResult.OK,AutoSize=true};ButtonStyle(ok,"Сохранить",true);panel.Controls.Add(ok,1,4);dialog.AcceptButton=ok;
  dialog.Controls.Add(panel);if(dialog.ShowDialog(this)==DialogResult.OK){tariff.Value=t.Value;extra.Value=e.Value;gross.Value=g.Value;Save();Profit();}
 }
 static void Num(NumericUpDown n,decimal min,decimal max,decimal val,int dp){n.Minimum=min;n.Maximum=max;n.DecimalPlaces=dp;n.Value=val;n.Width=82;n.Increment=dp>0?.01m:1m;}
 static void ButtonStyle(Button b,string t,bool primary){b.Text=t;b.AutoSize=true;b.Height=36;b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=0;b.BackColor=primary?Accent:Color.FromArgb(43,59,78);b.ForeColor=primary?Bg:Ink;b.Padding=new Padding(7,3,7,3);}
 static Button Link(string t,Action act){var b=new Button();ButtonStyle(b,t,false);b.Click+=(_,_)=>act();return b;}
 static void Open(string url){try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch(Exception e){MessageBox.Show(e.Message);}}
 void Append(string text){if(closing||IsDisposed)return;if(InvokeRequired){try{BeginInvoke((Action)(()=>Append(text)));}catch(InvalidOperationException){}return;}if(log.TextLength>100000)log.Text=log.Text[^50000..];log.AppendText(text+Environment.NewLine);}
 void LoadConfig(){Config s=new();try{if(File.Exists(SettingsPath))s=JsonSerializer.Deserialize<Config>(File.ReadAllText(SettingsPath))??s;}catch(Exception e){Append("Настройки: "+e.Message);}
  wallet.Text=s.Address;worker.Text=s.Worker;gpu.Checked=s.Gpu;cpu.Checked=s.Cpu;threads.Value=Math.Clamp(s.Threads,1,12);tariff.Value=Math.Clamp(s.Tariff,0,10);extra.Value=Math.Clamp(s.ExtraWatts,0,1500);gross.Value=Math.Clamp(s.Gross,0,100000);}
 void Save(){try{var s=new Config(wallet.Text.Trim(),worker.Text.Trim(),gpu.Checked,cpu.Checked,(int)threads.Value,tariff.Value,extra.Value,gross.Value);File.WriteAllText(SettingsPath,JsonSerializer.Serialize(s));}catch(Exception e){Append("Настройки: "+e.Message);}}
 static bool ValidAddress(string address)=>Regex.IsMatch(address,@"\A[A-Z]{60}\z");
 static string? FindEngine()=>Directory.Exists(Engine)?Directory.EnumerateFiles(Engine,"qli-Client.exe",SearchOption.AllDirectories).FirstOrDefault():null;
 static bool VerifyEngine(string exe){using var stream=File.OpenRead(exe);return Convert.ToHexString(SHA256.HashData(stream)).Equals(EngineHash,StringComparison.OrdinalIgnoreCase);}
 void RefreshControls(){ShowEfficiencyCards();bool active=miner!=null;start.Enabled=!active&&!busy;stop.Enabled=active||ownCancel!=null;install.Enabled=!active&&!busy;update.Enabled=!active&&!busy;repair.Enabled=!active&&!busy;jet.Enabled=!active&&!busy;benchmark.Enabled=!active&&!busy;cudaTest.Enabled=!active&&!busy;poolProbe.Enabled=!active&&!busy;foreach(var c in new Control[]{wallet,worker,gpu,cpu,threads})c.Enabled=!active&&!busy;}
 async Task LaunchCudaTest(bool batch=false){
  if(busy||miner!=null)return;
  if(!gpu.Checked||cpu.Checked){MessageBox.Show(this,"Выберите только NVIDIA CUDA.");return;}
  if(MessageBox.Show(this,batch?"Три CUDA режима на одинаковых 128 эталонных траекториях. До 6 минут. Проверяем точность и скорость, НЕ майнинг. Стоп при 70°C или потере лимита. Продолжить?":"Сравнение полного поиска CPU и двух CUDA-алгоритмов на сохранённых данных QUBIC. До 6 минут, не майнинг. Проверка температуры, мощности и точности. Продолжить?","Эксперимент CUDA",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
  busy=true;RefreshControls();state.Text="CUDA • подготовка";
  try{
   var exe=Path.Combine(AppContext.BaseDirectory,batch?"HyperSearchBatch.exe":"HyperSearchFullWalk.exe");
   var fixture=Path.Combine(AppContext.BaseDirectory,batch?"batch128.bin":"full-walk.bin");
   if(!File.Exists(fixture))throw new Exception("Отсутствует проверенное задание QUBIC.");
   if(!File.Exists(exe))throw new Exception("Компонент CUDA отсутствует. Обновите программу.");
   var m=await GpuSafety.Read();
   if(m.Temp>60)throw new Exception("Дождитесь охлаждения GPU до 60°C.");
   if(!GpuSafety.SafeLimit(m.Limit)){
    if(MessageBox.Show(this,"Для теста необходим пониженный лимит GPU (100 Вт или поддерживаемый минимум до 110 Вт). Настройка драйвера может сохраняться до перезагрузки. Применить?","Лимит GPU",MessageBoxButtons.YesNo)!=DialogResult.Yes){state.Text="Тест отменён";return;}
    await GpuSafety.ApplyLimit(m);m=await GpuSafety.Read();
   }
   if(m.Temp>60||!GpuSafety.SafeLimit(m.Limit))throw new Exception("Безопасные условия не подтверждены.");
   var psi=new ProcessStartInfo(exe){WorkingDirectory=AppContext.BaseDirectory,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
   psi.ArgumentList.Add(batch?"--suite":"--gpu-suite");psi.ArgumentList.Add(fixture);
   job=CreateKillJob();var p=new Process{StartInfo=psi};
   try{if(!p.Start())throw new Exception("CUDA тест не запущен.");miner=p;}catch{p.Dispose();throw;}
   if(!AssignProcessToJobObject(job,p.Handle))throw new Exception("Не удалось ограничить процесс CUDA.");
   researchActive=true;batchResearch=batch;jetActive=false;started=DateTime.UtcNow;missedTelemetry=0;testDeadline=Environment.TickCount64+360000;stats.Reset(started);
   researchOut=p.StandardOutput.ReadToEndAsync();researchErr=p.StandardError.ReadToEndAsync();
   var dir=Path.Combine(Root,"benchmarks");Directory.CreateDirectory(dir);lastDiagnosticFile=Path.Combine(dir,"cuda-full-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]+".log");File.WriteAllText(lastDiagnosticFile,"HyperSearch "+Ver+" full walk started; awaiting completion."+Environment.NewLine);
   rate.Text="Тест";shares.Text="Не майнинг";average.Text="—";energy.Text="—";efficiency.Text="—";state.Text="CUDA • проверка";
   Append(batch?"Массовый тест CUDA: 128 путей × 3 режима, до 360 с. Стоп при 70°C. Не майнинг.":"Полный тест CUDA запущен. CPU + два GPU варианта, до 360 с. Стоп при 70°C или потере безопасного лимита. Не приносит монеты.");
  }catch(Exception e){Stop("CUDA • запуск отменён");Append(e.Message);MessageBox.Show(this,e.Message);}
  finally{busy=false;RefreshControls();}
 }
 async Task FinishCudaTest(Process p){
  int token=generation;int code=p.ExitCode;
  string output=researchOut==null?"":await researchOut;
  string error=researchErr==null?"":await researchErr;
  if(token!=generation||miner!=p)return;
  bool batch=batchResearch;
  bool passed=code==0&&(batch?BatchEvidence.Parse(output)!=null:output.Contains("FULL CPU MATCH 3/3",StringComparison.Ordinal)&&output.Contains("RESIDENT GPU MATCH 3/3 mode=--gpu-replay",StringComparison.Ordinal)&&output.Contains("RESIDENT GPU MATCH 3/3 mode=--packed256",StringComparison.Ordinal)&&output.Contains("FULL SUITE MATCH 9/9",StringComparison.Ordinal));
  string report="HyperSearch "+Ver+" offline CUDA test"+Environment.NewLine+output+Environment.NewLine+error+Environment.NewLine+stats.Summary()+Environment.NewLine+"Exit: "+code+"; passed: "+passed;
  try{var dir=Path.Combine(Root,"benchmarks");Directory.CreateDirectory(dir);lastDiagnosticFile=Path.Combine(dir,"cuda-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+ "-"+Guid.NewGuid().ToString("N")[..8]+".log");File.WriteAllText(lastDiagnosticFile,report);}catch(Exception e){Append("Отчёт CUDA: "+e.Message);}
  if(passed&&!batch){var result=EfficiencyView.Parse(report);if(result!=null)lastCuda=result;}
  if(passed&&batch&&BatchEvidence.Parse(output) is { } resultBatch)Append($"Массовый тест: 32 блока {128/resultBatch.Base:0.00} путей/с; 128 блоков {128/resultBatch.Wide:0.00} путей/с; оптимизация {128/resultBatch.Opt:0.00} путей/с. Относительно 32 блоков ×{resultBatch.Base/resultBatch.Opt:0.00}. НЕ доход.");
  Append(report);Stop(passed?"CUDA • тест пройден":"CUDA • тест не пройден");shares.Text=passed?(batch?"384/384 путей":"9/9 циклов"):"Ошибка теста";
 }
 async Task LaunchJetSki(bool timedTest=false){
  if(busy||miner!=null)return;
  string address=wallet.Text.Trim(),name=worker.Text.Trim();
  if(!ValidAddress(address)||address.All(c=>c=='A')){MessageBox.Show(this,"Сначала укажите публичный адрес Qubic.");return;}
  if(!gpu.Checked&&!cpu.Checked){MessageBox.Show(this,"Выберите GPU или CPU.");return;}
  if(name=="HyperSearch-PC"){name="HyperSearch-"+Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(address)))[..8];worker.Text=name;}
  if(!Regex.IsMatch(name,@"\A[A-Za-z0-9_-]{1,40}\z")){MessageBox.Show(this,"Имя ПК: латинские буквы, цифры, дефис или подчёркивание.");return;}
  busy=true;RefreshControls();state.Text="Подготовка JetSki";
  try{
   using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(4));
   var progress=new Progress<int>(p=>{if(busy)state.Text="JetSki • загрузка "+p+"%";});
   string exe=await JetSkiFallback.Prepare(Http,Path.Combine(Root,"jetski-v4.5"),progress,deadline.Token);
   if(gpu.Checked){
    var metrics=await GpuSafety.Read();
    if(metrics.Temp>60)throw new Exception("GPU ещё горячая: "+metrics.Temp+"°C. Дождитесь 60°C или ниже.");
    if(!GpuSafety.SafeLimit(metrics.Limit)){
     if(MessageBox.Show(this,"После перегрева включаем защитный лимит GPU (100 Вт, либо поддерживаемый минимум не выше 110 Вт). Это настройка драйвера NVIDIA, она может действовать и в других приложениях до сброса или перезагрузки. Windows может запросить разрешение администратора только для nvidia-smi. Применить?","Безопасный запуск GPU",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes){state.Text="Запуск отменён";return;}
     await GpuSafety.ApplyLimit(metrics);metrics=await GpuSafety.Read();
     if(!GpuSafety.SafeLimit(metrics.Limit))throw new Exception("Драйвер не подтвердил безопасный лимит. GPU-майнинг не запущен.");
    }
    if(metrics.Temp>60)throw new Exception("GPU ещё горячая. Дождитесь охлаждения.");
    Append("Защита GPU: лимит "+metrics.Limit+" Вт; "+metrics.Temp+"°C перед запуском. Стоп при 75°C.");
   }
   Save();job=CreateKillJob();int token=++generation;
   var psi=new ProcessStartInfo(exe){WorkingDirectory=Path.GetDirectoryName(exe)!,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=System.Text.Encoding.UTF8,StandardErrorEncoding=System.Text.Encoding.UTF8};
   foreach(var arg in JetSkiFallback.Arguments(address,name,gpu.Checked,cpu.Checked,(int)threads.Value))psi.ArgumentList.Add(arg);
   var p=new Process{StartInfo=psi};
   p.OutputDataReceived+=(_,e)=>{if(e.Data!=null)OnLine(e.Data,token);};p.ErrorDataReceived+=(_,e)=>{if(e.Data!=null)OnLine(e.Data,token);};
   try{if(!p.Start())throw new Exception("JetSki не запущен.");miner=p;}catch{p.Dispose();throw;}
   if(!AssignProcessToJobObject(job,p.Handle))throw new Exception("Не удалось ограничить дочерние процессы JetSki.");
   jetActive=true;started=DateTime.UtcNow;missedTelemetry=0;lastRate=DateTime.MinValue;lastPositiveRate=started;warnedZero=false;testDeadline=timedTest?Environment.TickCount64+15*60*1000:0;BeginSession();
   if(timedTest)Append("Контрольный тест: автоматический СТОП через 15 минут.");
   rate.Text="—";shares.Text="—";state.Text="JetSki • ожидаем задания";
   p.BeginOutputReadLine();p.BeginErrorReadLine();
   Append("JetSki PPLNS запущен: "+name+". Статистика читается из реального журнала.");
  }catch(Exception e){Stop("Запуск остановлен");Append("JetSki: "+e.Message);MessageBox.Show(this,e.Message,"Запуск");}
  finally{busy=false;RefreshControls();}
 }
 async Task UpdateProgram(){
  if(busy||miner!=null)return;
  busy=true;RefreshControls();string oldState=state.Text;bool handoff=false;
  string? folder=null;
  try{
   state.Text="Проверка обновлений…";update.Text="Проверка…";
   using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(4));
   var release=await ReleaseUpdater.GetLatest(Http,deadline.Token);
   if(release.Version<=Version.Parse(Ver)){
    MessageBox.Show(this,"У вас уже актуальная версия "+Ver+".","Обновление");return;
   }
   folder=Path.Combine(Root,"updates",Guid.NewGuid().ToString("N"));
   Directory.CreateDirectory(folder);
   state.Text="Скачивание v"+release.Version;
   var progress=new Progress<int>(p=>{if(!closing)update.Text="Загрузка "+p+"%";});
   string installer=await ReleaseUpdater.Download(Http,release,folder,progress,deadline.Token);
   state.Text="Установка v"+release.Version;update.Text="Установка…";
   Save();
   var psi=new ProcessStartInfo(installer){UseShellExecute=false,WorkingDirectory=folder};
   foreach(var arg in new[]{"/SILENT","/NORESTART","/CLOSEAPPLICATIONS","/NORESTARTAPPLICATIONS","/AUTOREOPEN=1","/LOG="+Path.Combine(folder,"install.log")})psi.ArgumentList.Add(arg);
   using var process=Process.Start(psi)??throw new Exception("Не удалось запустить установщик.");
   handoff=true;Append("Проверено SHA-256. Установка запущена.");
  }catch(Exception e){Append("Обновление: "+e.Message);MessageBox.Show(this,"Обновление не установлено. "+e.Message,"Ошибка обновления",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
  finally{
   busy=false;update.Text="Обновить программу";
   if(handoff){Close();}else{state.Text=oldState;RefreshControls();if(folder!=null){try{Directory.Delete(folder,true);}catch{}}}
  }
 }
 async Task RepairEngine(){
  if(busy||miner!=null)return;
  if(MessageBox.Show(this,"Программа скачает официальный Microsoft Visual C++ x64, проверит цифровую подпись Microsoft и предложит установку или восстановление библиотек. Затем заново скачает проверенный QLI. Windows может запросить разрешение администратора только для установщика Microsoft. Кошелёк сохранится. Продолжить?","Восстановление запуска",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
  busy=true;RefreshControls();string? folder=null;bool proceed=false;
  try{
   state.Text="Проверка библиотек Windows";
   folder=Path.Combine(Root,"repair",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
   Append(WindowsDiagnostics.RuntimeStatus());
   state.Text="Скачивание библиотек Microsoft";
   string exe=await WindowsDiagnostics.DownloadRuntime(Http,folder);
   state.Text="Восстановление библиотек";
   int exit=await WindowsDiagnostics.InstallRuntime(exe);
   Append("Microsoft VC++: код "+exit+"; "+WindowsDiagnostics.RuntimeStatus());
   if(exit==3010||exit==1641){state.Text="Нужна перезагрузка Windows";MessageBox.Show(this,"Microsoft завершил установку. Перезагрузите компьютер, затем нажмите «Исправить запуск» или переустановите QLI.","Перезагрузка");return;}
   if(exit!=0&&exit!=1638)throw new Exception("Установщик Microsoft завершился с кодом "+exit+".");
   proceed=true;
  }catch(Exception e){Append("Восстановление: "+e.Message);state.Text="Ошибка восстановления";MessageBox.Show(this,e.Message,"Восстановление");}
  finally{busy=false;RefreshControls();if(folder!=null){try{Directory.Delete(folder,true);}catch{}}}
  if(proceed){await InstallEngine(true);Append("Если QLI установлен, выберите NVIDIA CUDA и нажмите ПУСК.");}
 }
 async Task LaunchOwn(){
  if(busy||miner!=null||ownCancel!=null)return;
  string address=wallet.Text.Trim();
  if(!ValidAddress(address)||address.All(c=>c=='A')||!gpu.Checked||cpu.Checked){MessageBox.Show(this,"Укажите публичный адрес и выберите только NVIDIA CUDA.");return;}
  if(MessageBox.Show(this,"Запустить собственное ядро HyperSearch на реальных заданиях PoolPay? До 15 минут, расход электричества, стоп 70°C, лимит до 110 Вт. Только проверенные решения могут быть отправлены; прибыль не гарантируется.","HyperSearch • реальная добыча (эксперимент)",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
  busy=true;using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(15));ownCancel=cancel;RefreshControls();
  string dir=Path.Combine(Root,"own-"+Guid.NewGuid().ToString("N"));
  try{
   foreach(var exe in new[]{"HyperSearchRootJob.exe","HyperSearchSearch.exe"})if(!File.Exists(Path.Combine(AppContext.BaseDirectory,exe)))throw new InvalidDataException("Компонент отсутствует.");
   var m=await GpuSafety.Read();
   if(m.Temp>60)throw new InvalidDataException("Охладите GPU до 60°C.");
   if(!GpuSafety.SafeLimit(m.Limit)){
    if(MessageBox.Show(this,"Установить безопасный лимит GPU до 110 Вт?","Лимит GPU",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
    await GpuSafety.ApplyLimit(m);m=await GpuSafety.Read();
   }
   if(m.Temp>60||!GpuSafety.SafeLimit(m.Limit))throw new InvalidDataException("Безопасный запуск невозможен.");
   cancel.Token.ThrowIfCancellationRequested();Directory.CreateDirectory(dir);job=CreateKillJob();stats.Reset(DateTime.UtcNow);started=DateTime.UtcNow;shares.Text="Принято: 0";rate.Text="Поиск";
   async Task<string> Native(string exe,string[] args,CancellationToken parent){
    using var deadline=CancellationTokenSource.CreateLinkedTokenSource(parent);deadline.CancelAfter(TimeSpan.FromSeconds(120));var ct=deadline.Token;
    var check=await GpuSafety.Read();if(check.Temp>=70||!GpuSafety.SafeLimit(check.Limit))throw new InvalidDataException("Защита GPU");
    var psi=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,exe)){WorkingDirectory=dir,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
    foreach(var a in args)psi.ArgumentList.Add(a);ct.ThrowIfCancellationRequested();
    using var child=Process.Start(psi)??throw new InvalidOperationException("Native launch");
    try{
     if(!AssignProcessToJobObject(job,child.Handle))throw new InvalidOperationException("Job protection");
     var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();
     while(!child.HasExited){
      ct.ThrowIfCancellationRequested();var g=await GpuSafety.Read();stats.Power(g.Draw,g.Temp,DateTime.UtcNow);ShowSessionStats();
      if(g.Temp>=70||!GpuSafety.SafeLimit(g.Limit))throw new InvalidDataException("Защита GPU");
      uptime.Text=(DateTime.UtcNow-started).ToString(@"hh\:mm\:ss");await Task.Delay(1000,ct);
     }
     ct.ThrowIfCancellationRequested();await stderr;if(child.ExitCode!=0)throw new InvalidDataException("Native validation failed");
     return await stdout;
    }finally{try{if(!child.HasExited)child.Kill(true);child.WaitForExit(3000);}catch{}}
   }
   var result=await OwnMiner.Run(address,dir,Native,s=>{state.Text=s;Append(s);},cancel.Token);
   shares.Text="Принято: "+result.Accepted;rate.Text="—";state.Text=result.Reason;
   string report=$"HyperSearch {Ver} PoolPay own engine\npaths={result.Paths}; submitted={result.Submitted}; accepted={result.Accepted}; rejected={result.Rejected}; paid=UNVERIFIED\n{result.Reason}\n{stats.Summary()}";
   Append(report);var folder=Path.Combine(Root,"benchmarks");Directory.CreateDirectory(folder);lastDiagnosticFile=Path.Combine(folder,"own-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+".log");File.WriteAllText(lastDiagnosticFile,report);Clipboard.SetText(report);
  }catch(Exception e){state.Text="HyperSearch • стоп";Append("Сеанс остановлен: "+e.GetType().Name);}
  finally{cancel.Cancel();if(job!=IntPtr.Zero){CloseHandle(job);job=IntPtr.Zero;}try{Directory.Delete(dir,true);}catch{}ownCancel=null;busy=false;RefreshControls();}
 }
 async Task CheckPoolPay(){
  if(busy||miner!=null){MessageBox.Show(this,"Сначала остановите майнер.");return;}
  if(!ValidAddress(wallet.Text.Trim())){MessageBox.Show(this,"Укажите публичный адрес Qubic.");return;}
  if(MessageBox.Show(this,"Отправить только публичный адрес пулу PoolPay по защищённому соединению для получения задания? Никакого майнинга, отправки решений, изменения пула или оплаты.","Проверка пула",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
  busy=true;RefreshControls();state.Text="PoolPay • проверка";
  try{
   var report=await PoolProbe.Run(wallet.Text.Trim());
   state.Text="PoolPay • ответ получен";
   Append(report);
   Clipboard.SetText(report);
   MessageBox.Show(this,"Ответ и задание получены. Диагностика скопирована: отправьте её в чат. Совместимость и выплаты ещё не подтверждены.","PoolPay");
  }catch(Exception e){
   state.Text="PoolPay • нет задания";
   // Do not display remote error strings, wallet or raw packets.
   var error=e is OperationCanceledException?"Истёк срок подключения":e is InvalidDataException?e.Message:"Ошибка защищённого соединения: "+e.GetType().Name;
   var report="POOL PROBE FAILED: "+error+"; submitted=0; accepted=0";
   Append(report);Clipboard.SetText(report);MessageBox.Show(this,report,"PoolPay");
  }finally{busy=false;RefreshControls();}
 }
 async Task CopyDiagnostics(){
  try{
   string? file=lastDiagnosticFile;
   if(file==null){var dir=Path.Combine(Root,"benchmarks");if(Directory.Exists(dir))file=Directory.EnumerateFiles(dir,"*.log").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();}
   string report=await WindowsDiagnostics.BuildReport(Path.Combine(Root,"jetski-v4.5","console"),file);
   var address=wallet.Text.Trim();if(address.Length>0)report=report.Replace(address,"[WALLET]",StringComparison.OrdinalIgnoreCase);
   report=Regex.Replace(report,@"(?<![A-Z])[A-Z]{60}(?![A-Z])","[WALLET]");
   report=Regex.Replace(report,@"eyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+","[TOKEN]");
   string profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);if(profile.Length>0)report=report.Replace(profile,"[PROFILE]",StringComparison.OrdinalIgnoreCase);
   Clipboard.SetText("HyperSearch "+Ver+Environment.NewLine+stats.Summary()+Environment.NewLine+report);
   MessageBox.Show(this,"Диагностика скопирована. Вставьте её в чат (Ctrl+V). Перед отправкой можете проверить текст.","Диагностика");
  }catch(Exception e){MessageBox.Show(this,e.Message,"Диагностика");}
 }
 async Task InstallEngine(bool confirmed=false){
  if(!confirmed&&MessageBox.Show("Скачать официальный QLI "+Tag+" с GitHub? QLI затем может загружать свои вычислительные модули. Не запускайте программу как администратор.","Установка движка",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
  busy=true;RefreshControls();state.Text="Загрузка QLI";string temp=Path.Combine(Root,"download-"+Guid.NewGuid().ToString("N"));
  try{
   Directory.CreateDirectory(temp); using var release=JsonDocument.Parse(await Http.GetStringAsync("https://api.github.com/repos/qubic-li/client/releases/tags/"+Tag));
   var assets=release.RootElement.GetProperty("assets").EnumerateArray().Where(a=>{var n=a.GetProperty("name").GetString()??"";return n.Contains("windows",StringComparison.OrdinalIgnoreCase)&&n.Contains("x64",StringComparison.OrdinalIgnoreCase)&&n.EndsWith(".zip",StringComparison.OrdinalIgnoreCase);}).ToList();
   if(assets.Count==0)throw new Exception("Windows ZIP не найден. Откройте официальный релиз QLI.");
   var asset=assets.Single(a=>a.GetProperty("name").GetString()=="qli-Client-3.14.1.0-Windows-x64.zip");string url=asset.GetProperty("browser_download_url").GetString()!;
   if(!url.StartsWith("https://github.com/qubic-li/client/releases/download/",StringComparison.Ordinal))throw new Exception("Неожиданный URL.");
   string zip=Path.Combine(temp,"engine.zip"),stage=Path.Combine(temp,"stage");
   using(var response=await Http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead)){response.EnsureSuccessStatusCode();await using var src=await response.Content.ReadAsStreamAsync();await using var dst=File.Create(zip);await src.CopyToAsync(dst);}
   if(asset.TryGetProperty("digest",out var dig)&&dig.ValueKind==JsonValueKind.String&&dig.GetString() is string expected&&expected.StartsWith("sha256:")){using var f=File.OpenRead(zip);if(!Convert.ToHexString(SHA256.HashData(f)).Equals(expected[7..],StringComparison.OrdinalIgnoreCase))throw new Exception("SHA-256 архива не совпал.");}
   using(var f=File.OpenRead(zip)){if(!Convert.ToHexString(SHA256.HashData(f)).Equals(ArchiveHash,StringComparison.OrdinalIgnoreCase))throw new Exception("Архив не соответствует закреплённому SHA-256.");}
   ZipFile.ExtractToDirectory(zip,stage);var exe=Directory.EnumerateFiles(stage,"qli-Client.exe",SearchOption.AllDirectories).Single();
   if(!VerifyEngine(exe))throw new Exception("SHA-256 qli-Client.exe не совпал с опубликованным.");
   if(Directory.Exists(Engine))Directory.Delete(Engine,true);Directory.CreateDirectory(Path.GetDirectoryName(Engine)!);Directory.Move(stage,Engine);Append("QLI установлен. SHA-256 исполняемого файла проверен.");state.Text="Готов к запуску";
  }catch(Exception e){Append("Установка: "+e.Message);state.Text="Ошибка установки";}finally{try{Directory.Delete(temp,true);}catch{}busy=false;RefreshControls();}
 }
 void Start(){
  if(miner!=null||busy)return;
  string addr=wallet.Text.Trim(), name=worker.Text.Trim();
  if(!ValidAddress(addr)||addr.All(c=>c=='A')){MessageBox.Show("Введите свой публичный Qubic ID: 60 заглавных латинских букв. Проверьте адрес в кошельке.");return;}
  if(!gpu.Checked&&!cpu.Checked){MessageBox.Show("Выберите GPU или CPU.");return;}
  if(!Regex.IsMatch(name,@"\A[A-Za-z0-9_-]{1,40}\z")){MessageBox.Show("Имя ПК: латинские буквы, цифры, дефис или подчёркивание.");return;}
  var exe=FindEngine();if(exe==null){MessageBox.Show("Сначала установите QLI.");return;}
  try{
   if(!VerifyEngine(exe))throw new Exception("Изменился SHA-256 QLI. Переустановите движок.");
   Save();string cwd=Path.GetDirectoryName(exe)!;
   var config=new {ClientSettings=new {poolAddress="wss://wps.qubic.li/ws",qubicAddress=addr,alias=name,pps=true,autoUpdate=false,displayDetailedHashrates=true,trainer=new {gpu=gpu.Checked,gpuVersion="CUDA",cpu=cpu.Checked,cpuVersion="AVX2",cpuThreads=(int)threads.Value}}};
   File.WriteAllText(Path.Combine(cwd,"appsettings.json"),JsonSerializer.Serialize(config,new JsonSerializerOptions{WriteIndented=true}));
   var psi=new ProcessStartInfo(exe){WorkingDirectory=cwd,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
   var p=new Process{StartInfo=psi};int token=++generation;
   p.OutputDataReceived+=(_,e)=>{if(e.Data!=null)OnLine(e.Data,token);};p.ErrorDataReceived+=(_,e)=>{if(e.Data!=null)OnLine(e.Data,token);};
   job=CreateKillJob();if(!p.Start())throw new Exception("QLI не запущен.");miner=p;
   if(!AssignProcessToJobObject(job,p.Handle))throw new Exception("Не удалось ограничить дочерние процессы. Майнинг отменён.");
   p.BeginOutputReadLine();p.BeginErrorReadLine();started=DateTime.UtcNow;lastRate=DateTime.MinValue;missedTelemetry=0;lastPositiveRate=started;warnedZero=false;BeginSession();rate.Text="—";shares.Text="—";state.Text="QLI запущен • ожидаем задания";RefreshControls();Append("QLI PPS: "+name);
  }catch(Exception e){Stop("Ошибка запуска");Append("Запуск: "+e.Message);}
 }
 void OnLine(string line,int token){if(closing||IsDisposed)return;try{BeginInvoke((Action)(()=>{if(token!=generation||miner==null)return;Append(line);WriteDiagnostic(line);
  stats.Observe(line,DateTime.UtcNow);
  var r=ParseRate(line);if(r!=null){rate.Text=r+" it/s";lastRate=DateTime.UtcNow;if(decimal.TryParse(r.Replace(',','.'),NumberStyles.Number,CultureInfo.InvariantCulture,out var parsed)&&parsed>0){lastPositiveRate=DateTime.UtcNow;warnedZero=false;}}
  var sh=ParseShares(line);if(sh!=null)shares.Text=sh;
  if(jetActive){state.Text=stats.Status(DateTime.UtcNow);average.Text=stats.Average is decimal avg?avg.ToString("0.#")+" it/s":"—";}
  else if(r!=null)state.Text="QLI • статус обновлён";
 }));}catch(InvalidOperationException){}}
 static string? ParseRate(string line){if(!line.Contains("SHARES:",StringComparison.OrdinalIgnoreCase))return null;var m=Regex.Match(line,@"\|\s*(?:\[[^\]\r\n]+\]\s*)?([0-9]+(?:[.,][0-9]+)?)\s*it/s\b",RegexOptions.IgnoreCase);return m.Success?m.Groups[1].Value:null;}
 static string? ParseShares(string line){var m=Regex.Match(line,@"SHARES:\s*(\d+/\d+\s*(?:\(R:\d+\))?)",RegexOptions.IgnoreCase);return m.Success?m.Groups[1].Value:null;}
 public static bool SelfTest()=>ValidAddress(new string('B',60))&&!ValidAddress(new string('b',55))&&ParseRate("E:175 | SHARES: 1/2 (R:0) | 123.4 it/s | 100 avg it/s")=="123.4"&&ParseShares("E:175 | SHARES: 1/2 (R:0) | 123 it/s")=="1/2 (R:0)"&&ParseRate("GPU #0: 80 it/s")==null&&ParseRate("E:241 | SHARES: 0/0 (R:0) | [CUDA] 0 it/s | 0 avg it/s")=="0"&&ParseRate("E:241 | SHARES: 1/2 (R:0) | [CUDA] 123.45 it/s | 100 avg it/s")=="123.45";
 void Stop(string reason){ownCancel?.Cancel();testDeadline=0;++generation;var p=miner;var wasResearch=researchActive;var ro=researchOut;var re=researchErr;miner=null;jetActive=false;researchActive=false;batchResearch=false;researchOut=researchErr=null;if(p!=null){WriteDiagnostic(reason);WriteDiagnostic(stats.Summary());Append(reason);Append(stats.Summary());}EndSession();
  if(p!=null){try{if(!p.HasExited)p.Kill(true);}catch{}}if(job!=IntPtr.Zero){CloseHandle(job);job=IntPtr.Zero;}if(p!=null){try{p.WaitForExit(3000);}catch{}p.Dispose();}
  if(wasResearch&&lastDiagnosticFile!=null&&!reason.StartsWith("CUDA • тест",StringComparison.Ordinal)){try{File.AppendAllText(lastDiagnosticFile,reason+Environment.NewLine+(ro?.IsCompletedSuccessfully==true?ro.Result:"Incomplete stdout")+Environment.NewLine+(re?.IsCompletedSuccessfully==true?re.Result:"Incomplete stderr")+Environment.NewLine+stats.Summary());}catch(Exception e){Append("Отчёт CUDA: "+e.Message);}}
  state.Text=reason;rate.Text="—";stats.BreakPower();RefreshControls();Profit();Save();}
 async Task Poll(){
  if(polling||closing)return;polling=true;
  try{
   if(miner!=null&&testDeadline!=0&&Environment.TickCount64>=testDeadline)Stop(researchActive?"CUDA • лимит времени":"Контрольный тест 15 мин завершён");
   if(miner!=null){if(miner.HasExited){if(researchActive)await FinishCudaTest(miner);else{int code=miner.ExitCode;Stop((jetActive?"JetSki":"QLI")+" завершился: "+code);}}else{uptime.Text=(DateTime.UtcNow-started).ToString(@"hh\:mm\:ss");if(!researchActive&&DateTime.UtcNow-lastRate>TimeSpan.FromSeconds(45))rate.Text="Нет свежих данных";if(jetActive)state.Text=stats.Status(DateTime.UtcNow);if(!researchActive&&!warnedZero&&DateTime.UtcNow-lastPositiveRate>TimeSpan.FromMinutes(3)){warnedZero=true;Append("Нет свежей положительной скорости за 3 минуты. Смотрите статус задания и журнал; это не доказывает остановку вычислений.");}}}
   try{
    var m=await GpuSafety.Read();if(closing)return;
    if(miner!=null&&gpu.Checked){stats.Power(m.Draw,m.Temp,DateTime.UtcNow);ShowSessionStats();}
    gpuWatts=m.Draw;telemetry.Text=m.Temp.ToString("0.#")+"° / "+m.Draw.ToString("0.#")+" W / "+m.Util+"%";missedTelemetry=0;
    if(miner!=null&&gpu.Checked){if(m.Temp>=(researchActive?70:75))Stop(researchActive?"Стоп CUDA: GPU ≥ 70°C":"Стоп: температура GPU ≥ 75°C");else if(!GpuSafety.SafeLimit(m.Limit))Stop("Стоп: потерян безопасный лимит мощности GPU");}
   }catch{if(closing)return;stats.BreakPower();gpuWatts=null;telemetry.Text="Недоступно";if(miner!=null&&gpu.Checked&&++missedTelemetry>=2)Stop("Стоп: мониторинг GPU недоступен");}
   Profit();SampleSession();_ = PollBalance();
  }catch(Exception e){Append("Мониторинг: "+e.Message);}finally{polling=false;}
 }
 async Task PollBalance(){
  if(balancePolling||closing)return;
  string addr=wallet.Text.Trim();if(addr!=lastGpu){lastGpu=addr;lastBalance=DateTime.MinValue;balance.Text="—";}
  if(!ValidAddress(addr)||DateTime.UtcNow-lastBalance<=TimeSpan.FromSeconds(60))return;
  balancePolling=true;lastBalance=DateTime.UtcNow;
  try{using var cancel=new CancellationTokenSource(10000);using var d=JsonDocument.Parse(await Http.GetStringAsync("https://rpc.qubic.org/v1/balances/"+addr,cancel.Token));var amount=d.RootElement.GetProperty("balance").GetProperty("balance");if(!closing&&addr==wallet.Text.Trim())balance.Text=amount.ToString();}
  catch{if(!closing&&addr==wallet.Text.Trim())balance.Text="Недоступно";}finally{balancePolling=false;}
 }
 void Profit(){net.Text=miner!=null&&!researchActive&&gross.Value>0&&gpuWatts.HasValue?(gross.Value-(gpuWatts.Value+extra.Value)*24m/1000m*tariff.Value).ToString("0.00")+" €":"Нет данных";}
 void ShowSessionStats(){energy.Text=stats.Kwh.ToString("0.000")+" / "+(stats.Kwh*tariff.Value).ToString("0.00")+" €";efficiency.Text=stats.Kwh>0&&stats.Accepted.HasValue?(stats.Accepted.Value/stats.Kwh).ToString("0"):"—";}
 void BeginSession(){
  stats.Reset(DateTime.UtcNow);average.Text="—";energy.Text="—";efficiency.Text="—";
  try{
   var dir=Path.Combine(Root,"benchmarks");Directory.CreateDirectory(dir);
   sessionFile=Path.Combine(dir,"baseline-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N")[..8]+".csv");
   File.WriteAllText(sessionFile,"utc,seconds,version,engine,mode,cpu_threads,reported_iterations_per_s,reported_shares,gpu_watts,engine_avg_it_s,gpu_kwh_sampled,max_gpu_temp_c,verifier_deferrals,watcher_errors\n");
   diagnosticFile=Path.ChangeExtension(sessionFile,".log");lastDiagnosticFile=diagnosticFile;File.WriteAllText(diagnosticFile,"HyperSearch "+Ver+" "+(jetActive?"JetSki v4.5 PPLNS":"QLI "+Tag)+Environment.NewLine);lastSample=DateTime.MinValue;Append("Локальный отчёт и журнал: "+Path.GetFileName(sessionFile));
  }catch(Exception e){sessionFile=null;Append("Отчёт: "+e.Message);}
 }
 static string CsvField(string v)=>"\""+v.Replace("\"","\"\"")+"\"";
 void SampleSession(){
  if(miner==null||sessionFile==null||DateTime.UtcNow-lastSample<TimeSpan.FromSeconds(4))return;
  lastSample=DateTime.UtcNow;
  string r=lastRate!=DateTime.MinValue&&DateTime.UtcNow-lastRate<=TimeSpan.FromSeconds(45)?rate.Text.Replace(" it/s","").Replace(',','.'):"";
  try{var row=new[]{lastSample.ToString("O"),(lastSample-started).TotalSeconds.ToString("F1",CultureInfo.InvariantCulture),Ver,jetActive?"JetSki-v4.5-PPLNS":Tag,gpu.Checked?(cpu.Checked?"gpu+cpu":"gpu"):"cpu",cpu.Checked?threads.Value.ToString(CultureInfo.InvariantCulture):"0",r,shares.Text=="—"?"":shares.Text,gpuWatts?.ToString(CultureInfo.InvariantCulture)??"",stats.Average?.ToString(CultureInfo.InvariantCulture)??"",stats.Kwh.ToString(CultureInfo.InvariantCulture),stats.MaxTemp?.ToString(CultureInfo.InvariantCulture)??"",stats.Deferrals.ToString(CultureInfo.InvariantCulture),stats.WatcherErrors.ToString(CultureInfo.InvariantCulture)};File.AppendAllText(sessionFile,string.Join(",",row.Select(CsvField))+Environment.NewLine);}
  catch(Exception e){Append("Запись отчёта: "+e.Message);sessionFile=null;}
 }
 void WriteDiagnostic(string line){if(diagnosticFile==null)return;try{if(new FileInfo(diagnosticFile).Length>8*1024*1024)return;var addr=wallet.Text.Trim();if(addr.Length>0)line=line.Replace(addr,"[WALLET]",StringComparison.Ordinal);File.AppendAllText(diagnosticFile,line+Environment.NewLine);}catch{diagnosticFile=null;}}
 void EndSession(){if(sessionFile!=null){Append("Отчёт сохранён: "+sessionFile);sessionFile=null;}diagnosticFile=null;}
 static async Task<string> ReadProcess(string exe,string args){using var p=new Process{StartInfo=new ProcessStartInfo(exe,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true}};p.Start();var output=p.StandardOutput.ReadToEndAsync();var err=p.StandardError.ReadToEndAsync();using var cts=new CancellationTokenSource(4000);try{await p.WaitForExitAsync(cts.Token);}catch{try{p.Kill(true);}catch{}throw;}await err;if(p.ExitCode!=0)throw new Exception("Command failed");return await output;}
 [StructLayout(LayoutKind.Sequential)] struct BasicLimits{public long a,b;public uint flags;public UIntPtr c,d;public uint e;public UIntPtr f;public uint g,h;}
 [StructLayout(LayoutKind.Sequential)] struct IoCounters{public ulong a,b,c,d,e,f;}
 [StructLayout(LayoutKind.Sequential)] struct ExtendedLimits{public BasicLimits basic;public IoCounters io;public UIntPtr a,b,c,d;}
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr CreateJobObject(IntPtr attr,string? name);
 [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetInformationJobObject(IntPtr j,int cls,ref ExtendedLimits info,uint size);
 [DllImport("kernel32.dll",SetLastError=true)] static extern bool AssignProcessToJobObject(IntPtr j,IntPtr p);
 [DllImport("kernel32.dll",SetLastError=true)] static extern bool CloseHandle(IntPtr h);
 static IntPtr CreateKillJob(){var j=CreateJobObject(IntPtr.Zero,null);if(j==IntPtr.Zero)throw new Exception("Job object error");var i=new ExtendedLimits();i.basic.flags=0x2000;if(!SetInformationJobObject(j,9,ref i,(uint)Marshal.SizeOf<ExtendedLimits>())){CloseHandle(j);throw new Exception("Job limit error");}return j;}
}