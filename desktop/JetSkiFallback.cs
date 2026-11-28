using System.IO.Compression;
using System.Security.Cryptography;

namespace HyperSearch;
internal static class JetSkiFallback {
 const string Url="https://github.com/jtskxx/JETSKI-QUBIC-POOL/releases/download/latest/qubjetski-Windows-v4.5.zip";
 const string Hash="1dfcda59c9f7fdf13b9b0111e332e7c21df7ff402994f98e7484a438818cbae5";
 const long Size=71215802;
 internal static string[] Arguments(string wallet,string worker,bool gpu,bool cpu,int threads){
  var args=new List<string>{"-wallet",wallet,"-workername",worker,"-pplns"};
  if(gpu)args.AddRange(new[]{"-gpu","-gpu-version","CUDA"});
  if(cpu)args.AddRange(new[]{"-cpu","-threads",threads.ToString(System.Globalization.CultureInfo.InvariantCulture)});
  args.Add("-start");return args.ToArray();
 }
 internal static bool SelfTest()=>Arguments("A","B",true,false,6).SequenceEqual(new[]{"-wallet","A","-workername","B","-pplns","-gpu","-gpu-version","CUDA","-start"})&&Arguments("A","B",false,true,6).SequenceEqual(new[]{"-wallet","A","-workername","B","-pplns","-cpu","-threads","6","-start"});
 static async Task<bool> Verify(string file,CancellationToken cancel){
  if(!File.Exists(file)||new FileInfo(file).Length!=Size)return false;
  await using var stream=File.OpenRead(file);
  return Convert.ToHexString(await SHA256.HashDataAsync(stream,cancel)).Equals(Hash,StringComparison.OrdinalIgnoreCase);
 }
 internal static async Task<string> Prepare(HttpClient client,string root,IProgress<int> progress,CancellationToken cancel){
  Directory.CreateDirectory(root);
  string archive=Path.Combine(root,"qubjetski-Windows-v4.5.zip"),part=archive+".part",install=Path.Combine(root,"console");
  if(!await Verify(archive,cancel)){
   try{
    using var response=await client.GetAsync(Url,HttpCompletionOption.ResponseHeadersRead,cancel);response.EnsureSuccessStatusCode();
    if(response.RequestMessage?.RequestUri?.Scheme!="https")throw new InvalidDataException("HTTPS required.");
    if(response.Content.Headers.ContentLength is long length&&length!=Size)throw new InvalidDataException("Размер архива изменился. Нужна проверенная версия HyperSearch.");
    await using(var src=await response.Content.ReadAsStreamAsync(cancel))
    await using(var dst=new FileStream(part,FileMode.Create,FileAccess.Write,FileShare.None,65536,true)){
     byte[] buffer=new byte[65536];long total=0;int last=-1,n;
     while((n=await src.ReadAsync(buffer.AsMemory(),cancel))>0){total+=n;if(total>Size)throw new InvalidDataException("Архив слишком большой.");await dst.WriteAsync(buffer.AsMemory(0,n),cancel);int percent=(int)(total*100/Size);if(percent!=last){last=percent;progress.Report(percent);}}
    }
    if(!await Verify(part,cancel))throw new InvalidDataException("SHA-256 JetSki не совпал. Запуск отменён.");
    File.Move(part,archive,true);
   }finally{try{File.Delete(part);}catch{}}
  }
  // Existing local configuration is retained. Verify each shipped executable and DLL against the pinned archive before launch.
  using var zip=ZipFile.OpenRead(archive);
  var launcher=zip.Entries.Single(x=>x.Name.Equals("trainer-manager.exe",StringComparison.OrdinalIgnoreCase));
  string FullPath(ZipArchiveEntry entry){
   string path=Path.GetFullPath(Path.Combine(install,entry.FullName.Replace('/',Path.DirectorySeparatorChar)));
   if(!path.StartsWith(Path.GetFullPath(install)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Invalid archive path.");
   return path;
  }
  if(!Directory.Exists(install)){
   string stage=install+"-"+Guid.NewGuid().ToString("N");
   try{ZipFile.ExtractToDirectory(archive,stage);Directory.Move(stage,install);}finally{try{if(Directory.Exists(stage))Directory.Delete(stage,true);}catch{}}
  }
  foreach(var entry in zip.Entries.Where(x=>x.Name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||x.Name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))){
   string path=FullPath(entry);
   if(!File.Exists(path))throw new InvalidDataException("Не найден файл JetSki: "+entry.Name);
   await using var a=entry.Open();await using var b=File.OpenRead(path);
   byte[] expectedHash=await SHA256.HashDataAsync(a,cancel);
   byte[] actualHash=await SHA256.HashDataAsync(b,cancel);
   if(!CryptographicOperations.FixedTimeEquals(expectedHash,actualHash))throw new InvalidDataException("Файл JetSki изменился: "+entry.Name);
  }
  return FullPath(launcher);
 }
}
