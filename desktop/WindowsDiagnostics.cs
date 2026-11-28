using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace HyperSearch;
internal static class WindowsDiagnostics {
 const string RuntimeUrl="https://aka.ms/vs/17/release/vc_redist.x64.exe";
 static readonly string PowerShell=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe");
 internal static string RuntimeStatus(){
  var parts=new List<string>();
  try{
   using var root=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64);
   using var key=root.OpenSubKey(@"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64");
   parts.Add("VC++ x64 registry: "+(key?.GetValue("Installed")?.ToString()??"unknown")+" / "+(key?.GetValue("Version")?.ToString()??"unknown"));
  }catch(Exception e){parts.Add("VC++ registry: "+e.GetType().Name);}
  foreach(var name in new[]{"vcruntime140.dll","vcruntime140_1.dll","msvcp140.dll"}){
   string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),name);
   try{bool found=File.Exists(path);parts.Add(name+": "+(found?FileVersionInfo.GetVersionInfo(path).FileVersion:"not found"));}catch{parts.Add(name+": unknown");}
  }
  return string.Join(Environment.NewLine,parts);
 }
 static async Task<string> PS(string script,string? file=null){
  var psi=new ProcessStartInfo(PowerShell){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
  foreach(var a in new[]{"-NoLogo","-NoProfile","-NonInteractive","-Command",script})psi.ArgumentList.Add(a);
  if(file!=null)psi.Environment["HYPERSEARCH_RUNTIME_FILE"]=file;
  using var p=Process.Start(psi)??throw new InvalidOperationException("PowerShell unavailable.");
  var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
  using var deadline=new CancellationTokenSource(15000);
  try{await p.WaitForExitAsync(deadline.Token);}catch{try{p.Kill(true);}catch{}throw;}
  string output=await stdout;string error=await stderr;
  if(p.ExitCode!=0)throw new InvalidOperationException("PowerShell: "+error.Trim());
  return output.Trim();
 }
 internal static async Task<string> DownloadRuntime(HttpClient client,string folder){
  string file=Path.Combine(folder,"vc_redist.x64.exe");
  using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(3));
  using var response=await client.GetAsync(RuntimeUrl,HttpCompletionOption.ResponseHeadersRead,cancel.Token);
  response.EnsureSuccessStatusCode();
  if(response.RequestMessage?.RequestUri?.Scheme!="https")throw new InvalidDataException("Microsoft download is not HTTPS.");
  long total=0;
  await using(var input=await response.Content.ReadAsStreamAsync(cancel.Token))
  await using(var output=File.Create(file)){
   byte[] buffer=new byte[65536];int n;
   while((n=await input.ReadAsync(buffer.AsMemory(),cancel.Token))>0){total+=n;if(total>100L*1024*1024)throw new InvalidDataException("Unexpected file size.");await output.WriteAsync(buffer.AsMemory(0,n),cancel.Token);}
  }
  if(total<100000)throw new InvalidDataException("Invalid Microsoft installer size.");
  string check=await PS(@"$s=Get-AuthenticodeSignature -LiteralPath $env:HYPERSEARCH_RUNTIME_FILE; if($s.Status -eq 'Valid' -and $s.SignerCertificate -and $s.SignerCertificate.GetNameInfo([System.Security.Cryptography.X509Certificates.X509NameType]::SimpleName,$false) -eq 'Microsoft Corporation') { 'VERIFIED_MICROSOFT' } else { throw ('Signature: '+$s.Status) }",file);
  if(check!="VERIFIED_MICROSOFT")throw new InvalidDataException("Microsoft signature verification failed.");
  return file;
 }
 internal static async Task<int> InstallRuntime(string file){
  var psi=new ProcessStartInfo(file){UseShellExecute=true,Verb="runas"};
  psi.ArgumentList.Add("/install");psi.ArgumentList.Add("/passive");psi.ArgumentList.Add("/norestart");
  using var p=Process.Start(psi)??throw new InvalidOperationException("Не удалось запустить Microsoft VC++.");
  await p.WaitForExitAsync();return p.ExitCode;
 }
 static string Tail(string path,int bytes=128000){
  try{using var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);f.Seek(Math.Max(0,f.Length-bytes),SeekOrigin.Begin);using var r=new StreamReader(f);var lines=r.ReadToEnd().Split('\n');var important=lines.Where(x=>!x.Contains("SHARES:",StringComparison.OrdinalIgnoreCase)).TakeLast(100);var status=lines.LastOrDefault(x=>x.Contains("SHARES:",StringComparison.OrdinalIgnoreCase));return string.Join(Environment.NewLine,important)+(status==null?"":Environment.NewLine+"Последняя строка скорости: "+status);}catch(Exception e){return e.GetType().Name;}
 }
 internal static async Task<string> BuildReport(string engine,string? session){
  var b=new StringBuilder();b.AppendLine("Windows: "+Environment.OSVersion+" / "+RuntimeInformation.OSArchitecture);
  b.AppendLine("AVX2: "+System.Runtime.Intrinsics.X86.Avx2.IsSupported+"; logical CPU: "+Environment.ProcessorCount);
  b.AppendLine(RuntimeStatus());
  if(Directory.Exists(engine)){
   foreach(var f in Directory.EnumerateFiles(engine,"qli-worker*.exe",SearchOption.AllDirectories).Take(20)){try{b.AppendLine("Worker: "+Path.GetFileName(f)+" / "+new FileInfo(f).Length+" bytes");}catch{}}
   var logs=Directory.EnumerateDirectories(engine,"log",SearchOption.AllDirectories).SelectMany(d=>Directory.EnumerateFiles(d,"*",SearchOption.TopDirectoryOnly)).Where(f=>f.EndsWith(".log",StringComparison.OrdinalIgnoreCase)||f.EndsWith(".txt",StringComparison.OrdinalIgnoreCase)).OrderByDescending(File.GetLastWriteTimeUtc).Take(2);
   foreach(var f in logs){b.AppendLine("QLI internal: "+Path.GetFileName(f));b.AppendLine(Tail(f));}
  }
  try{b.AppendLine("Windows application events (QLI only):");b.AppendLine(await PS(@"$ErrorActionPreference='SilentlyContinue'; Get-WinEvent -FilterHashtable @{LogName='Application';StartTime=(Get-Date).AddHours(-6);Id=1000,1001,1026,33,59} -MaxEvents 150 | Where-Object {$_.Message -match 'qli-worker|qli-Client'} | Select-Object -First 8 TimeCreated,Id,Message | Format-List | Out-String -Width 180"));}
  catch(Exception e){b.AppendLine("Windows events unavailable: "+e.GetType().Name);}
  if(session!=null){b.AppendLine("Session: "+Path.GetFileName(session));b.AppendLine(Tail(session));}
  return b.ToString();
 }
}
