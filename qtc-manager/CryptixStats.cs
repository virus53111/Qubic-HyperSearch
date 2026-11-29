using System.Text.Json;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Drawing;
using System.Windows.Forms;

// CPAY official legacy PPLNS API; observed real accepted shares and credited pool balance 2026-11-29.
// Pending shares are weighted work, not an integer accepted share counter. Amounts already in CPAY.
internal static class CryptixStats
{
    internal record Shares(long Accepted,long Rejected,long Pending);
    internal static Shares? ParseShares(string line){
        var m=Regex.Match(line,@"Shares:\s*(?:(?:Accepted|Stale|Low difficulty|Duplicate): \d+ )*Pending: (\d+)\b");
        if(!m.Success||!long.TryParse(m.Groups[1].Value,out var pending))return null;
        long Count(string key){var v=Regex.Match(m.Value,Regex.Escape(key)+@": (\d+)");return v.Success?long.Parse(v.Groups[1].Value,CultureInfo.InvariantCulture):0;}
        try{return new(Count("Accepted"),checked(Count("Stale")+Count("Low difficulty")+Count("Duplicate")),pending);}catch{return null;}
    }
    internal record Balance(decimal Pending,decimal Paid,decimal TodayPaid,long ConfirmedBlocks,decimal Rate,DateTimeOffset Observed);
    internal static Balance ParseBalance(string json,DateTimeOffset now){
        using var d=JsonDocument.Parse(json);var e=d.RootElement;
        decimal Num(JsonElement el,string k){var v=el.GetProperty(k).GetDecimal();if(v<0||v>1e24m)throw new FormatException(k);return v;}
        var p=e.GetProperty("performance");var t=p.GetProperty("created").GetDateTimeOffset();
        decimal rate=0;foreach(var w in p.GetProperty("workers").EnumerateObject())rate+=Num(w.Value,"hashrate");
        if(t>now.AddMinutes(1)||now-t>TimeSpan.FromMinutes(10))throw new FormatException("Устаревший снимок");
        return new(Num(e,"pendingBalance"),Num(e,"totalPaid"),Num(e,"todayPaid"),e.GetProperty("totalConfirmedBlocks").GetInt64(),rate,t);
    }
    internal record Market(decimal NetworkRate,decimal Reward,decimal Eur,decimal Volume,DateTimeOffset Observed);
    internal static Market ParseMarket(string pool,string quote,DateTimeOffset now){
        using var a=JsonDocument.Parse(pool);using var b=JsonDocument.Parse(quote);
        var p=a.RootElement.GetProperty("pools").EnumerateArray().First(x=>x.GetProperty("id").GetString()=="cryptix_group"&&x.GetProperty("coin").GetProperty("symbol").GetString()=="CPAY");
        var net=p.GetProperty("networkStats");var q=b.RootElement;
        if(net.GetProperty("networkType").GetString()!="cryptix-mainnet"||q.GetProperty("id").GetString()!="cpay-cryptix-network"||q.GetProperty("symbol").GetString()!="CPAY")throw new FormatException("Coin mismatch");
        var nt=net.GetProperty("lastNetworkBlockTime").GetDateTimeOffset();var qt=q.GetProperty("last_updated").GetDateTimeOffset();
        var eur=q.GetProperty("quotes").GetProperty("EUR");decimal rate=net.GetProperty("networkHashrate").GetDecimal(),reward=p.GetProperty("blockReward").GetDecimal(),price=eur.GetProperty("price").GetDecimal(),volume=eur.GetProperty("volume_24h").GetDecimal();
        if(rate<=0||rate>1e24m||reward<=0||reward>1e9m||price<=0||price>1e6m||volume<0||nt>now.AddMinutes(1)||qt>now.AddMinutes(1)||now-nt>TimeSpan.FromMinutes(5)||now-qt>TimeSpan.FromMinutes(15))throw new FormatException("Нет свежего рынка CPAY");
        return new(rate,reward,price,volume,nt<qt?nt:qt);
    }
    internal static bool SelfTest(){
        var s=ParseShares("INFO cryptix_miner::client::stratum] Shares: Accepted: 2 Pending: 0");
        var r=ParseShares("Shares: Accepted: 10 Stale: 1 Low difficulty: 2 Duplicate: 3 Pending: 4");
        return s==new Shares(2,0,0)&&r==new Shares(10,6,4)&&ParseShares("Shares: Pending: 0")==new Shares(0,0,0)&&ParseShares("Share accepted")==null;
    }
}
internal sealed partial class Manager
{
    CryptixStats.Shares? cpayShares;
    CryptixStats.Market? cpayMarket;
    bool cpayMarketBusy,cpayBalanceBusy;
    readonly Label cpayBalanceText=new(){AutoSize=true,ForeColor=Ink,Font=new Font("Segoe UI",13),MaximumSize=new Size(850,0)};
    void BuildCpayBalance(TabPage page){
        var flow=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(12)};
        flow.Controls.Add(Info("Cryptix PPLNS • фактический баланс пула, не баланс блокчейна"));flow.Controls.Add(cpayBalanceText);
        var refresh=new Button{Text="Обновить CPAY"};ThemeButton(refresh);refresh.Click+=async(_,_)=>await RefreshCpayBalance();flow.Controls.Add(refresh);
        var payments=new Button{Text="Выплаты в официальном пуле"};ThemeButton(payments);payments.Click+=(_,_)=>{try{Clipboard.SetText(cpayWallet.Text.Trim());}catch{}Open("https://pool.cryptix-network.org/miner");};flow.Controls.Add(payments);
        page.Controls.Add(flow);cpayBalanceText.Text="Загрузка…";cpayWallet.TextChanged+=(_,_)=>cpayBalanceText.Text="Адрес изменён. Обнови данные.";
        balanceTimer.Tick+=async(_,_)=>await RefreshCpayBalance();
    }
    async Task RefreshCpayBalance(){
        if(cpayBalanceBusy||IsDisposed)return;var addr=cpayWallet.Text.Trim();if(!CryptixEngine.ValidAddress(addr)){cpayBalanceText.Text="Некорректный адрес CPAY";cpayPayout.Unknown("Некорректный адрес","Стандарт 25 CPAY · цикл 30 мин");return;}cpayBalanceBusy=true;
        try{using var http=ForecastModel.NewClient();var json=await http.GetStringAsync("https://s2.cryptix-network.org/api/pools/cryptix_group/miners/"+Uri.EscapeDataString(addr));var v=CryptixStats.ParseBalance(json,DateTimeOffset.UtcNow);
            if(!IsDisposed&&cpayWallet.Text.Trim()==addr){cpayPayout.ShowAmount(v.Pending,25m,v.Paid,"Стандарт 25 CPAY · цикл 30 мин; порог адреса не проверен");cpayBalanceText.Text=$"Накоплено: {v.Pending:0.########} CPAY\nВыплачено всего: {v.Paid:0.########} CPAY\nВыплачено сегодня: {v.TodayPaid:0.########} CPAY\nХешрейт пула: {v.Rate/1000000m:0.00} MH/s\nПодтверждённые блоки по API: {v.ConfirmedBlocks}\nОбновлено: {v.Observed.ToLocalTime():HH:mm:ss}";}
        }catch{if(!IsDisposed&&cpayWallet.Text.Trim()==addr){cpayBalanceText.Text="Пул не вернул свежие данные. Баланс неизвестен, не ноль.";cpayPayout.Unknown("Баланс неизвестен","Стандарт 25 CPAY · цикл 30 мин");}}finally{cpayBalanceBusy=false;}
    }
    async Task RefreshCpayMarket(){
        if(cpayMarketBusy||IsDisposed)return;cpayMarketBusy=true;
        try{using var http=ForecastModel.NewClient();var pool=http.GetStringAsync("https://s2.cryptix-network.org/api/pools");var quoteTask=http.GetStringAsync("https://api.coinpaprika.com/v1/tickers/cpay-cryptix-network?quotes=EUR");await Task.WhenAll(pool,quoteTask);cpayMarket=CryptixStats.ParseMarket(await pool,await quoteTask,DateTimeOffset.UtcNow);}
        catch{cpayMarket=null;}finally{cpayMarketBusy=false;if(!IsDisposed)RenderEstimate();}
    }
    void RenderCpayEstimate(){
        bool live=miner!=null&&rateNow.HasValue&&DateTime.UtcNow-rateAt<TimeSpan.FromSeconds(30);
        if(!live)SetMetric(0,"—");
        SetMetric(3,live&&wattsNow>0?(rateNow!.Value/wattsNow!.Value).ToString("0.00"):"—");
        SetMetric(6,miner!=null?(DateTime.UtcNow-sessionAt).ToString(@"d\.hh\:mm\:ss"):"—");
        var q=cpayMarket;decimal? coins=null,gross=null;
        if(live&&q!=null&&DateTimeOffset.UtcNow-q.Observed<TimeSpan.FromMinutes(5)&&rateNow!.Value*1000000m<=q.NetworkRate){
            var rate=rateNow.Value*1000000m;coins=q.Reward*86400m*rate/(q.NetworkRate+rate);gross=coins*q.Eur;
        }
        decimal? cost=pcWatts.Value>0&&tariff.Value>0?ForecastModel.Cost(pcWatts.Value,tariff.Value):null;
        string F(decimal? n,string f="0.000")=>n?.ToString(f)??"—";
        SetMetric(7,gross.HasValue?F(gross)+" €":"—");
        estimate.Text="CPAY • прогноз на 24 часа, не начисление\n\nДобыча: "+F(coins,"0.0000")+" CPAY/сутки\nВаловой доход: "+F(gross)+" €/сутки\nЭлектричество всего ПК: "+F(cost)+" €/сутки\nПосле света и комиссии пула 1%: "+F(gross*0.99m-cost)+" €/сутки\nЗа 30 дней: "+F((gross*0.99m-cost)*30)+" €\n\nВведите мощность всего ПК и тариф. Другие комиссии, удача и изменение рынка не учтены.";
        source.Text=q!=null?"Cryptix legacy pool + CoinPaprika, 1 блок/с. Курс: "+q.Eur.ToString("0.#########")+" €; оборот: "+q.Volume.ToString("0.00")+" € / 24ч. "+(q.Volume<10000?"Низкая ликвидность.":"")+" Обновление "+q.Observed.ToLocalTime().ToString("HH:mm:ss"):"Рынок CPAY недоступен. Прогноз не подставляется.";
    }
}