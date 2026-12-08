using System.Diagnostics;
using System.Security.Cryptography;
namespace Cratebase.Analysis;

/// <summary>Pinned, app-private beat-model dependencies. Reuses a healthy private
/// PyTorch runtime, never the machine's Python installation or global packages.</summary>
public sealed class ManagedRhythmRuntime(string dataDirectory,string ffmpeg)
{
    private static readonly SemaphoreSlim Gate=new(1,1);
    private string DirectoryPath=>Path.Combine(dataDirectory,"beat-runtime");
    internal static string? Python(string data)=>new[]{Path.Combine(data,"traktor-lab","cuda-python","Scripts","python.exe"),Path.Combine(data,"stem-runtime","environment","Scripts","python.exe"),Path.Combine(data,"traktor-lab","cpu-python","Scripts","python.exe"),Path.Combine(data,"traktor-lab","directml-python","Scripts","python.exe")}.FirstOrDefault(StemVocalProbe.HealthyPython);
    public bool Installed=>Python(dataDirectory)!=null&&File.Exists(Path.Combine(DirectoryPath,"ready-v1"));
    public async Task InstallAsync(IProgress<string>? progress,CancellationToken ct)
    {
        await Gate.WaitAsync(ct);try
        {
            var packagesReady=Installed;Directory.CreateDirectory(DirectoryPath);
            if(Python(dataDirectory)==null)await new ManagedStemGenerator(Path.Combine(dataDirectory,"stem-runtime"),ffmpeg).InstallAsync(progress,ct);
            var python=Python(dataDirectory)??throw new IOException("Private PyTorch-Laufzeit nicht verfügbar.");
            var uv=new[]{Path.Combine(dataDirectory,"bootstrap","uv","uv.exe"),Path.Combine(dataDirectory,"stem-runtime","uv","uv.exe")}.FirstOrDefault(File.Exists)??throw new IOException("Privates Laufzeit-Setup fehlt.");
            progress?.Report("Beat-/Downbeat-Analyse: private Pakete werden eingerichtet …");
            var packages=Path.Combine(DirectoryPath,"packages");
            if(!packagesReady)await Run(uv,["--no-config","pip","install","--python",python,"--target",packages,"--no-deps","--reinstall","beat-this==1.1.0","rotary-embedding-torch==0.8.9","soxr==0.5.0.post1","einops==0.8.1"],packages,ct);
            var models=Path.Combine(DirectoryPath,"models","hub","checkpoints");Directory.CreateDirectory(models);
            foreach(var (name,hash) in new[]{("final0","8C328B45F59D8DD3DFF219253FF6A8D6482BE57D0133A29140E2FEBBF8EB8331"),("small0","6074BE2C4D490C5F6101FCC374A1EC72AE93456E23BB6019783B849F5DC7D47B")})
            {
                var target=Path.Combine(models,"beat_this-"+name+".ckpt");
                async Task<bool> Valid(string file){if(!File.Exists(file))return false;await using var input=File.OpenRead(file);return Convert.ToHexString(await SHA256.HashDataAsync(input,ct))==hash;}
                if(await Valid(target))continue;progress?.Report("Beat-Modell "+name+" wird geladen …");
                var temporary=target+"."+Guid.NewGuid().ToString("N")+".partial";
                try{using var client=new HttpClient{Timeout=TimeSpan.FromMinutes(5)};await using(var input=await client.GetStreamAsync("https://cloud.cp.jku.at/public.php/dav/files/7ik4RrBKTS273gp/"+name+".ckpt",ct))await using(var output=File.Create(temporary))await input.CopyToAsync(output,ct);if(!await Valid(temporary))throw new IOException("SHA-256-Prüfung des Beat-Modells fehlgeschlagen.");File.Move(temporary,target,true);}finally{if(File.Exists(temporary))File.Delete(temporary);}
            }
            try{await Run(python,["-c","from beat_this.inference import Audio2Frames; import soxr; print('Beat runtime ready')"],packages,ct);}
            catch(IOException){var marker=Path.Combine(DirectoryPath,"ready-v1");if(File.Exists(marker))File.Delete(marker);throw;}
            await File.WriteAllTextAsync(Path.Combine(DirectoryPath,"ready-v1"),"beat-this 1.1.0 / final0 + small0",ct);progress?.Report("Lokale Beat-/Downbeat-Analyse ist eingerichtet.");
        }
        finally{Gate.Release();}
    }
    private static async Task Run(string executable,string[] args,string packages,CancellationToken ct)
    {
        var info=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var arg in args)info.ArgumentList.Add(arg);info.Environment["PYTHONPATH"]=packages;info.Environment["PYTHONUTF8"]="1";
        using var process=Process.Start(info)??throw new IOException("Beat-Laufzeit konnte nicht eingerichtet werden.");using var cancel=ct.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}});
        var output=process.StandardOutput.ReadToEndAsync();var errors=process.StandardError.ReadToEndAsync();try{await process.WaitForExitAsync(ct);await output;var message=await errors;if(process.ExitCode!=0)throw new IOException("Beat-Setup: "+message[^Math.Min(1000,message.Length)..]);}finally{if(!process.HasExited){process.Kill(true);await process.WaitForExitAsync(CancellationToken.None);}}
    }
}
