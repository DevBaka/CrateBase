using Cratebase.Analysis;
using Cratebase.Core.Models;
using System.Diagnostics;
using System.Text.Json;
internal static class ContinuousSetChecks
{
 public static async Task RunAsync()
 {
  var ffmpeg=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","tools","ffmpeg.exe");var folder=Path.Combine(Path.GetTempPath(),"Cratebase-continuous-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
  async Task Run(string executable,params string[] args){var p=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};foreach(var arg in args)p.ArgumentList.Add(arg);using var child=Process.Start(p)!;var errors=child.StandardError.ReadToEndAsync();await child.WaitForExitAsync();if(child.ExitCode!=0)throw new Exception(await errors);}
  var sources=new[]{Path.Combine(folder,"a.wav"),Path.Combine(folder,"b.wav")};foreach(var source in sources)await Run(ffmpeg,"-v","error","-f","lavfi","-i","sine=frequency=80:duration=8:sample_rate=44100","-ac","2",source);
  var hashes=sources.Select(p=>System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p))).ToArray();
  var tracks=new[]{new Track{Id=1,Bpm=128,DurationMs=8000},new Track{Id=2,Bpm=130,DurationMs=8000}};
  var entries=new[]{new SetPlanEntry{TrackId=1,PlayMs=4000,BassTradeMs=6000,FadeOutMs=8000,MixInMs=0},new SetPlanEntry{TrackId=2,PlayMs=0,BassTradeMs=7999,FadeOutMs=8000,MixInMs=0}};
  var output=Path.Combine(folder,"set.flac");await new ContinuousSetRenderer(ffmpeg).RenderAsync(tracks,entries,sources,output,null,default);
  var probe=new ProcessStartInfo(File.Exists(Path.Combine(Path.GetDirectoryName(ffmpeg)!,"ffprobe.exe"))?Path.Combine(Path.GetDirectoryName(ffmpeg)!,"ffprobe.exe"):"ffprobe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};foreach(var arg in new[]{"-v","error","-show_entries","format=duration","-of","json",output})probe.ArgumentList.Add(arg);using(var p=Process.Start(probe)!){var json=await p.StandardOutput.ReadToEndAsync();await p.WaitForExitAsync();var duration=double.Parse(JsonDocument.Parse(json).RootElement.GetProperty("format").GetProperty("duration").GetString()!,System.Globalization.CultureInfo.InvariantCulture);if(Math.Abs(duration-12.125)>.1)throw new Exception("Continuous set duration mismatch: "+duration);}
  for(var i=0;i<sources.Length;i++)if(!hashes[i].SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(sources[i]))))throw new Exception("Original changed");
  if(Directory.EnumerateDirectories(folder,".set-render-*").Any())throw new Exception("Incomplete render staging left behind");
  using var cancel=new CancellationTokenSource();cancel.Cancel();try{await new ContinuousSetRenderer(ffmpeg).RenderAsync(tracks,entries,sources,Path.Combine(folder,"cancel.flac"),null,cancel.Token);throw new Exception("Cancellation ignored");}catch(OperationCanceledException){}
  if(File.Exists(Path.Combine(folder,"cancel.flac")))throw new Exception("Incomplete set published");
  Console.WriteLine("PASS: Continuous set decodes, aligns tempo, consumes the blended intro exactly once, preserves originals and cleans cancelled output. Fixture: "+folder);
 }
}
