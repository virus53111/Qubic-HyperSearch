using System.Management;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Drawing;

// Read only a CPU temperature from an existing LibreHardwareMonitor WMI provider.
// No driver installation, elevated process or ACPI thermal-zone guess.
internal static class CpuMonitor
{
    internal static decimal? ValidTemperature(string? identifier,string? type,object? value){
        if(type!="Temperature"||identifier==null||!Regex.IsMatch(identifier,@"^/(intelcpu|amdcpu|amd17cpu|amd19cpu|amd0fcpu|amd10cpu|amd15cpu)/\d+/temperature/\d+$",RegexOptions.IgnoreCase)||value==null)return null;
        try{var n=Convert.ToDecimal(value,CultureInfo.InvariantCulture);return n>=5&&n<=125?n:null;}catch{return null;}
    }
    static decimal? Read(){
        try{
            var processes=Process.GetProcessesByName("LibreHardwareMonitor");
            try{if(processes.Length==0)return null;}finally{foreach(var p in processes)p.Dispose();}
            using var s=new ManagementObjectSearcher(@"root\LibreHardwareMonitor","SELECT Identifier,SensorType,Value FROM Sensor");
            s.Options.Timeout=TimeSpan.FromSeconds(2);
            using var rows=s.Get();decimal? max=null;
            foreach(ManagementObject row in rows){using(row){var v=ValidTemperature(row["Identifier"] as string,row["SensorType"] as string,row["Value"]);if(v.HasValue)max=max.HasValue?Math.Max(max.Value,v.Value):v;}}
            return max;
        }catch{return null;}
    }
    static readonly object gate=new();
    static Task<decimal?>? pending;
    internal static async Task<decimal?> ReadAsync(){
        Task<decimal?> work;lock(gate){if(pending==null||pending.IsCompleted)pending=Task.Run(Read);work=pending;}
        return await Task.WhenAny(work,Task.Delay(3000))==work?await work:null;
    }
    internal static bool Safe(decimal? t,bool starting)=>t.HasValue&&(starting?t.Value<=75:t.Value<85);
    internal record Snapshot(decimal? Cpu,decimal Gpu,decimal GpuWatts,DateTimeOffset At,bool CpuRequired);
    internal static string FilePath(string profile)=>Path.Combine(profile,"temperatures.json");
    internal static string ExitPath(string profile)=>Path.Combine(profile,"exit-reason.txt");
    internal static void RecordExit(string profile,string reason){
        try{File.WriteAllText(ExitPath(profile),reason);}catch{}
    }
    internal static bool FreshSafe(Snapshot? s,DateTimeOffset now)=>s!=null&&now-s.At<=TimeSpan.FromSeconds(12)&&s.At<=now.AddSeconds(1)&&(!s.CpuRequired||Safe(s.Cpu,false))&&(!s.Cpu.HasValue||Safe(s.Cpu,false))&&s.Gpu>=0&&s.Gpu<75&&s.GpuWatts>=0&&s.GpuWatts<=125;
    // Allow atomic replacement while another process reads; retry only within the existing freshness budget.
    internal static async Task WriteAsync(string profile,decimal? cpu,Program.Gpu gpu,bool required,DateTimeOffset measuredAt){
        Directory.CreateDirectory(profile);string target=FilePath(profile),temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(temp,JsonSerializer.Serialize(new Snapshot(cpu,gpu.Temp,gpu.Watts,measuredAt,required)));
            for(int i=0;;i++){
                try{File.Move(temp,target,true);return;}
                catch(IOException) when(i<2){await Task.Delay(100);}
            }
        }finally{try{File.Delete(temp);}catch{}}
    }
    internal static Snapshot? Latest(string profile){
        using var stream=new FileStream(FilePath(profile),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        return JsonSerializer.Deserialize<Snapshot>(stream);
    }
    internal static bool SnapshotTest(){
        var now=DateTimeOffset.UtcNow;
        var s=new Snapshot(null,40,17,now,false);
        return FreshSafe(s,now)&&!FreshSafe(s,now.AddSeconds(13))&&!FreshSafe(s with{Gpu=75},now)&&!FreshSafe(s with{GpuWatts=126},now)&&!FreshSafe(s with{CpuRequired=true},now)&&!FreshSafe(s with{Cpu=85},now)&&FreshSafe(s with{Cpu=60,CpuRequired=true},now);
    }
    internal static bool SelfTest()=>ValidTemperature("/intelcpu/0/temperature/1","Temperature",61.5f)==61.5m&&ValidTemperature("/nvidiagpu/0/temperature/0","Temperature",61.5f)==null&&ValidTemperature("/intelcpu/0/temperature/1","Load",61.5f)==null&&!Safe(null,false)&&!Safe(85,false)&&!Safe(76,true)&&Safe(75,true)&&SnapshotTest();
}
internal sealed partial class Manager
{
    readonly Label cpuTelemetry=new(){AutoSize=true,ForeColor=Ink,Margin=new Padding(8,5,8,5),Text="CPU: температура неизвестна"};
    readonly ComboBox traiMode=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=185};
    bool cpuReading;
    async Task<decimal?> RefreshCpu(){
        if(cpuReading)return null;cpuReading=true;
        try{var v=await CpuMonitor.ReadAsync();if(!IsDisposed)cpuTelemetry.Text=v.HasValue?$"CPU: {v.Value:0.0} °C":"CPU: нет датчика · лимит 50% нагрузки TRAI";return v;}finally{cpuReading=false;}
    }
    void BuildTraiMode(FlowLayoutPanel panel){
        traiMode.Items.AddRange(new object[]{"CPU · WASM","GPU · WebGPU","CPU + GPU · HYBRID"});traiMode.SelectedIndex=0;traiMode.SelectedIndexChanged+=(_,_)=>RefreshCoinControls();
        panel.Controls.Add(traiMode);panel.Controls.Add(cpuTelemetry);
    }
}