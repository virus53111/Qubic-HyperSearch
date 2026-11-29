using System.Drawing;
using System.Windows.Forms;

// Reviewed, fixed launch destinations. No arbitrary commands, downloads, or remote mining.
// Quantus remains the only integrated native engine; other native clients open official instructions.
internal sealed partial class Manager
{
    internal record MiningChoice(string Name,string BrowserUrl,string NativeUrl,string Info);
    internal static readonly MiningChoice[] MiningChoices={
        new("Quantus Pool · QTC","https://quantusminer.com/mine.html","https://quantusminer.com/native","QTC: existing verified CUDA engine available from the main toolbar."),
        new("MineQuantus / Quanpool · QTC","https://minequantus.com/","https://www.quantus.com/","Separate pool and browser engine; native pool compatibility needs testing."),
        new("Cryptix · CPAY","https://browserminer.cryptix-network.org/","https://www.cryptix-network.org/downloads","CPAY: экспериментальный встроенный CUDA-клиент для одной NVIDIA; другие устройства — внешний клиент."),
        new("Tenrai · TRAI","https://miner.tenrai-technologies.org/","https://docs.tenrai-technologies.org/use/mining/start-mining/","Separate TRAI wallet, external CUDA/OpenCL/CPU client.")
    };
    void BuildMultiMining(TabPage page)
    {
        var flow=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(8)};
        var headline=new Label{AutoSize=true,Font=new Font("Segoe UI",18,FontStyle.Bold),ForeColor=Accent,Text="MULTI MINING / LAB"};
        var choices=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=420,BackColor=PanelColor,ForeColor=Ink};
        foreach(var c in MiningChoices)choices.Items.Add(c.Name);
        var details=new Label{AutoSize=true,MaximumSize=new Size(650,0),ForeColor=Muted,Margin=new Padding(5,12,5,12)};
        var browserLaunch=new Button{Text="Открыть браузерный майнер ↗"};
        var nativeLaunch=new Button{Text="Официальный нативный клиент ↗"};
        var calculator=new Button{Text="Рейтинг и калькулятор HyperSearch ↗"};
        var cpayWallet=new TextBox{Width=620,MaxLength=108,Text=Program.DefaultCpayWallet,PlaceholderText="Публичный адрес CPAY (cryptix:…)",BackColor=PanelColor,ForeColor=Ink};
        var cpayStart=new Button{Text="ПУСК CPAY CUDA (эксперимент)"};
        var traiWallet=new TextBox{Width=620,MaxLength=180,Text=Program.DefaultTraiWallet,PlaceholderText="Публичный адрес TRAI (trai1…)",BackColor=PanelColor,ForeColor=Ink};
        var copyAddress=new Button{Text="Копировать адрес выбранной монеты"};
        ThemeButton(copyAddress);
        var cpayGuide=new Button{Text="Создать CPAY-кошелёк ↗"};
        var cpayPool=new Button{Text="Статистика CPAY ↗"};
        foreach(var b in new[]{cpayStart,cpayGuide,cpayPool})ThemeButton(b);
        cpayGuide.Click+=(_,_)=>Open("https://www.cryptix-network.org/use-cryptix-cpay");
        cpayPool.Click+=(_,_)=>Open("https://pool.cryptix-network.org/miner");
        foreach(var b in new[]{browserLaunch,nativeLaunch,calculator})ThemeButton(b);
        var consent=new CheckBox{AutoSize=true,MaximumSize=new Size(650,0),Text="Моё оборудование или есть разрешение владельца. Другие майнеры остановлены. Я проверю адрес, комиссии и нагрузку.",ForeColor=Ink};
        MiningChoice Choice()=>MiningChoices[Math.Max(0,choices.SelectedIndex)];
        string SelectedAddress()=>choices.SelectedIndex switch{0 or 1=>wallet.Text.Trim(),2=>cpayWallet.Text.Trim(),3=>traiWallet.Text.Trim(),_=>""};
        void RefreshChoice(){details.Text=Choice().Info+"\nПолучатель: "+(string.IsNullOrEmpty(SelectedAddress())?"Адрес ещё не добавлен":SelectedAddress())+"\nПроверь получателя. Внешний майнер требует вставить адрес вручную. Нативный TRAI пока внешний; CPAY CUDA экспериментальный.";consent.Checked=false;}
        copyAddress.Click+=(_,_)=>{var addr=SelectedAddress();if(addr.Length==0){MessageBox.Show(this,"Адрес ещё не добавлен.");return;}try{Clipboard.SetText(addr);MessageBox.Show(this,"Адрес скопирован.");}catch{MessageBox.Show(this,"Скопируй видимый адрес вручную.");}};
        cpayWallet.TextChanged+=(_,_)=>RefreshChoice();
        traiWallet.TextChanged+=(_,_)=>RefreshChoice();
        wallet.TextChanged+=(_,_)=>RefreshChoice();
        void Launch(bool native)
        {
            if(busy||miner!=null){MessageBox.Show(this,"Сначала останови текущий майнер.","Multi Mining");return;}
            if(!consent.Checked){MessageBox.Show(this,"Подтверди разрешение и условия запуска.","Multi Mining");return;}
            if(choices.SelectedIndex==1){MessageBox.Show(this,"MineQuantus сейчас недоступен.");return;}
            var address=SelectedAddress();
            if(address.Length==0){MessageBox.Show(this,"Адрес этой монеты пока не добавлен.");return;}
            if((choices.SelectedIndex==0&&!Program.ValidAddress(address))||(choices.SelectedIndex==2&&!CryptixEngine.ValidAddress(address))||(choices.SelectedIndex==3&&!System.Text.RegularExpressions.Regex.IsMatch(address,@"\Atra[i]1[ac-hj-np-z02-9]{20,170}\z"))){MessageBox.Show(this,"Проверь публичный адрес.");return;}
            if(MessageBox.Show(this,"Получатель всех выплат: "+address+"\nОткрыть внешний майнер? Вставь и проверь этот адрес перед Start.","Получатель выплат",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            try{Clipboard.SetText(address);}catch{}
            Open(native?Choice().NativeUrl:Choice().BrowserUrl);
            consent.Checked=false;
        }
        choices.SelectedIndexChanged+=(_,_)=>RefreshChoice();
        browserLaunch.Click+=(_,_)=>Launch(false);
        nativeLaunch.Click+=(_,_)=>Launch(true);
        calculator.Click+=(_,_)=>Open("https://qubic-hypersearch.hatchable.site/multi.html");
        cpayStart.Click+=async(_,_)=>{if(choices.SelectedIndex!=2){MessageBox.Show(this,"Выбери Cryptix CPAY в списке.");return;}if(!consent.Checked){MessageBox.Show(this,"Подтверди разрешение и условия запуска.");return;}consent.Checked=false;await StartCryptix(cpayWallet.Text.Trim());};
        choices.SelectedIndex=0;
        flow.Controls.AddRange(new Control[]{headline,Info("Выбери сеть и способ работы"),choices,details,copyAddress,consent,browserLaunch,nativeLaunch,calculator,Info("Встроенный CPAY (одна NVIDIA, экспериментальная версия)"),cpayWallet,cpayGuide,cpayStart,cpayPool,Info("Публичный адрес Tenrai TRAI (внешний майнер)"),traiWallet,Info("QTC-пуск и GPU-защита остаются на основной панели. Обновление — прежний проверяемый установщик.")});
        page.Controls.Add(flow);
    }
}
