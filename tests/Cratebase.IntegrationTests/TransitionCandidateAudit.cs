using System.Text.Json;
using Cratebase.Analysis;
internal static class TransitionCandidateAudit
{
 public static void Run(string path){
  using var doc=JsonDocument.Parse(File.ReadAllText(path));T Read<T>(string key)=>doc.RootElement.GetProperty(key).Deserialize<T>()!;
  var a=Read<ElectronicStructure>("sa");var b=Read<ElectronicStructure>("sb");var report=Read<StemVocalReport>("stemReport");var ra=Read<TrackRhythm>("rhythmA");var rb=Read<TrackRhythm>("rhythmB");var plan=Read<StemArrangementPlan>("stemPlan");
  foreach(var candidate in plan.Candidates!.Where(c=>c.Safe&&c.Plan.OverlapBars>=8).GroupBy(c=>c.Plan.OverlapBars).Select(g=>g.MaxBy(c=>c.Score)!)){
   var p=candidate.Plan;var ga=GuidedKickGrid.Evidence(report.Windows[0],ra,a.Bpm,p.StartMs,p.EndMs);var gb=GuidedKickGrid.Evidence(report.Windows[1],rb,b.Bpm,p.IncomingMs,p.IncomingMs+(p.EndMs-p.StartMs)*a.Bpm/b.Bpm);
   BeatPairFit? pair=null;bool? support=null;double? bridgeError=null;
   if(ga?.Grid.Reliable==true&&gb?.Grid.Reliable==true){
    var tempo=ga.Grid.Bpm/gb.Grid.Bpm;pair=GuidedKickGrid.Compare(ga,gb,p.StartMs,p.EndMs,p.IncomingMs,tempo);
    if(pair.Reliable){p=p with{IncomingMs=p.IncomingMs+pair.OffsetMs*tempo};pair=GuidedKickGrid.Compare(ga,gb,p.StartMs,p.EndMs,p.IncomingMs,tempo);}
    support=BassBridgeVerification.Confirmed(p,gb,a.Bpm,tempo);
    bridgeError=BassBridgeVerification.Targets(p,a.Bpm).Select(t=>gb.TimesMs.Min(v=>Math.Abs(v-(p.IncomingMs+(t-p.StartMs)*tempo)))/tempo).DefaultIfEmpty().Max();
   }
   Console.WriteLine(JsonSerializer.Serialize(new{bars=p.OverlapBars,candidate.Score,p.StartMs,p.TradeMs,p.EndMs,p.IncomingMs,p.BassBridges,gridA=ga?.Grid,gridB=gb?.Grid,pair,support,bridgeError}));
  }
 }
}
