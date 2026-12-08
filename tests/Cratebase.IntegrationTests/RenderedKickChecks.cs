using Cratebase.Analysis;
using Cratebase.Server;
using System.Text.Json;
internal static class RenderedKickChecks
{
 public static async Task RunAsync(string planFile,string a,string b){
  var plan=JsonSerializer.Deserialize<RoomMixInfo>(await File.ReadAllTextAsync(planFile))!;var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase");var ffmpeg=new ServerSettings().FfmpegPath;using var budget=new CancellationTokenSource(TimeSpan.FromMinutes(2));
  var duration=plan.Markers.EndMs-plan.Markers.StartMs;var report=await new StemVocalProbe(root,ffmpeg).AnalyzeAsync(a,b,plan.Markers.StartMs,plan.Markers.EndMs,0,duration,budget.Token);
  var pa=await new TrackRhythmProbe(root,ffmpeg).AnalyzeAsync(a,budget.Token);var pb=await new TrackRhythmProbe(root,ffmpeg).AnalyzeAsync(b,budget.Token);
  var ga=GuidedKickGrid.Evidence(report.Windows[0],pa,plan.BpmA,plan.Markers.StartMs,plan.Markers.EndMs);var gb=GuidedKickGrid.Evidence(report.Windows[1],pb,plan.BpmA,0,duration);
  var correlation=BeatPairAlignment.Analyze(report.Windows[0],report.Windows[1],plan.Markers.StartMs,plan.Markers.EndMs,0,1,plan.BpmA);
  Console.WriteLine(JsonSerializer.Serialize(new{correlation,gridA=ga?.Grid,gridB=gb?.Grid,pair=ga==null||gb==null?null:GuidedKickGrid.Compare(ga,gb,plan.Markers.StartMs,plan.Markers.EndMs,0,1)}));
 }
}
