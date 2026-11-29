using System.Diagnostics;
using System.Drawing;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Forms;

// CMFD official standalone miner requires WSL2. Its Linux descendants are not
// controlled by the Windows lifetime job: do not auto-launch or claim STOP controls it.
internal sealed class CmfdSetup : Form
{
    internal const string PoolPage="https://pool.ariabrain.com/cmfd.html";
    internal const string DefaultAddress="a969bee4fc4c9cfb1383d6bf87a04613298ac587a7ecd3bb85ea539c73d8f0eb";
    internal const string WalletPage="https://wallet.commonfoundry.ai/";
    internal const string ReleasePage="https://github.com/Common-Foundry-1/CommonFoundry-Binaries/releases/tag/v1.0.21";
    internal const string GuidePage="https://github.com/Common-Foundry-1/CommonFoundry/blob/main/packaging/mainnet/USER-GUIDE.md";
    internal const string VerifyPage="https://github.com/Common-Foundry-1/CommonFoundry/blob/main/docs/mainnet-release-verification.md";
    internal const string ExplorerPage="https://explorer.commonfoundry.ai/";
    internal const string PoolCandidate="cmfd+tls://159.69.194.46:29445?pin=9dfb51083f287726117f689f87bc7a878792efcca58ca8b6f6e7c05ac5d152e9";
    internal const string ZipHash="5ee5bb06089975f4351438f7450e32da8d7d6de946d4d71a3363152d8f1b2c30";
    const long ZipSize=140002173;
    readonly TextBox address=new(){Width=650,MaxLength=64,Text=DefaultAddress,PlaceholderText="64 hex — публичный адрес из официального кошелька"};
    readonly TextBox pool=new(){Width=650,MaxLength=200,PlaceholderText="cmfd+tls://IP:PORT?pin=... из актуальной страницы пула"};
    readonly TextBox worker=new(){Width=230,MaxLength=32,Text="PC-CMFD"};
    readonly Label status=new(){AutoSize=true,MaximumSize=new Size(650,0),ForeColor=Color.LightGreen};
    internal static bool ValidAddress(string a)=>Regex.IsMatch(a,@"\A[0-9a-fA-F]{64}\z");
    internal static bool ValidPool(string p){
        if(!Regex.IsMatch(p,@"\Acmfd\+tls://(?:[0-9]{1,3}(?:\.[0-9]{1,3}){3}|\[[0-9A-Fa-f:]+\]):[0-9]{1,5}\?pin=[0-9a-fA-F]{64}\z"))return false;
        return Uri.TryCreate(p,UriKind.Absolute,out var u)&&u.Port>=1&&u.Port<=65535&&IPAddress.TryParse(u.Host.Trim('[',']'),out _);
    }
    internal static bool SelfTest()=>ValidAddress(DefaultAddress)&&ValidAddress(new string('a',64))&&!ValidAddress("trai1")&&ValidPool(PoolCandidate)&&!ValidPool("cmfd+tls://example.com:123?pin="+new string('a',64))&&!ValidPool("cmfd+tls://999.0.0.1:123?pin="+new string('a',64))&&!ValidPool(PoolCandidate+"&other=x");
    void Link(string url){try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch(Exception e){status.Text=e.Message;}}
    Button Btn(string text,Action action){var b=new Button{Text=text,AutoSize=true,Padding=new Padding(5)};b.Click+=(_,_)=>action();return b;}
    Label L(string s)=>new(){Text=s,AutoSize=true,ForeColor=Color.Gainsboro,MaximumSize=new Size(650,0),Margin=new Padding(3,10,3,3)};
    void Copy(string s){try{Clipboard.SetText(s);status.Text="Скопировано. Вставь и проверь в официальном майнере.";}catch{status.Text="Скопируй вручную." ;}}
    async Task VerifyArchive(Button button){
        using var picker=new OpenFileDialog{Filter="ZIP (*.zip)|*.zip",CheckFileExists=true,Multiselect=false,Title="Выбери официальный архив CMFD v1.0.21"};
        if(picker.ShowDialog(this)!=DialogResult.OK)return;
        button.Enabled=false;
        try{
            status.Text="Проверка SHA-256...";
            await using var f=new FileStream(picker.FileName,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(f.Length!=ZipSize){status.Text="Размер не совпал. Не запускай этот архив.";return;}
            var h=Convert.ToHexString(await SHA256.HashDataAsync(f)).ToLowerInvariant();
            status.Text=h==ZipHash?"SHA-256 совпал с опубликованным релизом. Отдельно проверь подпись по официальной инструкции; архив не запускается автоматически.":"Хеш не совпал. Не запускай архив.";
        }catch(Exception e){status.Text="Проверка не удалась: "+e.Message;}
        finally{if(!IsDisposed)button.Enabled=true;}
    }
    internal CmfdSetup(){
        Text="HyperSearch • Common Foundry (CMFD)";Size=new Size(790,780);MinimumSize=new Size(720,550);BackColor=Color.FromArgb(21,27,34);ForeColor=Color.White;Font=new Font("Segoe UI",10);
        var flow=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(12)};
        flow.Controls.Add(new Label{Text="CMFD / ForgeMatrix",AutoSize=true,Font=new Font("Segoe UI",19,FontStyle.Bold),ForeColor=Color.LightSkyBlue});
        flow.Controls.Add(L("Mainnet работает с 03.10.2026. Официальный пул закрыт; сторонний AriaPool публикует подключение, фактическое начисление ещё не проверено. В Windows требуется WSL2 Ubuntu-22.04, NVIDIA с 8+ ГБ VRAM и около 6,4 ГБ модельных данных."));
        flow.Controls.Add(Btn("Создать / открыть официальный кошелёк",()=>Link(WalletPage)));
        flow.Controls.Add(L("1. Получатель выплат CMFD — адрес владельца HyperSearch заполнен. Можно заменить своим. Все выплаты получает владелец указанного адреса."));flow.Controls.Add(address);
        flow.Controls.Add(Btn("Копировать адрес",()=>{if(ValidAddress(address.Text.Trim()))Copy(address.Text.Trim());else status.Text="Нужен 64-символьный hex-адрес. Проверь формат в официальном кошельке.";}));
        flow.Controls.Add(L("2. Пул — точный IP, порт и TLS pin с актуальной страницы пула"));
        flow.Controls.Add(Btn("Открыть AriaPool / проверить статус и выплаты",()=>Link(PoolPage)));
        flow.Controls.Add(pool);
        flow.Controls.Add(Btn("Копировать адрес пула",()=>{if(ValidPool(pool.Text.Trim()))Copy(pool.Text.Trim());else status.Text="Нужен полный числовой URL с 64-символьным pin.";}));
        flow.Controls.Add(L("3. Имя воркера (в BAT можно заполнить WORKER_NAME)"));flow.Controls.Add(worker);
        flow.Controls.Add(Btn("Копировать воркер",()=>{if(Regex.IsMatch(worker.Text.Trim(),@"\A[A-Za-z0-9._-]{1,32}\z"))Copy(worker.Text.Trim());else status.Text="Проверь имя воркера.";}));
        flow.Controls.Add(L("4. Официальный релиз v1.0.21: Windows ZIP ~140 МБ. Проверь подпись и SHA-256, распакуй целиком. Подготовь WSL2 отдельно. Не запускай одновременно с другими майнерами."));
        flow.Controls.Add(Btn("Релиз майнера (Windows ZIP, подписи)",()=>Link(ReleasePage)));
        var verify=new Button{Text="Проверить скачанный ZIP (SHA-256)",AutoSize=true};verify.Click+=async(_,_)=>await VerifyArchive(verify);flow.Controls.Add(verify);
        flow.Controls.Add(Btn("Как проверить подпись",()=>Link(VerifyPage)));
        flow.Controls.Add(Btn("Официальная инструкция установки и WSL2",()=>Link(GuidePage)));
        flow.Controls.Add(L("5. Запуск: вручную открой START-MINER.bat из проверенного архива и вставь свои настройки. Остановка: Ctrl+C в консоли официального майнера и проверка завершения GPU-работы в WSL. HyperSearch не управляет внешним процессом и не обеспечивает его температурную защиту. Не оставляй без присмотра."));
        flow.Controls.Add(Btn("Статистика и баланс на блокчейне",()=>Link(ExplorerPage)));
        flow.Controls.Add(L("Хешрейт в FW/s, температура и мощность — в консоли официального майнера. Баланс и выплаты — у выбранного пула/эксплорера. Встроенная телеметрия CMFD пока недоступна."));
        flow.Controls.Add(status);Controls.Add(flow);
    }
}
