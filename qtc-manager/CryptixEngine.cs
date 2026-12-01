using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Forms;

// Experimental CPAY adapter: reviewed upstream v0.2.10, fixed SHA-256, explicit local start.
// CPU/OpenCL disabled because existing controller only monitors one NVIDIA GPU.
// No arbitrary commands, background restart, overclocking or remote control.
internal static class CryptixEngine
{
    internal const string Url="https://github.com/cryptix-network/cryptix-miner/releases/download/v0.2.10/cryptix-miner-win64-v-0-2-10.zip";
    internal const string Hash="099008ebdd06647941ab6639b491ab89ef35045b6c3ec8fa4e9c344d44d7592b";
    internal const long Size=8153061;
    internal const string FileName="cryptix-miner.exe";
    internal const string Pool="stratum+tcp://stratum.cryptix-network.org:13094";
    internal static bool ValidAddress(string address)=>Regex.IsMatch(address,@"\Acryptix:[a-z0-9]{40,100}\z");
    internal static string[] Args(string address)
    {
        if(!ValidAddress(address))throw new ArgumentException("Введите публичный CPAY-адрес cryptix:….");
        return new[]{"-s",Pool,"--mining-address",address,"--threads","0","--opencl-disable","--cuda-device","0"};
    }
    internal static decimal? ParseRate(string line)
    {
        var m=Regex.Match(line,@"Current hashrate is\s+([0-9]+(?:\.[0-9]+)?)\s+([KMG T]?hash/s)\b",RegexOptions.CultureInvariant);
        if(!m.Success||!decimal.TryParse(m.Groups[1].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var n)||n<0)return null;
        decimal mul=m.Groups[2].Value switch{"hash/s"=>0.000001m,"Khash/s"=>0.001m,"Mhash/s"=>1m,"Ghash/s"=>1000m,"Thash/s"=>1000000m,_=>0m};
        if(mul<=0||n>1000000m/mul)return null;
        return n*mul;
    }
    internal static string Extract(Stream stream,string folder,string fileName=FileName)
    {
        var root=Path.GetFullPath(folder)+Path.DirectorySeparatorChar;
        Directory.CreateDirectory(root);
        using var zip=new ZipArchive(stream,ZipArchiveMode.Read,true);
        if(zip.Entries.Count==0||zip.Entries.Count>512)throw new IOException("Недопустимый архив.");
        long total=0;string? executable=null;
        foreach(var entry in zip.Entries)
        {
            // Validate Windows path syntax before extraction, including ADS and absolute paths.
            var name=entry.FullName.Replace('\\','/');
            if(name.StartsWith('/')||name.Contains(':')||name.Split('/').Any(s=>s==".."||s=="."))throw new IOException("Недопустимый путь ZIP.");
            var target=Path.GetFullPath(Path.Combine(root,name));
            if(!target.StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new IOException("Выход за каталог ZIP.");
            if(name.EndsWith('/')){Directory.CreateDirectory(target);continue;}
            if(entry.Length<0||entry.Length>100_000_000||total>200_000_000-entry.Length)throw new IOException("Архив слишком большой.");
            total+=entry.Length;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using(var src=entry.Open())using(var dst=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                var buffer=new byte[65536];long length=0;int read;
                while((read=src.Read(buffer,0,buffer.Length))>0){length+=read;if(length>entry.Length)throw new IOException("Некорректный ZIP.");dst.Write(buffer,0,read);}
                if(length!=entry.Length)throw new IOException("Неполный ZIP.");
            }
            if(Path.GetFileName(target).Equals(fileName,StringComparison.OrdinalIgnoreCase))
            {if(executable!=null)throw new IOException("Несколько исполняемых файлов.");executable=target;}
        }
        return executable??throw new IOException("Официальный архив не содержит ожидаемый исполняемый файл.");
    }
    internal static bool SelfTest()
    {
        if(!ValidAddress("cryptix:"+new string('q',61))||ValidAddress("cryptix:abc;cmd")||Args("cryptix:"+new string('q',61))[1]!=Pool||ParseRate("INFO Current hashrate is 1.50 Ghash/s")!=1500m||ParseRate("Device 0: 1.50 Ghash/s")!=null)return false;
        string folder=Path.Combine(Path.GetTempPath(),"hypersearch-cpay-test-"+Guid.NewGuid().ToString("N"));
        try{
            using var mem=new MemoryStream();
            using(var zip=new ZipArchive(mem,ZipArchiveMode.Create,true)){using var w=zip.CreateEntry("bin/cryptix-miner.exe").Open();w.WriteByte(42);}
            mem.Position=0;var exe=Extract(mem,folder);if(File.ReadAllBytes(exe).Single()!=42)return false;
            using var bad=new MemoryStream();using(var zip=new ZipArchive(bad,ZipArchiveMode.Create,true)){using var w=zip.CreateEntry("../escape.exe").Open();w.WriteByte(42);}
            bad.Position=0;try{Extract(bad,folder);return false;}catch(IOException){}
            return true;
        }finally{try{Directory.Delete(folder,true);}catch{}}
    }
}
internal sealed partial class Manager
{
    string activeCoin="QTC";
    string? cryptixRunFolder;
    void CleanCryptixFolder(){if(cryptixRunFolder is string folder){cryptixRunFolder=null;try{Directory.Delete(folder,true);}catch{}}}
    async Task<string> PrepareCryptix()
    {
        string cache=Path.Combine(dir,"cryptix-v0.2.10");Directory.CreateDirectory(cache);
        string archive=Path.Combine(cache,"official.zip");
        if(!File.Exists(archive)){
            string temp=Path.Combine(cache,"download-"+Guid.NewGuid().ToString("N")+".tmp");
            try{await VerifiedDownloads.DownloadAsync(CryptixEngine.Url,temp,CryptixEngine.Hash,20_000_000,CryptixEngine.Size,p=>state.Text=p);File.Move(temp,archive,false);}
            finally{try{File.Delete(temp);}catch{}}
        }
        using var cancel=new CancellationTokenSource(30_000);
        await using var stream=new FileStream(archive,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length!=CryptixEngine.Size||!Convert.ToHexString(await SHA256.HashDataAsync(stream,cancel.Token)).Equals(CryptixEngine.Hash,StringComparison.OrdinalIgnoreCase))
            throw new IOException("SHA-256 архива CPAY не совпадает. Запуск запрещён.");
        stream.Position=0;
        cryptixRunFolder=Path.Combine(cache,"run-"+Guid.NewGuid().ToString("N"));
        return CryptixEngine.Extract(stream,cryptixRunFolder);
    }
    async Task StartCryptix(string address)
    {
        if(busy||miner!=null){MessageBox.Show(this,"Сначала останови текущий майнер.");return;}
        busy=true;SetControls(false);
        try{
            var args=CryptixEngine.Args(address);
            foreach(var name in new[]{Path.GetFileNameWithoutExtension(Program.EngineName),"cryptix-miner"})
                foreach(var p in Process.GetProcessesByName(name)){p.Dispose();throw new InvalidOperationException("Другой майнер уже работает.");}
            var g=await ReadGpu();ShowGpu(g);
            if(!Program.Safe(g,true))throw new InvalidOperationException("Требуется одна NVIDIA GPU с драйвером 580+, лимитом ≤110 Вт, температурой ≤60 °C.");
            if(MessageBox.Show(this,"CPAY CUDA (проверен на RTX 3060): запустить на этом ПК?\nПолучатель: "+address+"\nПул Cryptix PPLNS, комиссия пула 1%, возможны дополнительные комиссии. При первом запуске загрузится официальный архив 0.2.10, проверяемый SHA-256. CPU и OpenCL отключены. Закрой другие майнеры. СТОП и температурная защита сохранены. Доход не гарантирован.","Подтверждение CPAY",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            state.Text="Проверка официального ядра CPAY…";
            string exe=await PrepareCryptix();
            g=await ReadGpu();ShowGpu(g);if(!Program.Safe(g,true))throw new IOException("Условия безопасного старта изменились.");
            var psi=new ProcessStartInfo(exe){WorkingDirectory=Path.GetDirectoryName(exe)!,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in args)psi.ArgumentList.Add(arg);
            activeCoin="CPAY";cpayShares=null;job=new LifetimeJob();var process=new Process{StartInfo=psi};
            process.OutputDataReceived+=(_,e)=>{if(e.Data!=null)Add(e.Data);};
            process.ErrorDataReceived+=(_,e)=>{if(e.Data!=null)Add(e.Data);};
            try{if(!process.Start())throw new IOException("Не удалось запустить CPAY.");miner=process;job.Add(process);}
            catch{try{if(!process.HasExited)process.Kill(true);}catch{}if(miner==null)process.Dispose();throw;}
            ResetSessionMetrics();SetMetric(4,"—");SetMetric(5,"—");displayTimer.Start();
            process.BeginOutputReadLine();process.BeginErrorReadLine();
            state.Text="Майнинг CPAY · CUDA";Add("Архив SHA-256 проверен; получатель "+address);
            timer.Start();
        }catch(Exception e){Add("CPAY: "+e.Message+". Не отключайте защиту Windows.");StopMining("Запуск CPAY отменён.");}
        finally{busy=false;SetControls(miner!=null);}
    }
}