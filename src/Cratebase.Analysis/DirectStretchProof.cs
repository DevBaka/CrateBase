using System.Diagnostics;
namespace Cratebase.Analysis;
/// <summary>Deterministic same-source audio timing; no neural source-separation timing is used.</summary>
public static class DirectStretchProof{
 public static async Task<StemEnergyWindow> ReadAudioRhythmAsync(string ffmpeg,string source,double from,double to,CancellationToken ct){
  if(!double.IsFinite(from)||!double.IsFinite(to)||from<0||to<=from)throw new ArgumentException("Ungültiger Audioausschnitt.");
  // Use one track-relative analysis lattice. Starting the 44-sample RMS
  // buckets at each arbitrary slice changes their phase and can select a
  // neighbouring kick-body cycle instead of the same original attack.
  from=Math.Floor(from*44100/44000)*44000/44100;
  var audio=await Decode(ffmpeg,source,from,to-from,ct);
  return audio with{StartMs=from,DrumStartMs=audio.DrumStartMs+from};
 }
 public static async Task<RenderedBeatCheck> CheckAsync(string ffmpeg,string source,string rendered,double entry,double length,double tempo,IReadOnlyList<TempoAnchor> anchors,double bpm,CancellationToken ct,IReadOnlyList<double>? kickTargets=null){
  var sourceLength=Math.Max(length*tempo,anchors.LastOrDefault()?.SourceMs??0)+100;
  var before=await Decode(ffmpeg,source,entry,sourceLength,ct);var after=await Decode(ffmpeg,rendered,0,length,ct);
  return RenderedBeatProbe.Check(before,after,bpm,length,0,tempo,anchors,kickTargets);
 }
 private static async Task<StemEnergyWindow> Decode(string ffmpeg,string file,double from,double length,CancellationToken ct){
  var start=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
  foreach(var arg in new[]{"-nostdin","-v","error","-i",file,"-af",AudioSampleClock.Slice(from,from+length),"-vn","-ac","1","-ar","44100","-f","f32le","pipe:1"})start.ArgumentList.Add(arg);
  using var process=Process.Start(start)!;using var cancel=ct.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}});var error=process.StandardError.ReadToEndAsync();using var pcm=new MemoryStream();await process.StandardOutput.BaseStream.CopyToAsync(pcm,ct);await process.WaitForExitAsync(ct);if(process.ExitCode!=0)throw new IOException(await error);
  var bytes=pcm.ToArray();const int hop=44;var low=new List<double>();var high=new List<double>();var alpha=1-Math.Exp(-2*Math.PI*180/44100);double lp=0,previous=0,ls=0,hs=0;var n=0;
  for(var i=0;i+3<bytes.Length;i+=4){var sample=BitConverter.ToSingle(bytes,i);lp+=alpha*(sample-lp);var diff=sample-previous;previous=sample;ls+=lp*lp;hs+=diff*diff;if(++n==hop){low.Add(Math.Sqrt(ls/hop));high.Add(Math.Sqrt(hs/hop));ls=hs=0;n=0;}}
  return new(0,250,[],hop/2.0/44100*1000,hop/44100.0*1000,low.ToArray(),high.ToArray());
 }
}
