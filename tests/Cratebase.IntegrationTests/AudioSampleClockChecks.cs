using Cratebase.Analysis;
using System.Diagnostics;
internal static class AudioSampleClockChecks{
 public static async Task RunAsync(){
 var root=Path.Combine(Path.GetTempPath(),"Cratebase-sample-clock-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);var source=Path.Combine(root,"source.wav");const int rate=48000;
 using(var w=new BinaryWriter(File.Create(source))){w.Write("RIFF"u8);w.Write(36+rate*3*2);w.Write("WAVEfmt "u8);w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(rate);w.Write(rate*2);w.Write((short)2);w.Write((short)16);w.Write("data"u8);w.Write(rate*3*2);var random=new Random(42);for(var i=0;i<rate*3;i++)w.Write((short)((Math.Sin(i*2*Math.PI*119/rate)*.3+(random.NextDouble()-.5)*.1)*32767));}
 var ffmpeg=new Cratebase.Server.ServerSettings().FfmpegPath;
 var left=await DirectStretchProof.ReadAudioRhythmAsync(ffmpeg,source,1100.123,2800,default);
 var right=await DirectStretchProof.ReadAudioRhythmAsync(ffmpeg,source,1200.789,2800,default);
 var offset=(right.DrumStartMs-left.DrumStartMs)/left.DrumStepMs;
 if(Math.Abs(offset-Math.Round(offset))>1e-7)throw new Exception("Arbitrary slice starts changed the original-audio analysis lattice");
 var shift=(int)Math.Round(offset);var error=0d;
 for(var i=800;i<right.DrumEnvelope!.Length&&i+shift<left.DrumEnvelope!.Length;i++)error=Math.Max(error,Math.Abs(right.DrumEnvelope[i]-left.DrumEnvelope[i+shift]));
 if(error>1e-8)throw new Exception("Original-audio attack windows depend on arbitrary slice phase: "+error);
 Console.WriteLine("PASS: Overlapping original-audio analyses share identical track-relative RMS buckets after filter warmup");
 async Task<byte[]> Run(string[] args){var start=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};foreach(var a in args)start.ArgumentList.Add(a);using var process=Process.Start(start)!;var error=process.StandardError.ReadToEndAsync();using var bytes=new MemoryStream();await process.StandardOutput.BaseStream.CopyToAsync(bytes);await process.WaitForExitAsync();if(process.ExitCode!=0)throw new Exception(await error);return bytes.ToArray();}
 foreach(var format in new[]{"wav","mp3","m4a","flac"}){
 var input=source;if(format!="wav"){input=Path.Combine(root,"source."+format);await Run(["-nostdin","-v","error","-y","-i",source,input]);}
 var all=await Run(["-nostdin","-v","error","-i",input,"-af",AudioSampleClock.BaseFilter,"-ac","1","-f","f32le","pipe:1"]);
 const double from=1113.25,to=1731.75;var clip=await Run(["-nostdin","-v","error","-i",input,"-af",AudioSampleClock.Slice(from,to),"-ac","1","-f","f32le","pipe:1"]);
 var first=(int)Math.Round(from*44.1)*4;var last=(int)Math.Round(to*44.1)*4;
 if(!all.AsSpan(first,last-first).SequenceEqual(clip))throw new Exception("Decoded sample origin differs for "+format);
 Console.WriteLine("PASS: "+format+" analysis/playback excerpt exactly matches the corresponding decoded samples, including codec priming and 48k-to-44.1k resampling");
 }
 }
}
