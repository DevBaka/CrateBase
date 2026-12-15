using System.Diagnostics;
using System.Text.Json;
namespace Cratebase.Analysis;
public sealed partial class StemVocalProbe {
 public async Task RenderVocalsAsync(string source,double from,double to,string output,CancellationToken ct){
  if(!double.IsFinite(from)||!double.IsFinite(to)||from<0||to<=from)throw new ArgumentException("Ungültiges Vocal-Audiofenster.");
  if(to-from<=128000){await RenderVocalBlockAsync(source,from,to,output,ct);return;}
  // Model blocks bound GPU memory, not musical phrase length. Overlapping
  // estimates share the original sample clock and blend at unity total gain.
  var folder=Path.Combine(dataDirectory,"live-analysis");var job=Path.Combine(folder,"vocal-span-"+Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(job);var temporary=Path.Combine(job,"joined.wav");
  try{
   var first=(long)Math.Round(from*44.1);var last=(long)Math.Round(to*44.1);const long block=120*44100,overlap=4*44100;
   var pieces=new List<(string File,long Length)>();
   for(var cursor=first;cursor<last;){
    ct.ThrowIfCancellationRequested();var end=Math.Min(last,cursor+block);var file=Path.Combine(job,$"{pieces.Count}.wav");
    await RenderVocalBlockAsync(source,cursor/44.1,end/44.1,file,ct);pieces.Add((file,end-cursor));
    if(end==last)break;cursor=end-overlap;
   }
   var args=new List<string>{"-nostdin","-v","error","-y"};foreach(var piece in pieces){args.Add("-i");args.Add(piece.File);}
   var graph=string.Concat(pieces.Select((p,i)=>$"[{i}:a]aresample=44100,apad,atrim=end_sample={p.Length},asetpts=PTS-STARTPTS[v{i}];"));
   var previous="v0";for(var i=1;i<pieces.Count;i++){graph+=$"[{previous}][v{i}]acrossfade=ns={overlap}:c1=tri:c2=tri[j{i}];";previous=$"j{i}";}
   args.AddRange(["-filter_complex",graph,"-map",$"[{previous}]","-ac","2","-ar","44100","-c:a","pcm_f32le",temporary]);
   await TransitionRenderer.RunAsync(ffmpeg,args,ct);ct.ThrowIfCancellationRequested();File.Move(temporary,output,true);
  }finally{PrivateRuntimeFiles.DeleteChildDirectory(folder,job);}
 }
 private async Task RenderVocalBlockAsync(string source,double from,double to,string output,CancellationToken ct){
  if(to<=from||to-from>128000)throw new ArgumentException("Vocal-Modellblock maximal 128 Sekunden.");
  var python=Python??throw new IOException("Stem-Laufzeit fehlt.");
  await gate.WaitAsync(ct);var folder=Path.Combine(dataDirectory,"live-analysis");var job=Path.Combine(folder,"job-"+Guid.NewGuid().ToString("N"));
  try{
   Directory.CreateDirectory(job);var wav=Path.Combine(job,"input.wav");
   await TransitionRenderer.RunAsync(ffmpeg,["-nostdin","-v","error","-y","-i",source,"-af",AudioSampleClock.Slice(from,to),"-ac","2","-ar","44100","-c:a","pcm_f32le",wav],ct);
   var script=Path.Combine(job,"stem_probe.py");await using(var input=typeof(StemVocalProbe).Assembly.GetManifestResourceStream("Cratebase.Analysis.Scripts.stem_probe.py")!)await using(var target=File.Create(script))await input.CopyToAsync(target,ct);
   var request=Path.Combine(job,"request.json");await File.WriteAllTextAsync(request,JsonSerializer.Serialize(new{windows=new[]{new{file=wav,startMs=from,vocalsFile=output}},report=Path.Combine(job,"report.json")}),ct);
   var info=new ProcessStartInfo(python){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};info.ArgumentList.Add(script);info.ArgumentList.Add(request);
   info.Environment["TORCH_HOME"]=Path.Combine(dataDirectory,python.Contains("stem-runtime",StringComparison.OrdinalIgnoreCase)?"stem-runtime":"traktor-lab","models");info.Environment["PYTHONUTF8"]="1";info.Environment["OMP_NUM_THREADS"]="4";
   using var process=Process.Start(info)??throw new IOException("Vocal-Trennung konnte nicht starten.");
   try{process.PriorityClass=ProcessPriorityClass.BelowNormal;}catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
   using var cancel=ct.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}});
   var errors=process.StandardError.ReadToEndAsync();var stdout=process.StandardOutput.ReadToEndAsync();
   try{await process.WaitForExitAsync(ct);await stdout;}
   finally{if(!process.HasExited){process.Kill(true);await process.WaitForExitAsync(CancellationToken.None);}}
   if(process.ExitCode!=0||!AudioSourceFile.HasData(output))throw new IOException("Vocal-Trennung fehlgeschlagen: "+(await errors)[^Math.Min(500,(await errors).Length)..]);
  }finally{gate.Release();PrivateRuntimeFiles.DeleteChildDirectory(folder,job);}
 }
}
