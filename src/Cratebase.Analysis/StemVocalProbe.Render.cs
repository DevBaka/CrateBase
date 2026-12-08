using System.Diagnostics;
using System.Text.Json;
namespace Cratebase.Analysis;
public sealed partial class StemVocalProbe {
 public async Task RenderVocalsAsync(string source,double from,double to,string output,CancellationToken ct){
  if(to<=from||to-from>128000)throw new ArgumentException("Vocal-Audiofenster maximal 128 Sekunden.");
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
   var errors=process.StandardError.ReadToEndAsync();var stdout=process.StandardOutput.ReadToEndAsync();await process.WaitForExitAsync(ct);await stdout;
   if(process.ExitCode!=0||!AudioSourceFile.HasData(output))throw new IOException("Vocal-Trennung fehlgeschlagen: "+(await errors)[^Math.Min(500,(await errors).Length)..]);
  }finally{gate.Release();PrivateRuntimeFiles.DeleteChildDirectory(folder,job);}
 }
}
