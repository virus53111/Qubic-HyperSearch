using System.Text.Json;
using System.Net.Http;
internal static class ForecastModel
{
    internal record Network(decimal Hashrate, decimal Reward, decimal Seconds, DateTimeOffset Observed);
    internal record Quote(decimal Eur,DateTimeOffset Observed);
    internal static decimal? Read(JsonElement e,string key)
    {
        if(e.ValueKind!=JsonValueKind.Object||!e.TryGetProperty(key,out var v)||v.ValueKind!=JsonValueKind.Number||!v.TryGetDecimal(out var n))return null;
        return n;
    }
    static DateTimeOffset? Timestamp(JsonElement e,string key)
    {
        var t=Read(e,key);if(t==null||t<0||t>4102444800m)return null;
        return DateTimeOffset.FromUnixTimeSeconds((long)t.Value);
    }
    static bool Fresh(DateTimeOffset t,DateTimeOffset now,int seconds)=>t<=now.AddSeconds(60)&&t>=now.AddSeconds(-seconds);
    internal static bool FreshNetwork(Network n)=>Fresh(n.Observed,DateTimeOffset.UtcNow,180);
    internal static bool FreshQuote(Quote q)=>Fresh(q.Observed,DateTimeOffset.UtcNow,900);
    internal static Network? ParseNetwork(string json,DateTimeOffset now)
    {
        using var d=JsonDocument.Parse(json);var e=d.RootElement;
        if(Read(e,"schema")!=1||!e.TryGetProperty("windows",out var windows)||!windows.TryGetProperty("1h",out var w))return null;
        var t=Timestamp(e,"updated_at");var h=Read(w,"hashrate");var r=Read(e,"reward");var s=Read(w,"avg_block_time");
        if(t==null||!Fresh(t.Value,now,180)||h==null||h<1e6m||h>1e24m||r==null||r<=0||r>1e6m||s==null||s<0.1m||s>86400m)return null;
        return new(h.Value,r.Value,s.Value,t.Value);
    }
    internal static Quote? ParseQuote(string json,DateTimeOffset now)
    {
        using var d=JsonDocument.Parse(json);
        if(!d.RootElement.TryGetProperty("quantus",out var e))return null;
        var t=Timestamp(e,"last_updated_at");var p=Read(e,"eur");
        return t!=null&&Fresh(t.Value,now,900)&&p>0&&p<1e7m?new(p.Value,t.Value):null;
    }
    internal static decimal Daily(decimal mh,Network n)
    {
        if(mh<0||n.Hashrate<=0||n.Reward<=0||n.Seconds<=0||mh*1_000_000m>n.Hashrate)throw new ArgumentOutOfRangeException();
        return mh*1_000_000m/n.Hashrate*86400m/n.Seconds*n.Reward;
    }
    internal static decimal Cost(decimal watts,decimal tariff)=>watts/1000m*24m*tariff;
    internal static HttpClient NewClient(){var h=new HttpClient{Timeout=TimeSpan.FromSeconds(10)};h.DefaultRequestHeaders.UserAgent.ParseAdd("HyperSearchQuantus/"+Program.Version);return h;}
    internal static bool SelfTest()
    {
        var now=DateTimeOffset.FromUnixTimeSeconds(1800000000);
        const string data="{\"schema\":1,\"updated_at\":1800000000,\"reward\":0.3,\"windows\":{\"1h\":{\"hashrate\":21500000000000,\"avg_block_time\":15}}}";
        var n=ParseNetwork(data,now);
        if(n==null||ParseNetwork(data,now.AddSeconds(181))!=null||ParseNetwork(data.Replace("0.3","0"),now)!=null)return false;
        if(Math.Abs(Daily(110,n)-0.008840930232558m)>0.00000001m||Cost(100,0.2m)!=0.48m)return false;
        const string q="{\"quantus\":{\"eur\":25.01,\"last_updated_at\":1800000000}}";
        return ParseQuote(q,now)?.Eur==25.01m&&ParseQuote(q,now.AddSeconds(901))==null;
    }
}
