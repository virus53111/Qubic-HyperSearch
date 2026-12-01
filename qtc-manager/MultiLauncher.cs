using System.Drawing;
using System.Windows.Forms;
using System.Text.RegularExpressions;

// Single native selector routes to the existing protected local engines.
// TRAI uses a visible isolated WebView2 window; not a native CUDA engine.
internal sealed partial class Manager
{
    readonly ComboBox coinChoice=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=225};
    readonly Label coinHelp=new(){AutoSize=true,ForeColor=Muted,MaximumSize=new Size(650,0)};
    readonly TextBox cpayWallet=new(){Width=620,MaxLength=108,Text=Program.DefaultCpayWallet,BackColor=PanelColor,ForeColor=Ink};
    readonly TextBox traiWallet=new(){Width=620,MaxLength=180,Text=Program.DefaultTraiWallet,BackColor=PanelColor,ForeColor=Ink};
    readonly TextBox dlrWallet=new(){Width=620,MaxLength=128,Text=DalerEngine.DefaultPaymentUri,BackColor=PanelColor,ForeColor=Ink};
    readonly TextBox boundWallet=new(){Width=620,MaxLength=180,BackColor=PanelColor,ForeColor=Ink};
    readonly TextBox quWallet=new(){Width=620,MaxLength=42,Text="0x8877FF0784883340B3D126c10fF175BDa947c1DC",BackColor=PanelColor,ForeColor=Ink};
    readonly NumericUpDown quIntensity=new(){Minimum=30,Maximum=90,Value=80,Width=80};
    readonly TextBox xmzWallet=new(){Width=620,MaxLength=180,BackColor=PanelColor,ForeColor=Ink};
    readonly NumericUpDown dlrGpuLimit=new(){Minimum=60,Maximum=170,Value=150,Width=80};
    readonly Button dlrApplyPower=new(){Text="Применить лимит GPU (Вт)",AutoSize=true};
    readonly NumericUpDown dlrCpuCap=new(){Minimum=1,Maximum=100,Value=50,Width=80};
    readonly Label dlrDetails=new(){AutoSize=true,ForeColor=Ink,MaximumSize=new Size(650,0),Text="DLR: статистика недоступна"};
    int SelectedCoin=>Math.Max(0,coinChoice.SelectedIndex);
    string SelectedAddress()=>SelectedCoin switch{0=>wallet.Text.Trim(),1=>cpayWallet.Text.Trim(),2=>traiWallet.Text.Trim(),4=>dlrWallet.Text.Trim(),5=>boundWallet.Text.Trim(),6=>xmzWallet.Text.Trim(),7=>quWallet.Text.Trim(),_=>""};
    Control BuildCoinSelector()
    {
        var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=true,AutoScroll=true,BackColor=PanelColor,Padding=new Padding(8)};
        coinChoice.Font=new Font("Segoe UI",12,FontStyle.Bold);coinChoice.BackColor=PanelColor;coinChoice.ForeColor=Ink;
        coinChoice.Items.AddRange(new object[]{"Quantus · QTC","Cryptix · CPAY","Tenrai · TRAI","Common Foundry · CMFD","Daler · DLR","BOUND · BND","Monzero · XMZ","Quinvium · QU","Quip Network · QP (Testnet)"});
        panel.Controls.Add(Info("Что майним?"));panel.Controls.Add(coinChoice);panel.Controls.Add(coinHelp);BuildTraiMode(panel);
        coinChoice.SelectedIndexChanged+=(_,_)=>{RefreshCoinControls();if(SelectedCoin==4)_=RefreshDalerMarket();};coinChoice.SelectedIndex=0;
        return panel;
    }
    void RefreshCoinControls()
    {
        start.Text=SelectedCoin==8?"НАСТРОЙКА QUIP":SelectedCoin==7?"ПУСК QU":SelectedCoin>=5?"НЕ ДОСТУПНО":SelectedCoin==4?"ПУСК DLR":SelectedCoin==3?"НАСТРОЙКА CMFD":"ПУСК "+(SelectedCoin==2?(traiMode.SelectedIndex==2?"TRAI HYBRID":"TRAI"):SelectedCoin==1?"CPAY":"QTC");
        coinHelp.Text=SelectedCoin switch{0=>"QTC · встроенный CUDA",1=>"CPAY · встроенный CUDA",3=>"CMFD · внешний официальный майнер / WSL2",4=>"DLR · CUDA / Pool · RTX 3060: SMOOTH · нагрузка CUDA 30–75%, без отключения процесса при регулировке · СТОП 82 °C; CPU/HYBRID/SOLO пока недоступны",5=>"BOUND · CPU/SOLO — интеграция не завершена",6=>"XMZ · RandomX — интеграция не завершена",8=>"QUIP · баллы QP / Aglais Testnet · внешний Node Manager, Docker/WSL2; не торговые монеты",7=>"QU · Ethash / Pool · интенсивность 80% по умолчанию, до 90% для RTX 3060, СТОП 78 °C",_=>"TRAI · "+(traiMode.SelectedIndex switch{2=>"HYBRID (2 панели)",1=>"GPU WebGPU",_=>"CPU WASM"})};
        traiMode.Visible=SelectedCoin==2;pool.Text="Статистика "+(SelectedCoin switch{0=>"QTC",1=>"CPAY",2=>"TRAI",3=>"CMFD",4=>"DLR",5=>"BOUND",7=>"QU",8=>"QP",_=>"XMZ"});start.Enabled=!busy&&miner==null&&!dalerCooling&&(SelectedCoin<5||SelectedCoin==7||SelectedCoin==8);browser.Enabled=!busy&&miner==null&&!dalerCooling&&SelectedCoin<4;
    }
    bool ValidSelectedAddress(string address)=>SelectedCoin switch{0=>Program.ValidAddress(address),1=>CryptixEngine.ValidAddress(address),4=>DalerEngine.ValidAddress(address),5 or 6=>false,7=>QuinviumEngine.ValidAddress(address),_=>Regex.IsMatch(address,@"\Atra[i]1[ac-hj-np-z02-9]{20,170}\z")};
    async Task StartSelectedMining()
    {
        if(busy||miner!=null||dalerCooling){MessageBox.Show(this,"Сначала нажми СТОП.");return;}
        if(SelectedCoin==3){using var setup=new CmfdSetup();setup.ShowDialog(this);return;}
        if(SelectedCoin==8){using var setup=new QuipSetup();setup.ShowDialog(this);return;}
        if(SelectedCoin==7){await StartQu(quWallet.Text.Trim());return;}
        if(SelectedCoin>=5){MessageBox.Show(this,"Запуск заблокирован: кошелёк и защищённый адаптер ещё не проверены.");return;}
        if(SelectedCoin==4){await StartDaler(dlrWallet.Text.Trim());return;}
        if(!ValidSelectedAddress(SelectedAddress())){MessageBox.Show(this,"Проверь публичный адрес на вкладке Кошельки или Настройки.");return;}
        if(SelectedCoin==0){await StartMining();return;}
        if(SelectedCoin==1){await StartCryptix(cpayWallet.Text.Trim());return;}
        await StartTraiEmbedded(traiWallet.Text.Trim());
    }
    void OpenSelectedBrowser()
    {
        if(busy||miner!=null||dalerCooling){MessageBox.Show(this,"Сначала нажми СТОП.");return;}
        if(SelectedCoin==3){using var setup=new CmfdSetup();setup.ShowDialog(this);return;}
        if(SelectedCoin>=4)return;
        var address=SelectedAddress();
        if(!ValidSelectedAddress(address)){MessageBox.Show(this,"Проверь публичный адрес.");return;}
        if(MessageBox.Show(this,"Получатель всех выплат: "+address+"\nОткрыть внешний майнер? Вставь и проверь адрес, затем нажми Start. Остановка производится в той же вкладке; HyperSearch не управляет внешним майнером. Подтверди разрешение владельца устройства и остановку других майнеров.","Браузерный майнинг",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        try{Clipboard.SetText(address);}catch{MessageBox.Show(this,"Скопируй адрес вручную из настроек.");}
        Open(SelectedCoin switch{0=>Program.Browser,1=>"https://browserminer.cryptix-network.org/",_=>"https://miner.tenrai-technologies.org/"});
    }
    void OpenSelectedPool()
    {
        Open(SelectedCoin switch{0=>"https://quantusminer.com/network?address="+Uri.EscapeDataString(wallet.Text.Trim()),1=>"https://pool.cryptix-network.org/miner",3=>CmfdSetup.PoolPage,4=>DalerEngine.PoolPage,5=>"https://explorer.bound.sarl/",6=>"https://pool.monzero.org/",7=>"https://explorer.quinvium.com/pools",8=>QuipSetup.PointsPage,_=>"https://pool.tenrai-technologies.org/"});
    }
    void BuildMultiMining(TabPage page)
    {
        var flow=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(8)};
        flow.Controls.Add(Info("Выбор монеты и ПУСК — в верхней панели. Здесь только адреса."));
        flow.Controls.Add(Info("QTC — адрес в Настройках."));flow.Controls.Add(Info("CPAY — получатель выплат"));flow.Controls.Add(cpayWallet);
        flow.Controls.Add(Info("TRAI — получатель выплат"));flow.Controls.Add(traiWallet);
        flow.Controls.Add(Info("DLR — публичный адрес или ting:pay URI (production 15d6549c)"));flow.Controls.Add(dlrWallet);
        flow.Controls.Add(Info("DLR — необязательная настройка GPU (RTX 3060: 60–170 Вт; другие GPU: 60–110 Вт). SMOOTH: плавное регулирование вычислительной нагрузки прямо в CUDA-ядре, без изменения лимита драйвера. При опасном нагреве возможна пауза. СТОП отменяет возобновление."));flow.Controls.Add(dlrGpuLimit);ThemeButton(dlrApplyPower);dlrApplyPower.Click+=async(_,_)=>await ApplyDalerPower();flow.Controls.Add(dlrApplyPower);
        flow.Controls.Add(Info("DLR — максимальная нагрузка CPU процесса, % (без датчика не выше 50%)"));flow.Controls.Add(dlrCpuCap);flow.Controls.Add(dlrDetails);
        flow.Controls.Add(Info("BOUND — публичный адрес (запуск пока заблокирован)"));flow.Controls.Add(boundWallet);
        flow.Controls.Add(Info("XMZ — публичный адрес (запуск пока заблокирован)"));flow.Controls.Add(xmzWallet);
        flow.Controls.Add(Info("QU — публичный адрес 0x (MetaMask, Mainnet 52401)"));flow.Controls.Add(quWallet);flow.Controls.Add(Info("QU — интенсивность GPU 30–90% (81–90% только RTX 3060); 80% по умолчанию. При нагреве снизь нагрузку."));flow.Controls.Add(quIntensity);
        foreach(var resource in new[]{("QU: кошелёк","https://quinvium.com/wallets/"),("QU: пул","https://explorer.quinvium.com/pools"),("Ting: кошелёк","https://wallet.ting-project.com/"),("DLR: пул",DalerEngine.PoolPage),("DLR: исходный код майнера","https://github.com/gacanga/crypto-connection-miner"),("BOUND: нода и майнер","https://github.com/Sonic-Bound/Bound/releases"),("XMZ: официальный сайт","https://monzero.org/"),("XMZ: пул","https://pool.monzero.org/")}){var b=new Button{Text=resource.Item1,AutoSize=true};ThemeButton(b);b.Click+=(_,_)=>Open(resource.Item2);flow.Controls.Add(b);}
        var copy=new Button{Text="Копировать адрес выбранной монеты"};ThemeButton(copy);copy.Click+=(_,_)=>{try{if(SelectedCoin==3){using var setup=new CmfdSetup();setup.ShowDialog(this);return;}if(string.IsNullOrWhiteSpace(SelectedAddress())){MessageBox.Show(this,"Адрес не задан.");return;}Clipboard.SetText(SelectedAddress());MessageBox.Show(this,"Адрес скопирован.");}catch{MessageBox.Show(this,"Скопируй адрес вручную.");}};
        var calc=new Button{Text="Калькулятор доходности"};ThemeButton(calc);calc.Click+=(_,_)=>Open("https://qubic-hypersearch.hatchable.site/multi.html#calculator");
        var cmfd=new Button{Text="CMFD — кошелёк и настройка",AutoSize=true};ThemeButton(cmfd);cmfd.Click+=(_,_)=>{if(busy||miner!=null||dalerCooling){MessageBox.Show(this,"Сначала нажми СТОП.");return;}using var setup=new CmfdSetup();setup.ShowDialog(this);};
        var quip=new Button{Text="QUIP — настройка ноды и баллы",AutoSize=true};ThemeButton(quip);quip.Click+=(_,_)=>{if(busy||miner!=null||dalerCooling){MessageBox.Show(this,"Сначала нажми СТОП.");return;}using var setup=new QuipSetup();setup.ShowDialog(this);};
        flow.Controls.Add(copy);flow.Controls.Add(calc);flow.Controls.Add(cmfd);flow.Controls.Add(quip);page.Controls.Add(flow);
    }
}
