using System.Text.Json;
using System.Globalization;
internal static class EarningsModel{
    internal sealed record Network(decimal Hashrate,decimal Reward,decimal Seconds,decimal Fee);
    internal static decimal? Read(JsonElement j,string field){
        if(j.ValueKind!=JsonValueKind.Object||!j.TryGetProperty(field,out var v))return null;
        if(v.ValueKind==JsonValueKind.Number&&v.TryGetDecimal(out var n))return n;
        if(v.ValueKind==JsonValueKind.String&&decimal.TryParse(v.GetString(),NumberStyles.Float,CultureInfo.InvariantCulture,out n))return n;
        return null;
    }
    internal static Network? ParseNetwork(JsonElement j){
        if(j.ValueKind!=JsonValueKind.Object||!j.TryGetProperty("ticker",out var ticker)||ticker.ValueKind!=JsonValueKind.String||ticker.GetString()!="prl")return null;
        if(!j.TryGetProperty("fee_type",out var feeType)||feeType.ValueKind!=JsonValueKind.String||feeType.GetString()!="PPS+")return null;
        var h=Read(j,"net_hashrate");var r=Read(j,"block_reward");var s=Read(j,"block_time");var f=Read(j,"fee");
        if(!h.HasValue||!r.HasValue||!s.HasValue||!f.HasValue||h.Value<1e12m||h.Value>1e25m||r.Value<=0||r.Value>10000000m||s.Value<1||s.Value>86400||f.Value<0||f.Value>=1)return null;
        return new(h.Value,r.Value,s.Value,f.Value);
    }
    internal static decimal? Daily(decimal localTh,Network n){
        if(localTh<0||localTh>1000000||n.Hashrate<=0||n.Reward<=0||n.Seconds<=0||n.Fee<0||n.Fee>=1)return null;
        decimal ratio=localTh*1000000000000m/n.Hashrate;if(ratio>1)return null;
        return ratio*(86400m/n.Seconds)*n.Reward*(1-n.Fee)*0.98m;
    }
    internal static bool SelfTest(){
        using var j=JsonDocument.Parse("""{"ticker":"prl","fee_type":"PPS+","net_hashrate":1e20,"block_reward":2000,"block_time":200,"fee":0.03}""");
        var n=ParseNetwork(j.RootElement);if(n==null)return false;
        // 50 TH/s / 100 EH/s × 432 blocks × 2000 PRL × .97 × .98
        var actual=Daily(50,n);if(!actual.HasValue||Math.Abs(actual.Value-0.4106592m)>0.000000001m)return false;
        if(Daily(-1,n)!=null||Daily(0,n)!=0)return false;
        using var bad=JsonDocument.Parse("""{"ticker":"prl","fee_type":"PPS+","net_hashrate":0,"block_reward":2000,"block_time":200,"fee":3}""");
        return ParseNetwork(bad.RootElement)==null;
    }
}
