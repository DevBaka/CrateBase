using Cratebase.Core.Models;
using Cratebase.Server;
using System.Diagnostics;
internal static class AutonomousContinuityChecks
{
    public static async Task RunAsync(bool build=false,bool rhythmic=false){
        var dir=Path.Combine(Path.GetTempPath(),"Cratebase-autonomous-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        const int rate=44100;
        for(var part=0;part<2;part++){using var w=new BinaryWriter(File.Create(Path.Combine(dir,part+".wav")));var count=rate*(build?30:6);w.Write("RIFF"u8);w.Write(36+count*4);w.Write("WAVEfmt "u8);w.Write(16);w.Write((short)1);w.Write((short)2);w.Write(rate);w.Write(rate*4);w.Write((short)4);w.Write((short)16);w.Write("data"u8);w.Write(count*4);for(var n=0;n<count;n++){var quiet=part==0?n>rate*(build?29:5.5):!build&&n<rate*.5;var gain=build&&part==1?.01+.99*Math.Clamp((n/(double)rate-1)/12,0,1):1;var v=(short)(quiet?0:9000*gain*Math.Sin(2*Math.PI*(part==0?83:137)*n/rate));w.Write(v);w.Write(v);}}
        var ffmpeg=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","tools","ffmpeg.exe");
        var result=await RoomMixRenderer.PrepareContinuity(new string('A',64),dir,Path.Combine(dir,"0.wav"),Path.Combine(dir,"1.wav"),new(){Id=1,DurationMs=build?30000:6000,Bpm=rhythmic?120:null},new(){Id=2,DurationMs=build?30000:6000,Bpm=rhythmic?128:null},ffmpeg,default);
        if(rhythmic&&(result.Info.Markers.EndMs-result.Info.Markers.StartMs>501||!File.Exists(result.File+".plan.json")))throw new Exception("Unverified rhythmic fallback still overlaps unsynchronized beats or lacks an audit record");
        if(!result.Info.ContinuityFallback||result.Info.RequiresReview||result.Info.BeatSyncVerified||!build&&(result.Info.Markers.EndMs>5600||result.Info.Markers.IncomingMs<450))throw new Exception("Continuity metadata falsely claims beat sync or retained silent padding");
        var start=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};foreach(var arg in new[]{"-nostdin","-v","error","-i",result.File,"-ac","1","-f","f32le","pipe:1"})start.ArgumentList.Add(arg);
        using var decoder=Process.Start(start)!;var error=decoder.StandardError.ReadToEndAsync();using var pcm=new MemoryStream();await decoder.StandardOutput.BaseStream.CopyToAsync(pcm);await decoder.WaitForExitAsync();if(decoder.ExitCode!=0)throw new Exception(await error);var bytes=pcm.ToArray();
        for(var at=result.Info.Markers.StartMs;at<result.Info.Markers.EndMs+500;at+=20){double power=0;var first=(int)(at*rate/1000);for(var n=first;n<first+rate/50;n++){var v=BitConverter.ToSingle(bytes,n*4);power+=v*v;}if(Math.Sqrt(power/(rate/50))<(build?.12:.04))throw new Exception("Silence in autonomous fallback");}
        if(build&&result.Info.Markers.EndMs-result.Info.Markers.StartMs is <8000 or >20000)throw new Exception("Build-up did not receive a suitable overlap");
        Console.WriteLine("PASS: Autonomous fallback renders an audible handoff without approval or a false sync claim, excluding source padding. Fixture: "+dir);
    }
}
