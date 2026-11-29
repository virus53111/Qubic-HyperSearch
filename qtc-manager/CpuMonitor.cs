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
    internal record Snapshot(decimal? Cpu,decimal Gpu,decimal GpuWatts,DateTimeOffset At,bool CpuRequired,DateTimeOffset? Deadline);
    internal static string FilePath(string profile)=>Path.Combine(profile,"temperatures.json");
    internal static void Write(string profile,decimal? cpu,Program.Gpu gpu,bool required,DateTimeOffset? deadline){
        Directory.CreateDirectory(profile);string target=FilePath(profile),temp=target+".tmp";
        File.WriteAllText(temp,JsonSerializer.Serialize(new Snapshot(cpu,gpu.Temp,gpu.Watts,DateTimeOffset.UtcNow,required,deadline)));File.Move(temp,target,true);
    }
    internal static Snapshot? Latest(string profile){
        try{var s=JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(FilePath(profile)));if(s==null||DateTimeOffset.UtcNow-s.At>TimeSpan.FromSeconds(12)||s.At>DateTimeOffset.UtcNow.AddSeconds(1)||(s.CpuRequired&&!Safe(s.Cpu,false))||(s.Cpu.HasValue&&!Safe(s.Cpu,false))||(!s.CpuRequired&&(!s.Deadline.HasValue||DateTimeOffset.UtcNow>=s.Deadline.Value))||s.Gpu>=75||s.GpuWatts>125)return null;return s;}catch{return null;}
    }
    internal static bool SelfTest()=>ValidTemperature("/intelcpu/0/temperature/1","Temperature",61.5f)==61.5m&&ValidTemperature("/nvidiagpu/0/temperature/0","Temperature",61.5f)==null&&ValidTemperature("/intelcpu/0/temperature/1","Load",61.5f)==null&&!Safe(null,false)&&!Safe(85,false)&&!Safe(76,true)&&Safe(75,true);
}
internal sealed partial class Manager
{
    readonly Label cpuTelemetry=new(){AutoSize=true,ForeColor=Ink,Margin=new Padding(8,5,8,5),Text="CPU: температура неизвестна"};
    readonly ComboBox traiMode=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=185};
    bool cpuReading;
    async Task<decimal?> RefreshCpu(){
        if(cpuReading)return null;cpuReading=true;
        try{var v=await CpuMonitor.ReadAsync();if(!IsDisposed)cpuTelemetry.Text=v.HasValue?$"CPU: {v.Value:0.0} °C":"CPU: нет датчика · ограниченный режим TRAI";return v;}finally{cpuReading=false;}
    }
    void BuildTraiMode(FlowLayoutPanel panel){
        traiMode.Items.AddRange(new object[]{"CPU · WASM","GPU · WebGPU","CPU + GPU · HYBRID"});traiMode.SelectedIndex=0;
        panel.Controls.Add(traiMode);panel.Controls.Add(cpuTelemetry);
    }
}