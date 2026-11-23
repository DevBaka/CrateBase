using System.Diagnostics;
using Cratebase.Analysis;
using Cratebase.Core.Models;

internal static class PhraseAudioChecks
{
    public static async Task RunAsync()
    {
        var ffmpeg=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","tools","ffmpeg.exe");
        var dir=Path.Combine(Path.GetTempPath(),"Cratebase-phrase-audio-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        var path=Path.Combine(dir,"arrangement.flac");
        var info=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true};
        foreach(var arg in new[]{"-v","error","-f","lavfi","-i","sine=frequency=80:duration=240:sample_rate=22050","-af","volume='if(lt(mod(t,60),58),if(lt(mod(t,120),60),0.8,0.3),0.02)':eval=frame","-c:a","flac",path})info.ArgumentList.Add(arg);
        using(var process=Process.Start(info)!){await process.WaitForExitAsync();if(process.ExitCode!=0)throw new Exception("Audio fixture failed");}
        var hash=System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(path));
        var wave=await new FfmpegWaveformGenerator(ffmpeg,100000).GenerateAsync(path)??throw new Exception("No waveform");
        var cache=new FileWaveformCache(Path.Combine(dir,"cache"));var a=new Track{Id=1,DurationMs=240000,Bpm=128};var b=new Track{Id=2,DurationMs=240000,Bpm=128};
        await cache.SaveAsync(a,wave);var saved=await cache.TryLoadAsync(a);
        if(saved?.Columns.Count!=wave.Columns.Count||wave.Columns.Count<8192)throw new Exception("High-resolution waveform cache failed");
        var structure=ElectronicPhraseAnalyzer.Analyze(wave,240000,128,0);var ma=SetPlanEntry.For(a);var mb=SetPlanEntry.For(b);
        ElectronicPhraseAnalyzer.PlanPair(a,b,structure,structure,ma,mb);
        var preview=Path.Combine(dir,"preview.wav");await new TransitionRenderer(ffmpeg).RenderAsync(path,path,a,b,ma,mb,preview,CancellationToken.None);
        var expected=(ma.FadeOutMs-ma.PlayMs)/1000.0*44100*4;
        if(Math.Abs(new FileInfo(preview).Length-expected)>10000)throw new Exception("Preview duration disagrees with phrase plan");
        var after=await File.ReadAllBytesAsync(path);
        if(!hash.SequenceEqual(System.Security.Cryptography.SHA256.HashData(after)))throw new Exception("Source changed");
        Console.WriteLine("PASS: Real FFmpeg decode → high-resolution cache → phrase analysis → bass-swap preview; source unchanged. Fixture: "+dir);
    }
}
