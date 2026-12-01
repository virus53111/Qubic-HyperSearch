using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

// The official Docker stack is external; do not auto-start it or claim Windows STOP controls it.
internal sealed class QuipSetup : Form
{
    internal const string PointsPage="https://account.quip.network/points";
    const string QuestPage="https://quest.quip.network/";
    const string ReleasePage="https://gitlab.com/quip.network/quip-node-manager/-/releases/v0.4.2";
    const string GuidePage="https://developers.quip.network/docs/nodes/run-a-node-testnet";
    const string ExplorerPage="https://explorer.aglais.quip.network/";
    const string DockerPage="https://docs.docker.com/desktop/setup/install/windows-install/";
    readonly TextBox address=new(){Width=640,MaxLength=42,PlaceholderText="0x... публичный parent EVM wallet из Quip"};
    readonly TextBox nodeName=new(){Width=640,ReadOnly=true};
    readonly Label status=new(){AutoSize=true,MaximumSize=new Size(650,0),ForeColor=Color.LightGreen};
    internal static string NameFor(string a)=>Regex.IsMatch(a,@"\A0x[0-9a-fA-F]{40}\z")&&!Regex.IsMatch(a,@"\A0x0{40}\z")?"HyperSearch-"+a:"";
    internal static bool SelfTest(){var a="0x"+new string('a',40);var n=NameFor(a);return n.EndsWith(a,StringComparison.Ordinal)&&Encoding.UTF8.GetByteCount(n)<=64&&NameFor("0x"+new string('0',40))==""&&NameFor("wrong")=="";}
    void Link(string url){try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch(Exception e){status.Text=e.Message;}}
    Button Btn(string t,Action a){var b=new Button{Text=t,AutoSize=true,Padding=new Padding(5)};b.Click+=(_,_)=>a();return b;}
    Label L(string t)=>new(){Text=t,AutoSize=true,ForeColor=Color.Gainsboro,MaximumSize=new Size(650,0),Margin=new Padding(3,10,3,3)};
    internal QuipSetup(){
        Text="HyperSearch • QUIP / Quip Points";Size=new Size(790,780);MinimumSize=new Size(720,550);BackColor=Color.FromArgb(21,27,34);ForeColor=Color.White;Font=new Font("Segoe UI",10);
        var flow=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(12)};
        flow.Controls.Add(new Label{Text="QUIP • Aglais Testnet / QP",AutoSize=true,Font=new Font("Segoe UI",19,FontStyle.Bold),ForeColor=Color.LightSkyBlue});
        flow.Controls.Add(L("0,5 QP за участие в qblock + 20 QP за победу. AGLS — тестовые монеты без стоимости; QP — баллы для будущего распределения QUIP, курс конвертации неизвестен. Не покупай тестовые токены."));
        flow.Controls.Add(Btn("1. Открыть официальный кабинет Quip Points",()=>Link(PointsPage)));
        flow.Controls.Add(L("Подключи свой EVM-кошелёк (parent wallet), привяжи X через Quest и выполни Follow @quipnetwork. Вход через X сам по себе не связывает аккаунт с баллами. Введи тот же публичный адрес здесь; seed-фразы и ключи не нужны."));
        flow.Controls.Add(Btn("2. Привязка X / Follow",()=>Link(QuestPage)));flow.Controls.Add(address);
        flow.Controls.Add(L("3. Имя ноды (Node name, максимум 64 байта), вставь в Settings официального клиента:"));flow.Controls.Add(nodeName);
        address.TextChanged+=(_,_)=>{nodeName.Text=NameFor(address.Text.Trim());status.Text=nodeName.Text.Length>0?"Имя ноды готово.":"Нужен корректный публичный адрес 0x." ;};
        flow.Controls.Add(Btn("Копировать имя ноды",()=>{if(nodeName.Text.Length==0){status.Text="Сначала укажи parent wallet.";return;}try{Clipboard.SetText(nodeName.Text);status.Text="Имя ноды скопировано."; }catch{status.Text="Скопируй вручную.";}}));
        flow.Controls.Add(L("4. Windows: установи Docker Desktop с WSL2. Официальный Quip Node Manager v0.4.2 (20.11.2026) — Windows x86_64 EXE, издатель HADAMARD GATE INCORPORATED. Проверь Valid Authenticode и SHA256SUMS + подпись из релиза; не отключай защиту Windows."));
        flow.Controls.Add(Btn("Docker Desktop / WSL2 — инструкция",()=>Link(DockerPage)));
        flow.Controls.Add(Btn("Официальный Node Manager v0.4.2 / подписи",()=>Link(ReleasePage)));
        flow.Controls.Add(Btn("Официальная инструкция ноды",()=>Link(GuidePage)));
        flow.Controls.Add(L("5. В официальном клиенте выбери Docker и Aglais Testnet, вставь имя ноды, пройди Pre-flight, включая доступность порта (обычно 20049) и свободное место для полной синхронизации. Для RTX 3060 начни с низкой загрузки GPU; CPU сначала 2 потока (без датчика не выше 50%). Не включай оба режима одновременно до проверки. Не меняй сетевую защиту без понимания требований. После синхронизации нажми Start в официальном клиенте."));
        flow.Controls.Add(L("ВАЖНО: кнопка СТОП HyperSearch НЕ останавливает внешний Docker/WSL2. В официальном Node Manager нажми Stop и убедись, что контейнеры остановлены и GPU разгружена. Не оставляй без присмотра; температурная защита HyperSearch на QUIP пока не распространяется. Другие майнеры останови перед запуском."));
        flow.Controls.Add(Btn("Проверить сеть Aglais",()=>Link(ExplorerPage)));flow.Controls.Add(Btn("Мои реальные QP / история начислений",()=>Link(PointsPage)));
        flow.Controls.Add(L("Баллы подтверждаются только в официальном кабинете после привязки кошелька. Синхронизация и зарегистрированная нода не доказывают начисление QP. Автоматический сбор баллов HyperSearch пока не реализован."));flow.Controls.Add(status);Controls.Add(flow);
    }
}
