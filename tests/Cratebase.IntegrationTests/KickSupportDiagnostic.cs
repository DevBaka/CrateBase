using System.Reflection;
using System.Text.Json;
using Cratebase.Analysis;
using Cratebase.Server;
internal static class KickSupportDiagnostic
{
 public static async Task RunAsync(string manifest){
  var home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase");var ffmpeg=new ServerSettings().FfmpegPath;
  var rows=JsonDocument.Parse(await File.ReadAllTextAsync(manifest)).RootElement;
  foreach(var row in rows.EnumerateArray().Take(2)){
   var file=row.GetProperty("file").GetString()!;var bpm=row.GetProperty("bpm").GetDouble();var duration=row.GetProperty("durationMs").GetDouble();
   var rhythm=await new TrackRhythmProbe(home,ffmpeg).AnalyzeAsync(file,default);
   foreach(var from in new[]{0d,Math.Max(0,duration-85000),Math.Max(0,duration-35000)}){
    var length=Math.Min(32000,duration-from);var task=(Task<StemEnergyWindow>)typeof(DirectStretchProof).GetMethod("Decode",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,[ffmpeg,file,from,length,CancellationToken.None])!;
    var raw=await task;raw=raw with{StartMs=from,DrumStartMs=raw.DrumStartMs+from,Energy=Enumerable.Range(0,(int)Math.Ceiling(length/250)).Select(_=>new double[4]).ToArray()};
    var guide=rhythm.Fit(from,from+length,bpm);var measured=GuidedKickGrid.Evidence(raw,rhythm,bpm,from,from+length);
    var first=guide.GridMs+Math.Ceiling((from-guide.GridMs)/(60000/guide.Bpm))*60000/guide.Bpm;
    Console.WriteLine(JsonSerializer.Serialize(new{title=row.GetProperty("title").GetString(),from,guide,measured,bed=StemArrangementPlanner.HasKickBed(raw,first,guide.Bpm,16)}));
   }
  }
 }
}
