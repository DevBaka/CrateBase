using Cratebase.Analysis;
using System.Diagnostics;
internal static class VocalHandoffChecks {
 public static async Task RunAsync(){
  var home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase");var ffmpeg=Path.Combine(home,"tools","ffmpeg.exe");
  var dir=Path.Combine(Path.GetTempPath(),"Cratebase-vocal-handoff-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
  var original=Path.Combine(dir,"original.wav");var vocal=Path.Combine(dir,"vocals.wav");var output=Path.Combine(dir,"ducked.wav");
  await TransitionRenderer.RunAsync(ffmpeg,["-v","error","-y","-f","lavfi","-i","aevalsrc=0.2*sin(2*PI*80*t)+0.15*sin(2*PI*440*t):s=44100:d=8","-ac","2",original],default);
  await TransitionRenderer.RunAsync(ffmpeg,["-v","error","-y","-f","lavfi","-i","aevalsrc=0.15*sin(2*PI*440*t):s=44100:d=6","-ac","2",vocal],default);
  var graph=VocalHandoff.Subtract("0:a","1:a","out",[new(3000,5000)],2000,500);
  await TransitionRenderer.RunAsync(ffmpeg,["-v","error","-y","-i",original,"-i",vocal,"-filter_complex",graph,"-map","[out]","-c:a","pcm_f32le",output],default);
  var si=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var a in new[]{"-v","error","-i",output,"-ac","1","-f","f32le","pipe:1"})si.ArgumentList.Add(a);
  using var p=Process.Start(si)!;var error=p.StandardError.ReadToEndAsync();using var buffer=new MemoryStream();await p.StandardOutput.BaseStream.CopyToAsync(buffer);await p.WaitForExitAsync();if(p.ExitCode!=0)throw new Exception(await error);var data=buffer.ToArray();
  double Amplitude(double from,double hz){double sin=0,cos=0;var first=(int)(from*44100);const int count=22050;for(var n=0;n<count;n++){var v=BitConverter.ToSingle(data,(first+n)*4);sin+=v*Math.Sin(2*Math.PI*hz*n/44100);cos+=v*Math.Cos(2*Math.PI*hz*n/44100);}return 2*Math.Sqrt(sin*sin+cos*cos)/count;}
  Console.WriteLine($"Measured vocal {Amplitude(.5,440)} -> {Amplitude(3.5,440)}, bass {Amplitude(.5,80)} -> {Amplitude(3.5,80)}");
  if(Math.Abs(Amplitude(3.5,440)/Amplitude(.5,440)-.1)>.02||Math.Abs(Amplitude(3.5,80)/Amplitude(.5,80)-1)>.02)throw new Exception("Vocal reduction changed the bass or failed to reduce only the vocal lane");
  if(Math.Abs(Amplitude(.5,440)-Amplitude(6,440))>.002)throw new Exception("Audio outside the collision was changed");
  Console.WriteLine("PASS: Outgoing vocal is reduced to 10% only during the collision; bass stays unchanged and source sample offset is retained");
  var e=Enumerable.Range(0,32).Select(_=>new[]{.1,.1,.1,.2}).ToArray();var report=new StemVocalReport(1,"test","cpu",0,[new(0,250,e),new(0,250,e)]);
  var regions=VocalHandoff.Collisions(report,0,4000,8000,0,1);if(regions.Length!=1||regions[0].StartMs!=4000||regions[0].EndMs!=8000)throw new Exception("Vocal handoff began before the bass trade");
  Console.WriteLine("PASS: Vocals before the bass trade remain protected; only post-trade collisions are eligible");
  if(Environment.GetEnvironmentVariable("CRATEBASE_TEST_VOCAL_PAIR") is {} manifest){
   using var json=System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(manifest));var a=json.RootElement[0];var b=json.RootElement[1];
   Cratebase.Core.Models.Track Track(System.Text.Json.JsonElement item)=>new(){Id=item.GetProperty("id").GetInt64(),Title=item.GetProperty("title").GetString(),Bpm=item.GetProperty("bpm").GetDouble(),DurationMs=item.GetProperty("durationMs").GetInt32(),RelativePath=item.GetProperty("file").GetString()!};
   var longMix=Environment.GetEnvironmentVariable("CRATEBASE_TEST_VOCAL_LONG")=="1";
   var result=await Cratebase.Server.RoomMixRenderer.Prepare("vocal-handoff-real-pair",dir,a.GetProperty("file").GetString()!,b.GetProperty("file").GetString()!,Track(a),Track(b),"short",longMix?new(90000,90000,250000,90000):new(273000,273000,278000,63000),ffmpeg,default,stemAnalysis:true);
   if(!result.Info.Note.Contains("Vocal-Stem A")||!AudioSourceFile.HasData(result.File))throw new Exception("The complete renderer did not apply the measured vocal handoff: "+result.Info.Note);
   if(Directory.GetFiles(dir,"*.vocals.wav").Length!=0)throw new Exception("Temporary vocal audio leaked after rendering");
   if(longMix){
    var decode=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
    foreach(var argument in new[]{"-nostdin","-v","error","-i",result.File,"-ac","1","-ar","44100","-f","f32le","pipe:1"})decode.ArgumentList.Add(argument);
    using var decoded=Process.Start(decode)!;var decodeErrors=decoded.StandardError.ReadToEndAsync();var block=new byte[65536];long size=0;int read;
    while((read=await decoded.StandardOutput.BaseStream.ReadAsync(block))>0)size+=read;
    await decoded.WaitForExitAsync();if(decoded.ExitCode!=0)throw new Exception(await decodeErrors);
    var expected=(long)Math.Round((result.Info.Markers.EndMs+3000)*44.1);
    if(size/4!=expected)throw new Exception($"Overlapping model blocks moved the audio handoff: {size/4} frames instead of {expected}");
    Console.WriteLine($"PASS: Full long render retains exactly {expected} decoded frames across model block joins and the next-track handoff");
   }
   Console.WriteLine("PASS: Complete real "+(longMix?"160-second":"five-second")+" pair render applies outgoing vocal suppression on the original sample clock and removes temporary stems. Fixture: "+result.File);
  }
  if(Environment.GetEnvironmentVariable("CRATEBASE_TEST_VOCAL_MODEL")=="1"){
   var modelOutput=Path.Combine(dir,"model-vocals.wav");await new StemVocalProbe(home,ffmpeg).RenderVocalsAsync(original,1000,7000,modelOutput,default);
   if(!AudioSourceFile.HasData(modelOutput))throw new Exception("Real model produced no audio");
   Console.WriteLine("PASS: Actual local Demucs runtime writes the bounded stereo vocal stem. Fixture: "+dir);
  }
 }
}
