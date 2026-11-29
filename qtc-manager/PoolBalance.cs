using System.Text.Json;
using System.Globalization;
internal static class PoolBalance
{
    internal record Worker(string Name,string Client,decimal Rate,long Shares,DateTimeOffset Seen);
    internal record Snapshot(string Address,decimal Pending,decimal Flight,decimal Paid,long Shares,int WorkerCount,int PayoutCount,List<Worker> Workers,DateTimeOffset Observed);
    internal const decimal Minimum=0.01m;
    static decimal Amount(JsonElement e,string key){
        var v=e.GetProperty(key);
        decimal a=v.ValueKind==JsonValueKind.String?decimal.Parse(v.GetString()!,NumberStyles.None,CultureInfo.InvariantCulture):v.GetDecimal();
        if(a<0||decimal.Truncate(a)!=a||a>21_000_000_000_000_000_000m)throw new FormatException("Invalid balance");
        return a/1_000_000_000_000m;
    }
    static long Count(JsonElement e,string key){long n=e.GetProperty(key).GetInt64();if(n<0)throw new FormatException("Invalid count");return n;}
    internal static Snapshot Parse(string json,string address,DateTimeOffset now){
        using var doc=JsonDocument.Parse(json);var e=doc.RootElement;
        if(e.GetProperty("address").GetString()!=address)throw new FormatException("Address mismatch");
        var ws=e.GetProperty("workers");var ps=e.GetProperty("payouts");var workers=new List<Worker>();
        foreach(var w in ws.EnumerateArray().Take(200)){
            var rate=w.GetProperty("hashrate").GetDecimal();if(rate<0||rate>1e24m)throw new FormatException("Invalid rate");
            workers.Add(new(w.GetProperty("name").GetString()??"",w.TryGetProperty("client",out var cl)&&cl.ValueKind==JsonValueKind.String?cl.GetString()??"":"",rate/1_000_000m,Count(w,"shares_total"),DateTimeOffset.FromUnixTimeSeconds(Count(w,"last_seen"))));
        }
        return new(address,Amount(e,"pending_balance"),Amount(e,"in_flight"),Amount(e,"paid"),Count(e,"total_shares"),ws.GetArrayLength(),ps.GetArrayLength(),workers,now);
    }
    internal static bool SelfTest(){
        var address=Program.DefaultWallet;var now=DateTimeOffset.UtcNow;
        string data="{\"address\":\""+address+"\",\"pending_balance\":5000000000,\"in_flight\":0,\"paid\":\"10000000000\",\"total_shares\":1,\"workers\":[{\"name\":\"web\",\"client\":\"quantus-pool-web/0.3\",\"hashrate\":2070000,\"shares_total\":1,\"last_seen\":1795940328}],\"payouts\":[]}";
        var s=Parse(data,address,now);
        if(s.Pending!=0.005m||s.Paid!=0.01m||s.Workers[0].Rate!=2.07m||s.Shares!=1)return false;
        try{Parse(data,"other",now);return false;}catch(FormatException){}
        try{Parse(data.Replace("5000000000","-1"),address,now);return false;}catch(FormatException){}
        return true;
    }
}