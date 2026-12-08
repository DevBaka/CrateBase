using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Cratebase.Analysis;

/// <summary>Cached per-track beat/downbeat inference, isolated from the player and UI threads.</summary>
public sealed class TrackRhythmProbe(string dataDirectory,string ffmpeg)
{
    private static readonly SemaphoreSlim Gate=new(1,1);
    private string Runtime=>Path.Combine(dataDirectory,"beat-runtime");
    private string Model=>Path.Combine(Runtime,"models","hub","checkpoints","beat_this-final0.ckpt");
    private string? Python=>ManagedRhythmRuntime.Python(dataDirectory);
    public bool Available=>Python!=null&&File.Exists(Model)&&File.Exists(Path.Combine(Runtime,"packages","beat_this","inference.py"));
    public async Task<TrackRhythm> AnalyzeAsync(string source,CancellationToken ct)
    {
        if(!Available)throw new IOException("Lokale Beat-/Downbeat-Laufzeit fehlt.");
        var file=new FileInfo(source);var identity=(file.Length,file.LastWriteTimeUtc);var cache=Path.Combine(Runtime,"analysis");Directory.CreateDirectory(cache);
        var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"rhythm-v1-final0|{file.FullName}|{identity.Length}|{identity.LastWriteTimeUtc.Ticks}")));
        var output=Path.Combine(cache,key+".json");
        async Task<TrackRhythm> Read(string path)
        {
            var report=JsonSerializer.Deserialize<TrackRhythm>(await File.ReadAllTextAsync(path,ct),new JsonSerializerOptions(JsonSerializerDefaults.Web))??throw new IOException("Beat-Bericht fehlt.");
            if(report.Version!=1||report.BeatsMs is null||report.DownbeatsMs is null||report.BeatConfidence is null||report.DownbeatConfidence is null||report.BeatsMs.Length!=report.BeatConfidence.Length||report.DownbeatsMs.Length!=report.DownbeatConfidence.Length||!double.IsFinite(report.DurationMs)||report.DurationMs is <=0 or >3600000||report.BeatsMs.Length>30000||report.DownbeatsMs.Length>30000||report.BeatsMs.Concat(report.DownbeatsMs).Any(t=>!double.IsFinite(t)||t<0||t>report.DurationMs)||report.BeatConfidence.Concat(report.DownbeatConfidence).Any(t=>!double.IsFinite(t)||t is <0 or >1)||!report.BeatsMs.SequenceEqual(report.BeatsMs.Order())||!report.DownbeatsMs.SequenceEqual(report.DownbeatsMs.Order()))throw new IOException("Ungültiger Beat-Bericht.");
            return report;
        }
        async Task<TrackRhythm?> Cached(){try{return File.Exists(output)?await Read(output):null;}catch(Exception ex) when(ex is IOException or JsonException){return null;}}
        if(await Cached() is {} cached)return cached;
        await Gate.WaitAsync(ct);var job=Path.Combine(Runtime,"jobs",Guid.NewGuid().ToString("N"));
        try
        {
            if(await Cached() is {} existing)return existing;Directory.CreateDirectory(job);
            var audio=Path.Combine(job,"audio.wav");
            await TransitionRenderer.RunAsync(ffmpeg,["-nostdin","-v","error","-y","-i",source,"-vn","-ac","1","-ar","22050","-t","3600","-c:a","pcm_f32le",audio],ct);
            var script=Path.Combine(job,"beat_probe.py");
            await using(var input=typeof(TrackRhythmProbe).Assembly.GetManifestResourceStream("Cratebase.Analysis.Scripts.beat_probe.py")!)await using(var target=File.Create(script))await input.CopyToAsync(target,ct);
            var resultPath=Path.Combine(job,"report.json");
            var request=Path.Combine(job,"request.json");await File.WriteAllTextAsync(request,JsonSerializer.Serialize(new{model=Model,smallModel=Path.Combine(Runtime,"models","hub","checkpoints","beat_this-small0.ckpt"),files=new[]{new{audio,report=resultPath}}}),ct);
            var start=new ProcessStartInfo(Python!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};start.ArgumentList.Add(script);start.ArgumentList.Add(request);
            start.Environment["PYTHONPATH"]=Path.Combine(Runtime,"packages");start.Environment["PYTHONUTF8"]="1";start.Environment["OMP_NUM_THREADS"]="4";
            using var process=Process.Start(start)??throw new IOException("Beat-Analyse konnte nicht starten.");
            try{process.PriorityClass=ProcessPriorityClass.BelowNormal;}catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
            using var cancel=ct.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}});
            var error=process.StandardError.ReadToEndAsync();var stdout=process.StandardOutput.ReadToEndAsync();
            try{await process.WaitForExitAsync(ct);await stdout;if(process.ExitCode!=0){var message=await error;throw new IOException("Beat-Analyse: "+message[^Math.Min(600,message.Length)..]);}var result=await Read(resultPath);file.Refresh();if((file.Length,file.LastWriteTimeUtc)!=identity)throw new IOException("Audioquelle wurde während der Analyse geändert; bitte erneut analysieren.");File.Move(resultPath,output,true);return result;}
            finally{if(!process.HasExited){process.Kill(true);await process.WaitForExitAsync(CancellationToken.None);}}
        }
        finally{Gate.Release();PrivateRuntimeFiles.DeleteChildDirectory(Path.Combine(Runtime,"jobs"),job);}
    }
}
