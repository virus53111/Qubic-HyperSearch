using System.Net.Sockets;
using System.Net.Security;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HyperSearch;
// A single subscribe-only TLS connection; never submit, report hashrate,
// switch pools, start a miner, sign or change settings.
internal static class PoolProbe {
 const string Host="qubic.pool-pay.com";
 const int Port=3011, MaxLine=131072;
 static readonly Regex Identity=new(@"\A[A-Z]{60}\z");
 static readonly Regex Digest=new(@"\A[0-9a-fA-F]{64}\z");
 static JsonElement Decode(string line){
  using var doc=JsonDocument.Parse(line,new JsonDocumentOptions{MaxDepth=8});
  var r=doc.RootElement;
  if(r.ValueKind!=JsonValueKind.Object||r.EnumerateObject().GroupBy(p=>p.Name,StringComparer.Ordinal).Any(g=>g.Count()!=1))
   throw new InvalidDataException("Некорректный JSON пула.");
  return r.Clone();
 }
 static string S(JsonElement x,string key,int max){
  if(!x.TryGetProperty(key,out var v)||v.ValueKind!=JsonValueKind.String||v.GetString() is not string s||s.Length<1||s.Length>max)
   throw new InvalidDataException("Поле отсутствует или неверно: "+key);
  return s;
 }
 static uint U(JsonElement x,string key,uint min,uint max){
  if(!x.TryGetProperty(key,out var v)||v.ValueKind!=JsonValueKind.Number||!v.TryGetUInt32(out uint n)||n<min||n>max)
   throw new InvalidDataException("Поле отсутствует или неверно: "+key);
  return n;
 }
 static string H(JsonElement x,string key){
  var s=S(x,key,64);
  if(!Digest.IsMatch(s))throw new InvalidDataException("Неверный хеш: "+key);
  return s.ToLowerInvariant();
 }
 // Observation only: do not infer a negotiated version or compatibility.
 // Report every known field independently so one missing field cannot hide the rest.
 static string Num(JsonElement x,string key){
  if(!x.TryGetProperty(key,out var v))return "absent";
  return v.ValueKind==JsonValueKind.Number&&v.TryGetUInt32(out uint n)?n.ToString(System.Globalization.CultureInfo.InvariantCulture):"invalid("+v.ValueKind+")";
 }
 static string Hash(JsonElement x,string key){
  if(!x.TryGetProperty(key,out var v))return "absent";
  return v.ValueKind==JsonValueKind.String&&v.GetString() is string s&&Digest.IsMatch(s)?s.ToLowerInvariant():"invalid("+v.ValueKind+")";
 }
 static string Shape(JsonElement x,string key){
  if(!x.TryGetProperty(key,out var v))return "absent";
  if(v.ValueKind==JsonValueKind.String)return "string_length="+v.GetString()!.Length;
  if(v.ValueKind==JsonValueKind.Array)return "array_length="+v.GetArrayLength();
  return v.ValueKind.ToString();
 }
 static string Inspect(JsonElement ack,JsonElement j){
  if(U(ack,"id",1,7)!=1||!ack.TryGetProperty("result",out var a)||a.ValueKind!=JsonValueKind.True)
   throw new InvalidDataException("Пул не подтвердил подписку.");
  if(U(j,"id",1,7)!=7)throw new InvalidDataException("Нет задания.");
  var lines=new List<string>{"POOL JOB RECEIVED; requested_protocol=2; response_protocol="+Num(ack,"protocolVersion"),
   "ack_data_hash="+Hash(ack,"dataHash"),"ack_topology_hash="+Hash(ack,"topologyHash"),
   "seed="+Hash(j,"seed"),"anchor_digest="+Hash(j,"anchorDigest"),"job_data_hash="+Hash(j,"dataHash"),
   "job_id="+Shape(j,"jobId"),"computor_id="+Shape(j,"computorId"),
   "parent_ann="+Shape(j,"parentAnnHex"),"targets="+Shape(j,"targets"),"targets_hex="+Shape(j,"targetsHex")};
  foreach(var k in new[]{"anchorTick","threshold","epoch","shiftLimit","depth","parentTick","parentSolutionIndexInTick","parentScore","parentShift","freshnessWindow","protocolVersion"})
   lines.Add(k+"="+Num(j,k));
  lines.Add("Compatibility: UNVERIFIED; submitted=0; accepted=0; paid=0");
  return string.Join("\n",lines);
 }
 internal static async Task<string> Run(string wallet){
  if(!Identity.IsMatch(wallet)||wallet.All(c=>c=='A'))throw new InvalidDataException("Введите публичный адрес Qubic.");
  using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(20));
  var ct=deadline.Token;
  using var tcp=new TcpClient();
  await tcp.ConnectAsync(Host,Port,ct);
  using var tls=new SslStream(tcp.GetStream(),false);
  await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{TargetHost=Host},ct);
  // SslStream performs normal certificate/host validation; no bypass.
  var request=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new {id=1,wallet,worker="HyperSearch-probe",protocolVersion=2})+"\n");
  await tls.WriteAsync(request,ct);
  await tls.FlushAsync(ct);
  JsonElement? ack=null,job=null;
  var buffer=new byte[4096];using var line=new MemoryStream();
  int frames=0,total=0;
  while(frames<64&&total<MaxLine*4){
   int n=await tls.ReadAsync(buffer.AsMemory(),ct);
   if(n==0)throw new IOException("Пул закрыл соединение.");
   total+=n;
   for(int i=0;i<n;++i){
    if(buffer[i]!=10){if(line.Length>=MaxLine)throw new InvalidDataException("Слишком большой пакет.");line.WriteByte(buffer[i]);continue;}
    ++frames;
    var packet=Decode(new UTF8Encoding(false,true).GetString(line.ToArray()));line.SetLength(0);
    uint id=U(packet,"id",1,7);
    if(id==1){
     if(!packet.TryGetProperty("result",out var ok)||ok.ValueKind!=JsonValueKind.True)
      throw new InvalidDataException("Пул отклонил подписку.");
     ack=packet;
    }else if(id==7)job=packet;
    if(ack.HasValue&&job.HasValue)return Inspect(ack.Value,job.Value);
   }
  }
  throw new InvalidDataException("Полное задание не получено.");
 }
 internal static bool SelfTest(){
  string h=new('a',64), identity=new('B',60);
  var a=Decode(JsonSerializer.Serialize(new {id=1,result=true,protocolVersion=2,dataHash=h,topologyHash=h}));
  var j=Decode(JsonSerializer.Serialize(new {id=7,jobId="fixture",computorId=identity,depth=0,parentTick=0,parentSolutionIndexInTick=uint.MaxValue,parentAnnHex=(string?)null,anchorTick=123,threshold=4350,seed=h,anchorDigest=h}));
  var report=Inspect(a,j);
  if(!report.Contains("UNVERIFIED; submitted=0")||report.Contains(identity))return false;
  try{Decode("{\"id\":1,\"id\":7}");return false;}catch(InvalidDataException){}
  if(!Inspect(Decode("{\"id\":1,\"result\":true,\"protocolVersion\":3}"),j).Contains("response_protocol=3"))return false;
  if(!Inspect(Decode("{\"id\":1,\"result\":true}"),j).Contains("response_protocol=absent"))return false;
  return true;
 }
}
