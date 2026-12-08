using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace Cratebase.Analysis;
public sealed partial class StemVocalProbe{
 private sealed record CachedRange(double From,double To,string File,int Window=0);
 private static readonly SemaphoreSlim indexGate=new(1,1);
 private string RangeIndex(string identity)=>Path.Combine(dataDirectory,"live-analysis","ranges-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("coverage-v2-sample-clock|"+identity)))+".json");
 private async Task RegisterRangeAsync(string identity,double from,double to,string file,CancellationToken ct,int window=0){
  var index=RangeIndex(identity);await indexGate.WaitAsync(ct);try{
   CachedRange[] rows=[];if(System.IO.File.Exists(index))try{rows=JsonSerializer.Deserialize<CachedRange[]>(await System.IO.File.ReadAllTextAsync(index,ct))??[];}catch(JsonException){}
   var updated=rows.Where(r=>r!=null).Append(new(from,to,Path.GetFileName(file),window)).DistinctBy(r=>(r.File,r.Window)).OrderByDescending(r=>r.To-r.From).Take(64).ToArray();var temporary=index+"."+Guid.NewGuid().ToString("N")+".partial";
   try{await System.IO.File.WriteAllTextAsync(temporary,JsonSerializer.Serialize(updated),ct);System.IO.File.Move(temporary,index,true);}finally{if(System.IO.File.Exists(temporary))System.IO.File.Delete(temporary);}
  }finally{indexGate.Release();}
 }
 private async Task<StemVocalReport?> ReadCoverageAsync(string identity,double from,double to,CancellationToken ct){
  var index=RangeIndex(identity);if(!System.IO.File.Exists(index))return null;
  try{
   var rows=(JsonSerializer.Deserialize<CachedRange[]>(await System.IO.File.ReadAllTextAsync(index,ct))??[]).Where(r=>r!=null&&!string.IsNullOrWhiteSpace(r.File)&&double.IsFinite(r.From)&&double.IsFinite(r.To)&&r.To>from&&r.From<to&&Path.GetFileName(r.File)==r.File&&(r.File.StartsWith("window-",StringComparison.Ordinal)||r.File.StartsWith("span-",StringComparison.Ordinal))&&r.File.EndsWith(".json",StringComparison.Ordinal)).OrderBy(r=>r.From).ToArray();
   var coverage=from;var chosen=new List<CachedRange>();while(coverage<to-1){var best=rows.Where(r=>r.From<=coverage+1&&r.To>coverage).MaxBy(r=>r.To);if(best==null)return null;chosen.Add(best);coverage=best.To;}
   var reports=new List<StemVocalReport>();foreach(var r in chosen){var path=Path.Combine(Path.GetDirectoryName(index)!,r.File);if(!System.IO.File.Exists(path))return null;
    var saved=JsonSerializer.Deserialize<StemVocalReport>(await System.IO.File.ReadAllTextAsync(path,ct),new JsonSerializerOptions(JsonSerializerDefaults.Web));
    if(saved?.Version!=1||saved.Windows is not {} savedWindows||r.Window<0||r.Window>=savedWindows.Length)return null;var cachedWindow=savedWindows[r.Window];
    if(cachedWindow.StepMs!=250||cachedWindow.Energy is not {Length:>0 and <=4096} energy||energy.Any(e=>e.Length!=4||e.Any(n=>!double.IsFinite(n)||n<0)))return null;
    reports.Add(saved with{Windows=[cachedWindow]});
   }
   if(reports.Count==0)return null;var window=Stitch(reports.Select(r=>r.Windows[0]).ToArray(),from,to);
   return reports[0] with{ElapsedSeconds=0,Windows=[window]};
  }catch(Exception ex) when(ex is IOException or JsonException or ArgumentException){return null;}
 }
}
