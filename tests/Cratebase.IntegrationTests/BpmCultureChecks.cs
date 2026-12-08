using Cratebase.Tagging;
using Cratebase.Analysis;
using System.Diagnostics;
using System.Globalization;
internal static class BpmCultureChecks{
 public static async Task RunAsync(){
 var directory=Path.Combine(Path.GetTempPath(),"Cratebase-bpm-culture-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
 var ffmpeg=new Cratebase.Server.ServerSettings().FfmpegPath;var cultures=new[]{"de-DE","en-US","fr-FR"};var original=CultureInfo.CurrentCulture;
 try{foreach(var format in new[]{"mp3","flac"}){
 var path=Path.Combine(directory,"tempo."+format);var start=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};foreach(var arg in new[]{"-nostdin","-v","error","-y","-f","lavfi","-i","sine=frequency=110:duration=1","-metadata",format=="mp3"?"TBPM=124.00":"BPM=142.75",path})start.ArgumentList.Add(arg);
 using(var encoder=Process.Start(start)!){var error=encoder.StandardError.ReadToEndAsync();await encoder.WaitForExitAsync();if(encoder.ExitCode!=0)throw new Exception(await error);}
 foreach(var culture in cultures){CultureInfo.CurrentCulture=new(culture);var bpm=new TagLibTagReader().Read(path)?.Bpm;var expected=format=="mp3"?124:142.75;if(bpm!=expected)throw new Exception($"BPM decode {format}/{culture}: {bpm} instead of {expected}");Console.WriteLine($"PASS: {format}/{culture} reads original decimal BPM {expected}");}
 }}finally{CultureInfo.CurrentCulture=original;}
 if(OfflineTempoRenderer.NeedsStretch(1.00001653,67605,false)||!OfflineTempoRenderer.NeedsStretch(1.015,67605,false)||!OfflineTempoRenderer.NeedsStretch(1,67605,true))throw new Exception("Incorrect actual tempo processing decision");
 Console.WriteLine("PASS: Stable matching tempi retain original audio; differing tempi and measured wobble still require stretching");
 }
}
