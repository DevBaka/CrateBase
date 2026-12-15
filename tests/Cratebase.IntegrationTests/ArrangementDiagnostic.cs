using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cratebase.Analysis;
using Cratebase.Core.Models;
using Cratebase.Server;
internal static class ArrangementDiagnostic
{
 public static void RunDebug(string path){
  using var doc=JsonDocument.Parse(File.ReadAllText(path));T Read<T>(string key)=>doc.RootElement.GetProperty(key).Deserialize<T>()!;
  var a=Read<Track>("a");var b=Read<Track>("b");var sa=Read<ElectronicStructure>("sa");var sb=Read<ElectronicStructure>("sb");var report=Read<StemVocalReport>("stemReport");var before=Read<StemArrangementPlan>("stemPlan");
  var counters=new Dictionary<string,int>();var end=Math.Min(a.DurationMs,report.Windows[0].StartMs+report.Windows[0].StepMs*report.Windows[0].Energy.Length);
  var result=StemArrangementPlanner.Plan(a,b,sa,sb,report,before.Plan,0,latestEndMs:end,allowVocalDucking:true,diagnostics:counters);
  Console.WriteLine(JsonSerializer.Serialize(new{before=before.Plan,after=result.Plan,result.Safe,sa,sb,end,counters,phrasesA=StemPhraseMap.Analyze(report.Windows[0],sa.Bpm,sa.GridMs),phrasesB=StemPhraseMap.Analyze(report.Windows[1],sb.Bpm,sb.GridMs),lengths=result.Candidates?.GroupBy(c=>c.Plan.OverlapBars).Select(g=>new{bars=g.Key,safe=g.Count(c=>c.Safe),best=g.OrderByDescending(c=>c.Score).First()})}));
 }
 public static void Run(string manifest,string planFile,bool expand=false){
  var rows=JsonDocument.Parse(File.ReadAllText(manifest)).RootElement;var p=JsonSerializer.Deserialize<RoomMixInfo>(File.ReadAllText(planFile))!;var home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","live-analysis");
  JsonElement Row(long id)=>rows.EnumerateArray().Single(r=>r.GetProperty("id").GetInt64()==id);
  Track TrackAt(JsonElement r)=>new(){Id=r.GetProperty("id").GetInt64(),Title=r.GetProperty("title").GetString(),GenreRaw=r.GetProperty("genre").GetString(),Bpm=r.GetProperty("bpm").GetDouble(),DurationMs=r.GetProperty("durationMs").GetInt32(),RelativePath=r.GetProperty("file").GetString()!};
  StemEnergyWindow Cached(JsonElement row,double from,double to){var f=new FileInfo(row.GetProperty("file").GetString()!);var identity=$"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc.Ticks}";var index=Path.Combine(home,"ranges-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("coverage-v2-sample-clock|"+identity)))+".json");var rr=JsonDocument.Parse(File.ReadAllText(index)).RootElement.EnumerateArray().Where(r=>r.GetProperty("From").GetDouble()<=from+1&&r.GetProperty("To").GetDouble()>=to-1).OrderByDescending(r=>r.GetProperty("To").GetDouble()-r.GetProperty("From").GetDouble()).First();var report=JsonSerializer.Deserialize<StemVocalReport>(File.ReadAllText(Path.Combine(home,rr.GetProperty("File").GetString()!)))!;return report.Windows[rr.GetProperty("Window").GetInt32()];}
  var a=Row(p.TrackId);var b=Row(p.NextTrackId);var m=p.Markers;var wa=Cached(a,m.StartMs,m.EndMs);var wb=Cached(b,m.IncomingMs,m.IncomingMs+(m.EndMs-m.StartMs)*p.Tempo);if(expand){var data=Path.GetDirectoryName(home)!;var wide=new StemVocalProbe(data,new ServerSettings().FfmpegPath).AnalyzeAsync(a.GetProperty("file").GetString()!,b.GetProperty("file").GetString()!,Math.Max(0,wa.StartMs-32*240000/p.BpmA),m.EndMs,wb.StartMs,wb.StartMs+wb.Energy.Length*wb.StepMs,default).GetAwaiter().GetResult();wa=wide.Windows[0];wb=wide.Windows[1];}var report=new StemVocalReport(1,"cache","cache",0,[wa,wb]);
  var counters=new Dictionary<string,int>();var result=StemArrangementPlanner.Plan(TrackAt(a),TrackAt(b),new(p.BpmA,(long)p.GridAMs,[],.5),new(p.BpmB,(long)p.GridBMs,[],.5),report,new(m.StartMs,m.TradeMs,m.EndMs,m.IncomingMs,p.OverlapBars,p.Confidence,p.Note,[]),0,allowVocalDucking:true,diagnostics:counters);
  double Call(string name,params object[] values)=>(double)typeof(StemArrangementPlanner).GetMethod(name,System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!.Invoke(null,values)!;
  double Low(StemEnergyWindow w,double t,double bpm){var bar=240000/bpm;return (Call("DrumPower",w,t,t+bar)+Call("Power",w,t,t+bar,1))/Call("LowReference",w,bar);}
  object[] Bars(StemEnergyWindow w,double bpm,double grid){var bar=240000/bpm;var scale=Call("Scale",w);return Enumerable.Range(0,(int)(w.Energy.Length*w.StepMs/(bar*4))).Select(n=>{var at=w.StartMs+n*bar*4;return (object)new{at,energy=Call("Energy",w,at,at+4*bar)/scale,low=Low(w,at,bpm),kick=StemArrangementPlanner.HasKickBed(w,at,bpm),vocal=w.VocalAt(at)};}).ToArray();}
  var beat=60000/p.BpmA;var energies=Enumerable.Range(0,(int)((wa.Energy.Length*wa.StepMs)/beat)).Select(n=>Call("DrumPower",wa,wa.StartMs+n*beat,wa.StartMs+(n+1)*beat)).ToArray();var threshold=energies.Order().ElementAt(energies.Length/2)*.08;Console.WriteLine("A QUIET: "+string.Join(",",energies.Select((v,i)=>(v,i)).Where(v=>v.v<threshold).Select(v=>Math.Round(wa.StartMs+v.i*beat))));
  Console.WriteLine(JsonSerializer.Serialize(new{result.Safe,counters,plan=result.Plan,barsA=Bars(wa,p.BpmA,p.GridAMs),barsB=Bars(wb,p.BpmB,p.GridBMs),phrasesA=StemPhraseMap.Analyze(wa,p.BpmA,p.GridAMs),phrasesB=StemPhraseMap.Analyze(wb,p.BpmB,p.GridBMs),rangeA=new[]{wa.StartMs,wa.StartMs+wa.Energy.Length*wa.StepMs},rangeB=new[]{wb.StartMs,wb.StartMs+wb.Energy.Length*wb.StepMs},lowA=Enumerable.Range(0,8).Select(n=>Low(wa,wa.StartMs+n*14000,p.BpmA)),lowB=Enumerable.Range(0,8).Select(n=>Low(wb,n*14000,p.BpmB))}));
 }
}
