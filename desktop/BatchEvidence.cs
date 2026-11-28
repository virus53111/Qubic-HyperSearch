using System.Globalization;
using System.Text.RegularExpressions;
namespace HyperSearch;
internal static class BatchEvidence {
 internal sealed record Result(decimal Base,decimal Wide,decimal Opt);
 internal static Result? Parse(string output){
  var rows=Regex.Matches(output,@"(?m)^BATCH GPU MATCH 128/128 blocks=(32|128) threads=256 slice_ticks=(128|512) bounded=(0|1) seconds=([0-9.]+) unique_paths_per_s=[0-9.]+ launches=\d+\r?$");
  if(rows.Count!=3)return null;
  var modes=new[]{"32,128,0","128,128,0","128,512,1"};
  decimal[] x=new decimal[3];
  for(int i=0;i<3;i++){
   var m=rows[i];
   if(string.Join(",",m.Groups[1].Value,m.Groups[2].Value,m.Groups[3].Value)!=modes[i])return null;
   if(!decimal.TryParse(m.Groups[4].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out x[i])||x[i]<.001m||x[i]>100m)return null;
  }
  var summary=Regex.Match(output,@"(?m)^BATCH SUITE MATCH 384/384 base32_s=([0-9.]+) wide128_s=([0-9.]+) opt128_s=([0-9.]+) wide_over_base=[0-9.]+ opt_over_wide=[0-9.]+ opt_over_base=[0-9.]+\r?$");
  if(!summary.Success)return null;
  for(int i=0;i<3;i++)if(!decimal.TryParse(summary.Groups[i+1].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var d)||d!=x[i])return null;
  return new(x[0],x[1],x[2]);
 }
 internal static bool SelfTest(){
  const string log="BATCH GPU MATCH 128/128 blocks=32 threads=256 slice_ticks=128 bounded=0 seconds=40 unique_paths_per_s=3.2 launches=200\nBATCH GPU MATCH 128/128 blocks=128 threads=256 slice_ticks=128 bounded=0 seconds=20 unique_paths_per_s=6.4 launches=100\nBATCH GPU MATCH 128/128 blocks=128 threads=256 slice_ticks=512 bounded=1 seconds=10 unique_paths_per_s=12.8 launches=25\nBATCH SUITE MATCH 384/384 base32_s=40 wide128_s=20 opt128_s=10 wide_over_base=2 opt_over_wide=2 opt_over_base=4";
  return Parse(log) is { } r&&r.Base/r.Opt==4&&Parse(log.Replace("384/384","383/384"))==null&&Parse(log.Replace("opt128_s=10","opt128_s=1"))==null&&Parse(log.Replace("bounded=1","bounded=0"))==null;
 }
}
