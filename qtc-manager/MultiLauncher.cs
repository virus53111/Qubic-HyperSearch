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
        var cpayWallet=new TextBox{Width=620,MaxLength=108,PlaceholderText="Публичный адрес CPAY (cryptix:…)",BackColor=PanelColor,ForeColor=Ink};
        var cpayStart=new Button{Text="ПУСК CPAY CUDA (эксперимент)"};
        var cpayGuide=new Button{Text="Создать CPAY-кошелёк ↗"};
        var cpayPool=new Button{Text="Статистика CPAY ↗"};
        foreach(var b in new[]{cpayStart,cpayGuide,cpayPool})ThemeButton(b);
        cpayGuide.Click+=(_,_)=>Open("https://www.cryptix-network.org/use-cryptix-cpay");
        cpayPool.Click+=(_,_)=>Open("https://pool.cryptix-network.org/miner");
        foreach(var b in new[]{browserLaunch,nativeLaunch,calculator})ThemeButton(b);
        var consent=new CheckBox{AutoSize=true,MaximumSize=new Size(650,0),Text="Моё оборудование или есть разрешение владельца. Другие майнеры остановлены. Я проверю адрес, комиссии и нагрузку.",ForeColor=Ink};
        MiningChoice Choice()=>MiningChoices[Math.Max(0,choices.SelectedIndex)];
        void RefreshChoice(){details.Text=Choice().Info+"\nДля запуска необходимо самостоятельно настроить кошелёк на выбранном ресурсе. Нативный TRAI пока внешний; CPAY CUDA экспериментальный.";consent.Checked=false;}
        void Launch(bool native)
        {
            if(busy||miner!=null){MessageBox.Show(this,"Сначала останови текущий майнер.","Multi Mining");return;}
            if(!consent.Checked){MessageBox.Show(this,"Подтверди разрешение и условия запуска.","Multi Mining");return;}
            Open(native?Choice().NativeUrl:Choice().BrowserUrl);
            consent.Checked=false;
        }
        choices.SelectedIndexChanged+=(_,_)=>RefreshChoice();
        browserLaunch.Click+=(_,_)=>Launch(false);
        nativeLaunch.Click+=(_,_)=>Launch(true);
        calculator.Click+=(_,_)=>Open("https://qubic-hypersearch.hatchable.site/multi.html");
        cpayStart.Click+=async(_,_)=>{if(choices.SelectedIndex!=2){MessageBox.Show(this,"Выбери Cryptix CPAY в списке.");return;}if(!consent.Checked){MessageBox.Show(this,"Подтверди разрешение и условия запуска.");return;}consent.Checked=false;await StartCryptix(cpayWallet.Text.Trim());};
        choices.SelectedIndex=0;
        flow.Controls.AddRange(new Control[]{headline,Info("Выбери сеть и способ работы"),choices,details,consent,browserLaunch,nativeLaunch,calculator,Info("Встроенный CPAY (одна NVIDIA, экспериментальная версия)"),cpayWallet,cpayGuide,cpayStart,cpayPool,Info("QTC-пуск и GPU-защита остаются на основной панели. Обновление — прежний проверяемый установщик.")});
        page.Controls.Add(flow);
    }
}
