using System.IO.MemoryMappedFiles;
using System.Text;
using System.Text.Json;
using System.Threading;

// Session-scoped local shared memory, no replaceable files or browser APIs.
// Parent is the sole snapshot writer. Child writes only an exit reason.
internal sealed class TraiTelemetryChannel : IDisposable
{
    const int Slot=4096;
    readonly MemoryMappedFile map;
    readonly Mutex mutex;
    readonly MemoryMappedViewAccessor view;
    static string Name(string session){
        if(!Guid.TryParseExact(session,"N",out _))throw new ArgumentException("Invalid TRAI session");
        return @"Local\HyperSearchTrai-"+session;
    }
    TraiTelemetryChannel(MemoryMappedFile m,Mutex gate){
        map=m;mutex=gate;
        try{view=map.CreateViewAccessor(0,Slot*2,MemoryMappedFileAccess.ReadWrite);}
        catch{mutex.Dispose();map.Dispose();throw;}
    }
    internal static TraiTelemetryChannel Create(string session){
        var name=Name(session);var m=MemoryMappedFile.CreateNew(name,Slot*2);
        Mutex gate;
        try{gate=new Mutex(false,name+"-gate");}catch{m.Dispose();throw;}
        return new TraiTelemetryChannel(m,gate);
    }
    internal static TraiTelemetryChannel Open(string session){
        var name=Name(session);var m=MemoryMappedFile.OpenExisting(name,MemoryMappedFileRights.ReadWrite);
        Mutex gate;
        try{gate=Mutex.OpenExisting(name+"-gate");}catch{m.Dispose();throw;}
        return new TraiTelemetryChannel(m,gate);
    }
    T Locked<T>(Func<T> action){
        bool acquired=false;
        try{
            try{acquired=mutex.WaitOne(150);}
            catch(AbandonedMutexException){acquired=true;throw new IOException("TRAI IPC mutex abandoned.");}
            if(!acquired)throw new TimeoutException("TRAI IPC busy.");
            return action();
        }finally{if(acquired)mutex.ReleaseMutex();}
    }
    void Put(int offset,byte[] data){
        if(data.Length>=Slot-4)throw new ArgumentException("TRAI IPC payload too large.");
        Locked(()=>{view.Write(offset,0);view.WriteArray(offset+4,data,0,data.Length);view.Write(offset,data.Length);return true;});
    }
    byte[]? Get(int offset)=>Locked<byte[]?>(()=>{
        int n=view.ReadInt32(offset);if(n==0)return null;if(n<0||n>=Slot-4)throw new IOException("Invalid TRAI IPC length.");
        var data=new byte[n];view.ReadArray(offset+4,data,0,n);return data;
    });
    internal void Write(decimal? cpu,Program.Gpu gpu,bool required,DateTimeOffset measuredAt){
        var snapshot=new CpuMonitor.Snapshot(cpu,gpu.Temp,gpu.Watts,measuredAt,required);
        if(!CpuMonitor.FreshSafe(snapshot,DateTimeOffset.UtcNow)||!Program.Safe(gpu,false))throw new IOException("Unsafe or stale TRAI telemetry.");
        Put(0,JsonSerializer.SerializeToUtf8Bytes(snapshot));
    }
    internal CpuMonitor.Snapshot? Latest(){var bytes=Get(0);return bytes==null?null:JsonSerializer.Deserialize<CpuMonitor.Snapshot>(bytes);}
    internal void RecordExit(string reason){try{Put(Slot,Encoding.UTF8.GetBytes(reason.Length>500?reason.Substring(0,500):reason));}catch{}}
    internal string? ExitReason(){var bytes=Get(Slot);return bytes==null?null:Encoding.UTF8.GetString(bytes);}
    public void Dispose(){view.Dispose();mutex.Dispose();map.Dispose();}
    internal static bool SelfTest(){
        try{
            string session=Guid.NewGuid().ToString("N");using var parent=Create(session);using var child=Open(session);
            if(child.Latest()!=null)return false;
            var now=DateTimeOffset.UtcNow;var gpu=new Program.Gpu(40,17,100,581,"test");
            for(int i=0;i<100;i++){parent.Write(null,gpu with{Watts=17+i/10m},false,now);var s=child.Latest();if(s==null||s.GpuWatts!=17+i/10m||s.At!=now)return false;}
            child.RecordExit("test exit");if(parent.ExitReason()!="test exit")return false;
            try{parent.Write(null,gpu with{Temp=75},false,now);return false;}catch(IOException){}
            return CpuMonitor.FreshSafe(child.Latest(),now)&&!CpuMonitor.FreshSafe(child.Latest(),now.AddSeconds(13));
        }catch{return false;}
    }
}
