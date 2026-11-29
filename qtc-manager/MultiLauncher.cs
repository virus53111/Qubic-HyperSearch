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
    int SelectedCoin=>Math.Max(0,coinChoice.SelectedIndex);
    string SelectedAddress()=>SelectedCoin switch{0=>wallet.Text.Trim(),1=>cpayWallet.Text.Trim(),2=>traiWallet.Text.Trim(),_=>""};
    Control BuildCoinSelector()
    {
        var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=true,AutoScroll=true,BackColor=PanelColor,Padding=new Padding(8)};
        coinChoice.Font=new Font("Segoe UI",12,FontStyle.Bold);coinChoice.BackColor=PanelColor;coinChoice.ForeColor=Ink;
        coinChoice.Items.AddRange(new object[]{"Quantus · QTC","Cryptix · CPAY","Tenrai · TRAI","Common Foundry · CMFD"});
        panel.Controls.Add(Info("Что майним?"));panel.Controls.Add(coinChoice);panel.Controls.Add(coinHelp);BuildTraiMode(panel);
        coinChoice.SelectedIndexChanged+=(_,_)=>RefreshCoinControls();coinChoice.SelectedIndex=0;
        return panel;
    }
    void RefreshCoinControls()
    {
        start.Text=SelectedCoin==3?"НАСТРОЙКА CMFD":"ПУСК "+(SelectedCoin==2?(traiMode.SelectedIndex==2?"TRAI HYBRID":"TRAI"):SelectedCoin==1?"CPAY":"QTC");
        coinHelp.Text=SelectedCoin switch{0=>"QTC · встроенный CUDA",1=>"CPAY · встроенный CUDA",3=>"CMFD · внешний официальный майнер / WSL2",_=>"TRAI · "+(traiMode.SelectedIndex switch{2=>"HYBRID (2 панели)",1=>"GPU WebGPU",_=>"CPU WASM"})};
        traiMode.Visible=SelectedCoin==2;pool.Text="Статистика "+(SelectedCoin==0?"QTC":SelectedCoin==1?"CPAY":SelectedCoin==3?"CMFD":"TRAI");
    }
    bool ValidSelectedAddress(string address)=>SelectedCoin switch{0=>Program.ValidAddress(address),1=>CryptixEngine.ValidAddress(address),_=>Regex.IsMatch(address,@"\Atra[i]1[ac-hj-np-z02-9]{20,170}\z")};
    async Task StartSelectedMining()
    {
        if(busy||miner!=null){MessageBox.Show(this,"Сначала нажми СТОП.");return;}
        if(SelectedCoin==3){using var setup=new CmfdSetup();setup.ShowDialog(this);return;}
        if(!ValidSelectedAddress(SelectedAddress())){MessageBox.Show(this,"Проверь публичный адрес на вкладке Кошельки или Настройки.");return;}
        if(SelectedCoin==0){await StartMining();return;}
        if(SelectedCoin==1){await StartCryptix(cpayWallet.Text.Trim());return;}
        await StartTraiEmbedded(traiWallet.Text.Trim());
    }
    void OpenSelectedBrowser()
    {
        if(busy||miner!=null){MessageBox.Show(this,"Сначала нажми СТОП.");return;}
        if(SelectedCoin==3){using var setup=new CmfdSetup();setup.ShowDialog(this);return;}
        var address=SelectedAddress();
        if(!ValidSelectedAddress(address)){MessageBox.Show(this,"Проверь публичный адрес.");return;}
        if(MessageBox.Show(this,"Получатель всех выплат: "+address+"\nОткрыть внешний майнер? Вставь и проверь адрес, затем нажми Start. Остановка производится в той же вкладке; HyperSearch не управляет внешним майнером. Подтверди разрешение владельца устройства и остановку других майнеров.","Браузерный майнинг",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        try{Clipboard.SetText(address);}catch{MessageBox.Show(this,"Скопируй адрес вручную из настроек.");}
        Open(SelectedCoin switch{0=>Program.Browser,1=>"https://browserminer.cryptix-network.org/",_=>"https://miner.tenrai-technologies.org/"});
    }
    void OpenSelectedPool()
    {
        Open(SelectedCoin switch{0=>"https://quantusminer.com/network?address="+Uri.EscapeDataString(wallet.Text.Trim()),1=>"https://pool.cryptix-network.org/miner",3=>CmfdSetup.PoolPage,_=>"https://pool.tenrai-technologies.org/"});
    }
    void BuildMultiMining(TabPage page)
    {
        var flow=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(8)};
        flow.Controls.Add(Info("Выбор монеты и ПУСК — в верхней панели. Здесь только адреса."));
        flow.Controls.Add(Info("QTC — адрес в Настройках."));flow.Controls.Add(Info("CPAY — получатель выплат"));flow.Controls.Add(cpayWallet);
        flow.Controls.Add(Info("TRAI — получатель выплат"));flow.Controls.Add(traiWallet);
        var copy=new Button{Text="Копировать адрес выбранной монеты"};ThemeButton(copy);copy.Click+=(_,_)=>{try{if(SelectedCoin==3){using var setup=new CmfdSetup();setup.ShowDialog(this);return;}Clipboard.SetText(SelectedAddress());MessageBox.Show(this,"Адрес скопирован.");}catch{MessageBox.Show(this,"Скопируй адрес вручную.");}};
        var calc=new Button{Text="Калькулятор доходности"};ThemeButton(calc);calc.Click+=(_,_)=>Open("https://qubic-hypersearch.hatchable.site/multi.html#calculator");
        var cmfd=new Button{Text="CMFD — кошелёк и настройка",AutoSize=true};ThemeButton(cmfd);cmfd.Click+=(_,_)=>{if(busy||miner!=null){MessageBox.Show(this,"Сначала нажми СТОП.");return;}using var setup=new CmfdSetup();setup.ShowDialog(this);};
        flow.Controls.Add(copy);flow.Controls.Add(calc);flow.Controls.Add(cmfd);page.Controls.Add(flow);
    }
}
