using System.Buffers.Binary;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HyperSearch;
// Exact root-job input for native HSROOT01 validator. Does not submit or mine.
// Only public Qubic node RPCs; no identity or wallet is transmitted to the node.
internal static class RootCapture {
 const int MaxFrame=4*1024*1024, MaxTraffic=16*1024*1024, TickBytes=139376;
 static uint U32(ReadOnlySpan<byte> b,int off)=>BinaryPrimitives.ReadUInt32LittleEndian(b[off..]);
 static ushort U16(ReadOnlySpan<byte> b,int off)=>BinaryPrimitives.ReadUInt16LittleEndian(b[off..]);
 static void Need(bool condition,string why){if(!condition)throw new InvalidDataException(why);}
 internal sealed record RootInput(string Computor,uint Anchor,uint Threshold,byte[] Seed,byte[] AnchorDigest,byte[] Topology,byte[] DataHash);
 static uint Num(JsonElement x,string k){
  Need(x.TryGetProperty(k,out var v)&&v.ValueKind==JsonValueKind.Number,"Missing numeric "+k);
  if(!v.TryGetUInt32(out uint n))throw new InvalidDataException("Invalid "+k);
  return n;
 }
 static string Str(JsonElement x,string k){
  Need(x.TryGetProperty(k,out var v)&&v.ValueKind==JsonValueKind.String,"Missing string "+k);
  return v.GetString()!;
 }
 static byte[] Hash(JsonElement x,string k){
  string s=Str(x,k);Need(s.Length==64&&Regex.IsMatch(s,@"\A[0-9a-fA-F]{64}\z"),"Invalid hash "+k);return Convert.FromHexString(s);
 }
 internal static RootInput Parse(JsonElement ack,JsonElement j){
  Need(ack.ValueKind==JsonValueKind.Object&&j.ValueKind==JsonValueKind.Object,"Invalid root response");
  Need(!ack.EnumerateObject().GroupBy(p=>p.Name,StringComparer.Ordinal).Any(g=>g.Count()!=1)&&!j.EnumerateObject().GroupBy(p=>p.Name,StringComparer.Ordinal).Any(g=>g.Count()!=1),"Duplicate fields");
  Need(Num(ack,"id")==1&&ack.TryGetProperty("result",out var ok)&&ok.ValueKind==JsonValueKind.True&&Num(ack,"protocolVersion")==3,"Unconfirmed provider protocol");
  Need(Num(j,"id")==7&&Num(j,"depth")==1&&Num(j,"parentTick")==0&&Num(j,"parentSolutionIndexInTick")==uint.MaxValue&&Num(j,"parentScore")==uint.MaxValue&&j.TryGetProperty("parentAnnHex",out var ann)&&ann.ValueKind==JsonValueKind.Null,"Not observed root contract");
  var identity=Str(j,"computorId");Need(Regex.IsMatch(identity,@"\A[A-Z]{60}\z"),"Invalid computor identity");
  var job=Str(j,"jobId");Need(job.Length is >0 and <=256,"Invalid job ID");
  uint anchor=Num(j,"anchorTick"),threshold=Num(j,"threshold");
  Need(anchor>0&&threshold is >0 and <=8760,"Invalid anchor or threshold");
  return new(identity,anchor,threshold,Hash(j,"seed"),Hash(j,"anchorDigest"),Hash(ack,"topologyHash"),Hash(ack,"dataHash"));
 }
 static byte[] Pack(RootInput job,byte[] context,byte[] tickData,byte[] now,byte[] task){
  Need(context.Length==120&&tickData.Length==TickBytes&&now.Length==16&&task.Length is >=8780 and <=8948,"RPC ABI");
  uint current=U32(now,4),initial=U32(now,12),fresh=U32(context,100);
  ushort epoch=U16(now,2);
  Need(epoch>0&&epoch==U16(context,116)&&initial<=job.Anchor&&current>=job.Anchor&&fresh>0&&current-job.Anchor<fresh,"Stale epoch or anchor");
  Need(job.Seed.AsSpan().SequenceEqual(context.AsSpan(0,32))&&job.Topology.AsSpan().SequenceEqual(context.AsSpan(32,32))&&job.DataHash.AsSpan().SequenceEqual(context.AsSpan(64,32)),"Pool context mismatch");
  Need(U16(tickData,0)<676&&U16(tickData,2)==epoch&&U32(tickData,4)==job.Anchor,"TickData mismatch");
  uint limit=U32(task,16);
  Need(U32(task,0)>=job.Anchor&&U32(task,4)==job.Anchor&&U16(task,8)==epoch&&task[10]==1&&limit<=168&&task.Length==8780+limit,"Task mismatch");
  Need(!task.Skip(20).Any(x=>x>1),"Target trits invalid");
  // Native tool rechecks all fields, identity checksum, K12(anchor+TickData),
  // K12(first frame), and native scorer ABI before generating any request.
  using var m=new MemoryStream();using var w=new BinaryWriter(m);
  w.Write(Encoding.ASCII.GetBytes("HSROOT01"));w.Write(Encoding.ASCII.GetBytes(job.Computor));
  w.Write(job.Anchor);w.Write(job.Threshold);w.Write(job.Seed);w.Write(job.AnchorDigest);w.Write(job.Topology);w.Write(job.DataHash);
  w.Write(context);w.Write(tickData);w.Write(now);w.Write(task);w.Flush();
  return m.ToArray();
 }
 static async Task<byte[]> Ask(NetworkStream stream,byte request,byte response,byte[] payload,int cap,CancellationToken parent,uint? anchor=null,ushort epoch=0){
  using var deadline=CancellationTokenSource.CreateLinkedTokenSource(parent);deadline.CancelAfter(TimeSpan.FromSeconds(5));var ct=deadline.Token;
  byte[] head=new byte[8+payload.Length];uint n=(uint)head.Length;
  head[0]=(byte)n;head[1]=(byte)(n>>8);head[2]=(byte)(n>>16);head[3]=request;
  uint tag=(uint)RandomNumberGenerator.GetInt32(1,int.MaxValue);BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(4),tag);payload.CopyTo(head,8);
  await stream.WriteAsync(head,ct);
  int traffic=0;var h=new byte[8];
  while(traffic<MaxTraffic){
   await stream.ReadExactlyAsync(h,ct);
   int len=h[0]|(h[1]<<8)|(h[2]<<16);
   Need(len>=8&&len<=MaxFrame&&traffic+len<=MaxTraffic,"RPC frame length");
   traffic+=len;var body=new byte[len-8];await stream.ReadExactlyAsync(body,ct);
   uint echo=U32(h,4);
   if(h[3]==35&&echo==tag&&body.Length==0)throw new InvalidDataException("Node has no requested payload");
   if(h[3]!=response)continue;
   if(anchor.HasValue){
    if(body.Length==TickBytes&&U16(body,2)==epoch&&U32(body,4)==anchor.Value)return body;
    if(echo==tag)throw new InvalidDataException("Unexpected TickData");
   }else if(echo==tag){Need(body.Length<=cap,"RPC response too large");return body;}
  }
  throw new InvalidDataException("RPC traffic budget");
 }
 static byte[] AnchorBytes(uint a){var b=new byte[4];BinaryPrimitives.WriteUInt32LittleEndian(b,a);return b;}
 internal static async Task<byte[]> Fetch(RootInput job,CancellationToken ct){
  // Fixed public peers; no job-controlled destinations.
  foreach(string peer in new[]{"82.197.173.130","5.39.222.64","82.197.173.129"}){
   ct.ThrowIfCancellationRequested();
   try{
    using var tcp=new TcpClient();using var connect=CancellationTokenSource.CreateLinkedTokenSource(ct);connect.CancelAfter(4000);
    await tcp.ConnectAsync(peer,21841,connect.Token);using var s=tcp.GetStream();
    var before=await Ask(s,27,28,Array.Empty<byte>(),16,ct);
    Need(before.Length==16,"Tick info ABI");
    var context=await Ask(s,76,77,Array.Empty<byte>(),120,ct);
    Need(context.Length==120,"Context ABI");
    uint now=U32(before,4),fresh=U32(context,100);
    Need(U16(before,2)==U16(context,116)&&U32(before,12)<=job.Anchor&&now>=job.Anchor&&fresh>0&&now-job.Anchor<fresh,"Stale job");
    var td=await Ask(s,16,8,AnchorBytes(job.Anchor),TickBytes,ct,job.Anchor,U16(before,2));
    var task=await Ask(s,80,81,AnchorBytes(job.Anchor),8948,ct);
    var after=await Ask(s,27,28,Array.Empty<byte>(),16,ct);
    Need(after.Length==16&&U32(after,4)>=now&&U16(after,2)==U16(before,2)&&U32(after,12)==U32(before,12),"Epoch changed during capture");
    return Pack(job,context,td,after,task);
   }catch(Exception e) when(e is IOException or SocketException or InvalidDataException or OperationCanceledException){ct.ThrowIfCancellationRequested();}
  }
  throw new InvalidDataException("No matching public anchor context");
 }
 internal static bool SelfTest(){
  string h=new('a',64),i=new('B',60);
  using var ack=JsonDocument.Parse(JsonSerializer.Serialize(new{id=1,result=true,protocolVersion=3,dataHash=h,topologyHash=h}));
  using var j=JsonDocument.Parse(JsonSerializer.Serialize(new{id=7,jobId="fixture",computorId=i,seed=h,anchorDigest=h,depth=1,parentTick=0,parentSolutionIndexInTick=uint.MaxValue,parentScore=uint.MaxValue,parentAnnHex=(string?)null,anchorTick=100,threshold=4350}));
  var job=Parse(ack.RootElement,j.RootElement);
  byte[] ec=new byte[120],td=new byte[TickBytes],now=new byte[16],task=new byte[8780];
  job.Seed.CopyTo(ec,0);job.Topology.CopyTo(ec,32);job.DataHash.CopyTo(ec,64);
  BinaryPrimitives.WriteUInt32LittleEndian(ec.AsSpan(100),15000);ec[116]=241;
  td[2]=241;td[4]=100;now[2]=241;now[4]=101;now[12]=99;
  task[0]=101;task[4]=100;task[8]=241;task[10]=1;
  var capsule=Pack(job,ec,td,now,task);
  if(capsule.Length!=8+60+8+128+120+TickBytes+16+8780||Encoding.ASCII.GetString(capsule,0,8)!="HSROOT01")return false;
  try{ec[0]^=1;Pack(job,ec,td,now,task);return false;}catch(InvalidDataException){}
  return true;
 }
}
