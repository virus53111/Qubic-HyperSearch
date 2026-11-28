using System.Diagnostics;
using System.Globalization;

namespace HyperSearch;
internal static class GpuSafety {
 internal sealed record Metrics(int Index,decimal Temp,decimal Draw,decimal Util,decimal? Limit,decimal? Min,decimal? Max);
 const decimal Preferred=100, Maximum=110;
 static string Smi(){
  var paths=new[]{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"nvidia-smi.exe"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"NVIDIA Corporation","NVSMI","nvidia-smi.exe")};
  return paths.FirstOrDefault(File.Exists)??throw new InvalidOperationException("nvidia-smi отсутствует в стандартных папках драйвера NVIDIA.");
 }
 static decimal? Number(string value)=>decimal.TryParse(value.Trim(),NumberStyles.Number,CultureInfo.InvariantCulture,out var n)?n:null;
 internal static Metrics Parse(string text){
  var lines=text.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
  if(lines.Length!=1)throw new InvalidDataException("Для этого режима требуется одна NVIDIA GPU.");
  var p=lines[0].Split(',');
  if(p.Length!=7||!int.TryParse(p[0],out int index)||index<0||Number(p[1]) is not decimal temp||Number(p[2]) is not decimal draw||Number(p[3]) is not decimal util)throw new InvalidDataException("Нет достоверной телеметрии GPU.");
  if(temp<0||temp>150||draw<0||util<0||util>100)throw new InvalidDataException("Некорректная телеметрия GPU.");
  return new Metrics(index,temp,draw,util,Number(p[4]),Number(p[5]),Number(p[6]));
 }
 internal static bool SafeLimit(decimal? value)=>value is >0 and <=Maximum;
 internal static async Task<Metrics> Read(){
  var psi=new ProcessStartInfo(Smi()){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
  psi.ArgumentList.Add("--query-gpu=index,temperature.gpu,power.draw,utilization.gpu,power.limit,power.min_limit,power.max_limit");
  psi.ArgumentList.Add("--format=csv,noheader,nounits");
  using var p=Process.Start(psi)??throw new InvalidOperationException("nvidia-smi failed.");
  var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
  using var deadline=new CancellationTokenSource(2500);
  try{await p.WaitForExitAsync(deadline.Token);}catch{try{p.Kill(true);}catch{}throw;}
  await stderr;if(p.ExitCode!=0)throw new InvalidOperationException("GPU telemetry unavailable.");
  return Parse(await stdout);
 }
 internal static decimal Target(Metrics m){
  if(m.Min is not decimal min||m.Max is not decimal max||m.Limit is not decimal current||min<=0||max<min||current<=0)throw new InvalidOperationException("Драйвер не поддерживает управление лимитом мощности.");
  decimal target=Math.Max(min,Math.Min(Preferred,max));
  if(target>Maximum||target>current)throw new InvalidOperationException("Нельзя установить проверенный пониженный лимит GPU.");
  return target;
 }
 internal static async Task ApplyLimit(Metrics m){
  decimal target=Target(m);
  var psi=new ProcessStartInfo(Smi()){UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Minimized};
  foreach(var a in new[]{"-i",m.Index.ToString(CultureInfo.InvariantCulture),"-pl",target.ToString(CultureInfo.InvariantCulture)})psi.ArgumentList.Add(a);
  using var p=Process.Start(psi)??throw new InvalidOperationException("Не удалось открыть управление мощностью.");
  await p.WaitForExitAsync();
  if(p.ExitCode!=0)throw new InvalidOperationException("NVIDIA не приняла лимит. Добыча на GPU не запущена.");
  var check=await Read();if(check.Index!=m.Index||!SafeLimit(check.Limit)||check.Limit>target+1)throw new InvalidOperationException("Не удалось подтвердить ограничение мощности.");
 }
 internal static bool SelfTest(){
  var m=Parse("0, 44.28, 40.27, 1, 170, 100, 190");
  return m.Temp==44.28m&&m.Draw==40.27m&&!SafeLimit(m.Limit)&&Target(m)==100&&SafeLimit(100)&&!SafeLimit(null)&&!SafeLimit(111)&&Parse("0, 44, 15, 0, N/A, N/A, N/A").Limit==null;
 }
}
