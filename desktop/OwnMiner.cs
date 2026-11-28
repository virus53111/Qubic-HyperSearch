using System.Diagnostics;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Globalization;

namespace HyperSearch;
// Explicit bounded real mining session. Root-only, no keys or deposits.
// No invented accepted shares; count only explicit pool id=4 true.
internal static class OwnMiner {
 internal sealed record Outcome(int Paths,int Submitted,int Accepted,int Rejected,string Reason);
 const string Host="qubic.pool-pay.com";
 sealed class Frames(Stream stream){
  readonly byte[] buffer=new byte[4096];int offset,length;
  internal async Task<JsonElement> Read(CancellationToken ct){
   using var line=new MemoryStream();
   while(line.Length<=131072){
    if(offset==length){length=await stream.ReadAsync(buffer.AsMemory(),ct);offset=0;if(length==0)throw new IOException("Pool disconnected");}
    byte b=buffer[offset++];if(b==10){
     using var doc=JsonDocument.Parse(line.ToArray(),new JsonDocumentOptions{MaxDepth=8});
     var p=doc.RootElement;
     if(p.ValueKind!=JsonValueKind.Object||p.EnumerateObject().GroupBy(x=>x.Name,StringComparer.Ordinal).Any(g=>g.Count()!=1))throw new InvalidDataException("Malformed pool packet");
     return p.Clone();
    }
    line.WriteByte(b);
   }
   throw new InvalidDataException("Oversized pool packet");
  }
 }
 static int Id(JsonElement p)=>p.TryGetProperty("id",out var id)&&id.TryGetInt32(out int i)?i:throw new InvalidDataException("Pool event ID");
 static async Task Send(Stream s,object packet,CancellationToken ct){
  byte[] b=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(packet)+"\n");await s.WriteAsync(b,ct);await s.FlushAsync(ct);
 }
 internal sealed record Hit(string Nonce,uint Score);
 internal static List<Hit> Admission(string output,uint threshold,int count){
  var hits=new List<Hit>();bool end=false;
  foreach(string line in output.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)){
   if(end)throw new InvalidDataException("Unexpected admission output");
   if(line.StartsWith("ADMITTED ",StringComparison.Ordinal)){
    var m=Regex.Match(line,@"\AADMITTED ([0-9a-f]{64}) ([0-9]{1,5})\z");
    if(!m.Success||!uint.TryParse(m.Groups[2].Value,NumberStyles.None,CultureInfo.InvariantCulture,out uint score)||score>threshold||hits.Any(x=>x.Nonce==m.Groups[1].Value)||hits.Count>=4)throw new InvalidDataException("Invalid admission");
    hits.Add(new(m.Groups[1].Value,score));
   }else if(line=="ADMISSION COMPLETE "+hits.Count+" tested="+count+" submitted=0")end=true;
   else throw new InvalidDataException("Unexpected verifier output");
  }
  if(!end)throw new InvalidDataException("Incomplete verification");
  return hits;
 }
 internal static bool SelfTest(){
  string n=new('a',64);
  if(Admission("ADMISSION COMPLETE 0 tested=128 submitted=0",4350,128).Count!=0)return false;
  if(Admission("ADMITTED "+n+" 4300\nADMISSION COMPLETE 1 tested=128 submitted=0",4350,128).Count!=1)return false;
  try{Admission("ADMITTED "+n+" 4351\nADMISSION COMPLETE 1 tested=128 submitted=0",4350,128);return false;}catch(InvalidDataException){}
  try{Admission("ADMITTED "+n+" 4300",4350,128);return false;}catch(InvalidDataException){}
  return true;
 }
 // run native callback is owned by dashboard and enforces power/temp/deadline/job object.
 internal static async Task<Outcome> Run(string wallet,string dir,Func<string,string[],CancellationToken,Task<string>> run,Action<string> progress,CancellationToken ct){
  int paths=0,submitted=0,accepted=0,rejected=0;
  try{
   using var tcp=new TcpClient();using var connect=CancellationTokenSource.CreateLinkedTokenSource(ct);connect.CancelAfter(20000);
   await tcp.ConnectAsync(Host,3011,connect.Token);using var tls=new SslStream(tcp.GetStream(),false);
   await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{TargetHost=Host},connect.Token);
   await Send(tls,new{id=1,wallet,worker="HyperSearch-own",protocolVersion=2},connect.Token);
   var frames=new Frames(tls);JsonElement? ack=null,job=null;
   for(int i=0;i<32&&(!ack.HasValue||!job.HasValue);i++){
    var msg=await frames.Read(connect.Token);
    if(Id(msg)==1)ack=msg;else if(Id(msg)==7)job=msg;
   }
   if(!ack.HasValue||!job.HasValue)throw new InvalidDataException("No root job");
   // Server advertises v3, we requested root-only v2 and only accept root sentinel.
   var root=RootCapture.Parse(ack.Value,job.Value);string jobId=job.Value.GetProperty("jobId").GetString()!;
   using var incomingCancel=CancellationTokenSource.CreateLinkedTokenSource(ct);
   var incoming=frames.Read(incomingCancel.Token);
   try{
    string cap=Path.Combine(dir,"job.bin"),req=Path.Combine(dir,"requests.bin"),res=Path.Combine(dir,"results.bin");
    var data=await RootCapture.Fetch(root,ct);await File.WriteAllBytesAsync(cap,data,ct);
    const int count=128;
    while(!ct.IsCancellationRequested){
     if(incoming.IsCompleted)break;
     progress("PoolPay: поиск на собственном CUDA • "+paths+" траекторий");
     using var batch=CancellationTokenSource.CreateLinkedTokenSource(ct);
     // Any server update invalidates this snapshot, abort and discard.
     async Task<string> Stage(string exe,params string[] args){
      var work=run(exe,args,batch.Token);
      if(await Task.WhenAny(work,incoming)==incoming){batch.Cancel();try{await work;}catch{}throw new OperationCanceledException("Pool job changed");}
      var result=await work;batch.Token.ThrowIfCancellationRequested();return result;
     }
     await Stage("HyperSearchRootJob.exe","generate",cap,req,count.ToString(CultureInfo.InvariantCulture));
     var gpu=await Stage("HyperSearchSearch.exe","--gpu",req,res);
     if(!Regex.IsMatch(gpu,@"(?m)^GPU CANDIDATES UNVERIFIED 128 seconds="))throw new InvalidDataException("Incomplete CUDA search");
     paths+=count;progress("PoolPay: "+paths+" траекторий; принятых "+accepted);
     var hits=Admission(await Stage("HyperSearchRootJob.exe","admit",cap,req,res),root.Threshold,count);
     if(hits.Count==0)continue;
     // Re-read exact public anchor and ensure all immutable data identical; current tick can differ.
     var fresh=await RootCapture.Fetch(root,ct);
     const int tickOffset=8+60+8+128+120+139376;
     if(fresh.Length!=data.Length||!fresh.AsSpan(0,tickOffset).SequenceEqual(data.AsSpan(0,tickOffset))||
       !fresh.AsSpan(tickOffset+16+4).SequenceEqual(data.AsSpan(tickOffset+16+4)))throw new InvalidDataException("Job context changed");
     if(incoming.IsCompleted)break;
     // At most one verified zero-shift hit per connection. No shifted scores or retries.
     var hit=hits[0];ct.ThrowIfCancellationRequested();
     await Send(tls,new{id=4,nonce=hit.Nonce,seed=Convert.ToHexString(root.Seed).ToLowerInvariant(),computorId=root.Computor,jobId,claimedScore=hit.Score},ct);
     submitted++;
     var answer=await incoming.WaitAsync(TimeSpan.FromSeconds(15),ct);
     if(Id(answer)!=4||!answer.TryGetProperty("result",out var ok)||(ok.ValueKind!=JsonValueKind.True&&ok.ValueKind!=JsonValueKind.False))return new(paths,submitted,accepted,rejected,"Отправлено; подтверждение не получено");
     if(ok.ValueKind==JsonValueKind.True)accepted++;else rejected++;
     return new(paths,submitted,accepted,rejected,accepted>0?"Пул принял решение":"Пул отклонил решение; автоматический стоп");
    }
    return new(paths,submitted,accepted,rejected,"Пул сменил задание или завершён срок сеанса");
   }finally{incomingCancel.Cancel();try{await incoming;}catch{}}
  }catch(OperationCanceledException){return new(paths,submitted,accepted,rejected,"Сеанс остановлен или задание изменилось");}
  catch(Exception e){return new(paths,submitted,accepted,rejected,"Остановлено: "+e.GetType().Name);}
 }
}
