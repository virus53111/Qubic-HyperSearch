using System.Globalization;
using System.Net.Http;
using System.Text.Json;
internal static class MarketModel{
    internal static HttpClient Client(){var h=new HttpClient{Timeout=TimeSpan.FromSeconds(10)};h.DefaultRequestHeaders.UserAgent.ParseAdd("PearlMiningManager/0.1.6");h.DefaultRequestHeaders.Accept.ParseAdd("application/json");return h;}
    internal static decimal Euro(JsonElement tick,JsonElement fx,DateTimeOffset now){
        var usd=EarningsModel.Read(tick,"price");var time=FleetModel.Text(tick,"time");
        // Coinbase returns RFC3339 timestamps with up to 9 fractional digits.
        if(!DateTimeOffset.TryParse(time,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var stamp)||now-stamp>TimeSpan.FromMinutes(30)||stamp-now>TimeSpan.FromMinutes(5)||usd is null||usd<=0||usd>1000000)throw new FormatException("Цена PEARL устарела");
        var data=fx.GetProperty("data");if(FleetModel.Text(data,"currency")!="USD")throw new FormatException("Валюта");
        var rate=EarningsModel.Read(data.GetProperty("rates"),"EUR");
        if(rate is null||rate<=0||rate>10)throw new FormatException("Курс EUR");
        return usd.Value*rate.Value;
    }
    internal static List<FleetModel.Candle> CoinbaseCandles(JsonElement rows,DateTimeOffset now){
        if(rows.ValueKind!=JsonValueKind.Array||rows.GetArrayLength()>300)throw new FormatException("Свечи");
        var output=new List<FleetModel.Candle>();
        long from=now.AddHours(-24).ToUnixTimeSeconds(),to=now.ToUnixTimeSeconds();
        foreach(var x in rows.EnumerateArray()){
            if(x.ValueKind!=JsonValueKind.Array||x.GetArrayLength()!=6||!x[0].TryGetInt64(out long t)||!x[1].TryGetDecimal(out var l)||!x[2].TryGetDecimal(out var h)||!x[3].TryGetDecimal(out var o)||!x[4].TryGetDecimal(out var c)||l<=0||h>1000000||h<Math.Max(o,c)||l>Math.Min(o,c))throw new FormatException("OHLC Coinbase");
            if(t>=from&&t<=to)output.Add(new(t*1000,o,h,l,c));
        }
        return output.OrderBy(x=>x.Time).GroupBy(x=>x.Time).Select(g=>g.First()).ToList();
    }
    internal static bool SelfTest(){
        using var a=JsonDocument.Parse("""{"price":"1.6764","time":"2026-11-29T05:56:16.930497Z"}""");
        using var b=JsonDocument.Parse("""{"data":{"currency":"USD","rates":{"EUR":"0.9140205"}}}""");
        var now=DateTimeOffset.Parse("2026-11-29T06:00:00Z");
        if(Euro(a.RootElement,b.RootElement,now)!=1.6764m*.9140205m)return false;
        using var c=JsonDocument.Parse("""[[1795931100,1.6764,1.68,1.68,1.6764,64.61],[1795930200,1.68,1.6864,1.6864,1.6828,231.14]]""");
        var candles=CoinbaseCandles(c.RootElement,DateTimeOffset.FromUnixTimeSeconds(1795932000));
        return candles.Count==2&&candles[0].Open==1.6864m&&candles[1].Close==1.6764m;
    }
}