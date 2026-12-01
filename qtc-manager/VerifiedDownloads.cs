using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static class VerifiedDownloads
{
    internal record Release(Version Version,string Url,string Hash,long Size);
    static HttpClient NewClient()
    {
        var http=new HttpClient{Timeout=TimeSpan.FromMinutes(5)};
        http.DefaultRequestHeaders.UserAgent.ParseAdd("HyperSearchQuantus/"+Program.Version);
        return http;
    }
    internal static async Task DownloadAsync(string url,string target,string expectedHash,long maximum,long? expectedSize,Action<string> progress)
    {
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.Scheme!="https"||
           (uri.Host!="quantusminer.com"&&uri.Host!="github.com")||
           !Regex.IsMatch(expectedHash,@"\A[a-f0-9]{64}\z"))throw new IOException("Недопустимый источник загрузки.");
        using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(5));
        using var http=NewClient();
        using var response=await http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,cancel.Token);
        response.EnsureSuccessStatusCode();
        if(response.RequestMessage?.RequestUri?.Scheme!="https")throw new IOException("Небезопасное перенаправление.");
        long? length=response.Content.Headers.ContentLength;
        if(length.HasValue&&(length<=0||length>maximum||expectedSize.HasValue&&length!=expectedSize))throw new IOException("Размер загрузки не совпадает.");
        await using var src=await response.Content.ReadAsStreamAsync(cancel.Token);
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var dest=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        byte[] buffer=new byte[65536];long total=0,lastReport=-1;int n;
        while((n=await src.ReadAsync(buffer,cancel.Token))>0)
        {
            total+=n;if(total>maximum)throw new IOException("Превышен допустимый размер файла.");
            hash.AppendData(buffer,0,n);
            await dest.WriteAsync(buffer.AsMemory(0,n),cancel.Token);
            if(total/1_000_000!=lastReport){lastReport=total/1_000_000;progress($"Загрузка: {total/1_000_000.0:0.0} МБ");}
        }
        if(total<=0||length.HasValue&&total!=length||expectedSize.HasValue&&total!=expectedSize)throw new IOException("Неполная загрузка.");
        if(!Convert.ToHexString(hash.GetHashAndReset()).Equals(expectedHash,StringComparison.OrdinalIgnoreCase))throw new IOException("SHA-256 не совпадает. Файл не будет установлен.");
        await dest.FlushAsync(cancel.Token);
    }
    internal static Release? ParseReleases(string json)
    {
        using var d=JsonDocument.Parse(json);
        Release? best=null;
        foreach(var r in d.RootElement.EnumerateArray())
        {
            if(r.GetProperty("draft").GetBoolean())continue;
            string tag=r.GetProperty("tag_name").GetString()??"";
            if(!Regex.IsMatch(tag,@"\Aqtc-v\d+\.\d+\.\d+\z")||!Version.TryParse(tag[5..],out var version)||version<=Version.Parse(Program.Version))continue;
            foreach(var a in r.GetProperty("assets").EnumerateArray())
            {
                if(a.GetProperty("name").GetString()!="HyperSearchQuantus-Setup.exe")continue;
                string expectedUrl="https://github.com/virus53111/Qubic-HyperSearch/releases/download/"+tag+"/HyperSearchQuantus-Setup.exe";
                if(a.GetProperty("browser_download_url").GetString()!=expectedUrl||!a.TryGetProperty("digest",out var dg))continue;
                string digest=dg.GetString()??"";
                if(!Regex.IsMatch(digest,@"\Asha256:[a-f0-9]{64}\z"))continue;
                long size=a.GetProperty("size").GetInt64();
                if(size<=0||size>250_000_000)continue;
                if(best==null||version>best.Version)best=new(version,expectedUrl,digest[7..],size);
            }
        }
        return best;
    }
    internal static async Task<Release?> FindUpdateAsync()
    {
        using var http=NewClient();
        string json=await http.GetStringAsync("https://api.github.com/repos/virus53111/Qubic-HyperSearch/releases?per_page=50");
        return ParseReleases(json);
    }
    internal static bool SelfTest()
    {
        string digest="sha256:"+new string('a',64);
        var current=Version.Parse(Program.Version);
        var next=new Version(current.Major,current.Minor,current.Build+1);
        string tag="qtc-v"+next;
        string data=JsonSerializer.Serialize(new[]{new{draft=false,tag_name=tag,assets=new[]{new{name="HyperSearchQuantus-Setup.exe",browser_download_url="https://github.com/virus53111/Qubic-HyperSearch/releases/download/"+tag+"/HyperSearchQuantus-Setup.exe",digest,size=12345}}}});
        var r=ParseReleases(data);
        return r?.Version==next&&r.Size==12345&&r.Hash==new string('a',64)&&ParseReleases(data.Replace("github.com","example.com"))==null;
    }
}