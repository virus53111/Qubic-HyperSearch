using System.Globalization;
using System.Text.RegularExpressions;
namespace HyperSearch;
// Local test evidence only. Never converts computational speed into revenue.
internal static class EfficiencyView {
 internal sealed record CudaResult(decimal Cpu,decimal Gpu){internal decimal Multiplier=>Cpu/Gpu;}
 internal static CudaResult? Parse(string report){
  if(!Regex.IsMatch(report,@"(?m)^Exit: 0; passed: True\r?$")||
     !Regex.IsMatch(report,@"(?m)^FULL CPU MATCH 3/3 seconds=[0-9.]+\r?$")||
     !Regex.IsMatch(report,@"(?m)^RESIDENT GPU MATCH 3/3 mode=--gpu-replay seconds=[0-9.]+ launches=\d+\r?$")||
     !Regex.IsMatch(report,@"(?m)^RESIDENT GPU MATCH 3/3 mode=--packed256 seconds=[0-9.]+ launches=\d+\r?$"))return null;
  var m=Regex.Match(report,@"(?m)^FULL SUITE MATCH 9/9 CPU_s=([0-9.]+) GPU_baseline_s=([0-9.]+) GPU_packed_s=([0-9.]+)(?: [^\r\n]*)?\r?$");
  if(!m.Success)return null;
  decimal[] x=new decimal[3];
  for(int i=0;i<3;i++)if(!decimal.TryParse(m.Groups[i+1].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out x[i])||x[i]<0.001m||x[i]>360m)return null;
  return new(x[0],Math.Min(x[1],x[2]));
 }
 internal static CudaResult? LoadLatest(string dir){
  try{
   if(!Directory.Exists(dir))return null;
   foreach(var f in new DirectoryInfo(dir).EnumerateFiles("cuda-*.log").OrderByDescending(f=>f.LastWriteTimeUtc).Take(100)){
    if(f.Length>1024*1024)continue;
    var r=Parse(File.ReadAllText(f.FullName));if(r!=null)return r;
   }
  }catch(IOException){}catch(UnauthorizedAccessException){}
  return null;
 }
 internal static bool SelfTest(){
  const string report="FULL CPU MATCH 3/3 seconds=80.6692\nRESIDENT GPU MATCH 3/3 mode=--gpu-replay seconds=9.36149 launches=111184\nRESIDENT GPU MATCH 3/3 mode=--packed256 seconds=7.40977 launches=111184\nFULL SUITE MATCH 9/9 CPU_s=80.6692 GPU_baseline_s=9.36149 GPU_packed_s=7.40977 GPU_over_CPU=10.8869 packed_over_baseline=1.2634\nExit: 0; passed: True";
  var result=Parse(report);
  return result!=null&&Math.Abs(result.Multiplier-10.8869m)<.0001m&&Parse(report.Replace("passed: True","passed: False"))==null&&Parse(report.Replace("GPU_packed_s=7.40977","GPU_packed_s=0"))==null&&Parse(report.Replace("9/9","8/9"))==null&&Parse("GPU_over_CPU=1000")==null;
 }
}
