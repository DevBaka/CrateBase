using System.Diagnostics;
using System.Security.Cryptography;
using Cratebase.Analysis;
using Cratebase.Core.Models;

internal static class SetVideoChecks
{
    public static async Task RunAsync()
    {
        var dir=Path.Combine(Path.GetTempPath(),"Cratebase-video-edit-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        var ffmpeg=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","tools","ffmpeg.exe");
        var video=Path.Combine(dir,"source.mp4");var clean=Path.Combine(dir,"clean.wav");var mic=Path.Combine(dir,"mic.wav");
        await Run(["-f","lavfi","-i","color=c=0x202030:s=640x360:r=15:d=8","-f","lavfi","-i","sine=frequency=440:duration=8","-c:v","libx264","-preset","ultrafast","-c:a","aac","-shortest",video]);
        await Run(["-f","lavfi","-i","sine=frequency=440:duration=8","-af","volume=0.3","-c:a","pcm_s16le",clean]);
        await Run(["-f","lavfi","-i","sine=frequency=440:duration=8","-f","lavfi","-i","sine=frequency=900:duration=8","-filter_complex","[0:a]volume=0.3[a];[1:a]volume='if(between(t,3,5),0.7,0)':eval=frame[b];[a][b]amix=inputs=2:normalize=0[out]","-map","[out]","-c:a","pcm_s16le",mic]);
        var sourceHash=SHA256.HashData(await File.ReadAllBytesAsync(video));
        var p=new SetVideoProject{Video=video,CleanAudio=clean,TrimStart=1,TrimEnd=7,FadeIn=.5,FadeOut=.5,EndCardSeconds=2,SubscribeAt=.5,
            Tracks=[new(){Start=0,End=4,Title="First track"},new(){Start=4,End=8,Title="Second track"}],Bubbles=[new(){Start=2,End=4,Text="Heute gibt es dunklen Techno!",Style="Neon"}]};
        Check(SetVideoRenderer.Chapters(p).StartsWith("00:00 First track",StringComparison.Ordinal)&&SetVideoRenderer.Chapters(p).Contains("00:03 Second track"),"Copied chapters use edited titles and timestamps relative to the cut");
        var ass=SetVideoRenderer.BuildAss(p,1,7);
        Check(ass.Contains("0:00:00.00,0:00:03.00")&&ass.Contains("First track")&&ass.Contains("Second track"),"Track intervals are clipped and rebased to the trimmed video");
        Check(SetVideoRenderer.SafeText("{\\pos(0,0)}\nText")=="(/pos(0,0))\\NText","User text cannot inject ASS override commands");
        Check(VideoTrackTitles.Clean("Track (Extended Mix).mp3 https://master.example/file")=="Track (Extended Mix)","Title cleanup removes extensions and URLs while retaining mix labels");
        Check(VideoTrackTitles.Parse("00:00 Artist – First.mp3\n01:02 Other – Second")[1].Start==62,"Existing chapter text becomes editable timed video tracks");
        var output=Path.Combine(dir,"finished.mp4");var renderer=new SetVideoRenderer(ffmpeg,Path.Combine(dir,"jobs"));
        await renderer.RenderAsync(p,output,new Progress<string>(Console.WriteLine),CancellationToken.None);
        var duration=await new SetVideoFrames(ffmpeg).DurationAsync(output,CancellationToken.None);Check(Math.Abs(duration-6)<.2,"Real H.264 export has the requested trimmed duration and overlays render through libass");
        var frame=await new SetVideoFrames(ffmpeg).ExtractAsync(output,2,Path.Combine(dir,"frames"),CancellationToken.None);Check(File.Exists(frame.Path),"Exported video decodes to an inspectable frame");
        var after=await File.ReadAllBytesAsync(video);Check(sourceHash.SequenceEqual(SHA256.HashData(after)),"Video export never modifies the original recording");
        var finalHash=SHA256.HashData(await File.ReadAllBytesAsync(output));using var cancel=new CancellationTokenSource();cancel.Cancel();try{await renderer.RenderAsync(p,output,null,cancel.Token);throw new Exception("Expected cancel");}catch(OperationCanceledException){}
        var outputAfter=await File.ReadAllBytesAsync(output);Check(finalHash.SequenceEqual(SHA256.HashData(outputAfter))&&!Directory.GetFiles(dir,"*.partial.mp4").Any(),"Canceled export preserves finished video and leaves no partial MP4");
        var moments=await new MicrophoneMomentAnalyzer(ffmpeg).AnalyzeAsync(clean,mic,0,null,CancellationToken.None);
        Check(moments.Moments.Any(m=>m.Start<4&&m.End>4)&&moments.Moments.All(m=>!m.Include&&m.Text==""),"Aligned audio residual finds the added mic-like segment and leaves suggestions unconfirmed");
        var identical=await new MicrophoneMomentAnalyzer(ffmpeg).AnalyzeAsync(clean,clean,0,null,CancellationToken.None);Check(identical.Moments.Count==0,"Identical music streams do not produce false microphone suggestions");
        Console.WriteLine("Set video checks passed. Frame: "+frame.Path+"; video: "+output);
        async Task Run(string[] args){var start=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true};foreach(var arg in new[]{"-nostdin","-v","error"}.Concat(args))start.ArgumentList.Add(arg);using var process=Process.Start(start)!;await process.WaitForExitAsync();if(process.ExitCode!=0)throw new Exception("Video fixture failed");}
    }
    private static void Check(bool condition,string message){if(!condition)throw new Exception(message);Console.WriteLine("PASS: "+message);}
}
