using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HyperSearch;
internal static class ReleaseUpdater {
 const string Repo="virus53111/Qubic-HyperSearch";
 const string FileName="QubicHyperSearch-Setup.exe";
 const long MaxBytes=200L*1024*1024;
 internal sealed record Release(Version Version, Uri Url, string Hash, long Size);
 internal static Release Parse(string json){
  using var doc=JsonDocument.Parse(json);
  var root=doc.RootElement;
  if(root.GetProperty("draft").GetBoolean()||root.GetProperty("prerelease").GetBoolean())throw new InvalidDataException("Нестабильный релиз.");
  string tag=root.GetProperty("tag_name").GetString()??"";
  var match=Regex.Match(tag,@"\Av(\d+\.\d+\.\d+)-build\.\d+\.\d+\z");
  if(!match.Success||!Version.TryParse(match.Groups[1].Value,out var version))throw new InvalidDataException("Неверная версия релиза.");
  var asset=root.GetProperty("assets").EnumerateArray().Single(x=>x.GetProperty("name").GetString()==FileName);
  string url=asset.GetProperty("browser_download_url").GetString()??"";
  string expected="https://github.com/"+Repo+"/releases/download/"+tag+"/"+FileName;
  if(!string.Equals(url,expected,StringComparison.Ordinal))throw new InvalidDataException("Неожиданный адрес загрузки.");
  string digest=asset.GetProperty("digest").GetString()??"";
  if(!Regex.IsMatch(digest,@"\Asha256:[a-fA-F0-9]{64}\z"))throw new InvalidDataException("Отсутствует SHA-256 релиза.");
  long size=asset.GetProperty("size").GetInt64();
  if(size<=0||size>MaxBytes)throw new InvalidDataException("Недопустимый размер обновления.");
  return new Release(version,new Uri(url),digest[7..],size);
 }
 internal static async Task<Release> GetLatest(HttpClient client,CancellationToken cancel)
  =>Parse(await client.GetStringAsync("https://api.github.com/repos/"+Repo+"/releases/latest",cancel));
 internal static async Task<string> Download(HttpClient client,Release release,string folder,IProgress<int> progress,CancellationToken cancel){
  string part=Path.Combine(folder,FileName+".part"),final=Path.Combine(folder,FileName);
  using var response=await client.GetAsync(release.Url,HttpCompletionOption.ResponseHeadersRead,cancel);
  response.EnsureSuccessStatusCode();
  if(response.RequestMessage?.RequestUri?.Scheme!="https")throw new InvalidDataException("Загрузка не по HTTPS.");
  if(response.Content.Headers.ContentLength is long length && length!=release.Size)throw new InvalidDataException("Размер не совпал.");
  using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
  long total=0;int last=-1;
  await using(var input=await response.Content.ReadAsStreamAsync(cancel))
  await using(var output=new FileStream(part,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true)){
   byte[] buffer=new byte[65536];
   while(true){
    int n=await input.ReadAsync(buffer.AsMemory(),cancel);if(n==0)break;
    total+=n;if(total>release.Size||total>MaxBytes)throw new InvalidDataException("Превышен размер файла.");
    hash.AppendData(buffer,0,n);await output.WriteAsync(buffer.AsMemory(0,n),cancel);
    int percent=(int)(100*total/release.Size);if(percent!=last){last=percent;progress.Report(percent);}
   }
   await output.FlushAsync(cancel);
  }
  if(total!=release.Size||!Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Hash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Проверка SHA-256 не пройдена. Установка отменена.");
  File.Move(part,final);return final;
 }
 internal static bool SelfTest(){
  string tag="v0.1.5-build.10.1",url="https://github.com/"+Repo+"/releases/download/"+tag+"/"+FileName;
  string digest="sha256:"+new string('a',64);
  string Fixture(string u,string d,long size,bool draft=false)=>JsonSerializer.Serialize(new{tag_name=tag,draft,prerelease=false,assets=new[]{new{name=FileName,browser_download_url=u,digest=d,size}}});
  bool Reject(string j){try{Parse(j);return false;}catch(InvalidDataException){return true;}}
  return Parse(Fixture(url,digest,100)).Version==new Version(0,1,5)&&Reject(Fixture("https://example.com/a.exe",digest,100))&&Reject(Fixture(url,"sha256:abc",100))&&Reject(Fixture(url,digest,MaxBytes+1))&&Reject(Fixture(url,digest,100,true));
 }
}
