using System.Text.Json;
namespace Cratebase.Analysis;
public sealed record DjDemonstration(Guid Id,DateTime AtUtc,string Source,string GenreA,string GenreB,double BpmA,double BpmB,double StartA,double EntryB,double TradeA,double EndA,bool? Good=null)
{
    public double OverlapBars=>(EndA-StartA)*BpmA/240000;
    public void Validate(){if(Id==Guid.Empty||string.IsNullOrWhiteSpace(Source)||new[]{BpmA,BpmB,StartA,EntryB,TradeA,EndA}.Any(v=>!double.IsFinite(v))||BpmA is <40 or >300||BpmB is <40 or >300||StartA<0||EntryB<0||TradeA<StartA||EndA<=TradeA)throw new ArgumentException("Ungültiger demonstrierter Übergang.");}
}
/// <summary>Local supervised preference memory. Only explicitly rated demonstrations influence ranking.</summary>
public sealed class DjLearningStore(string directory)
{
    private static readonly SemaphoreSlim Gate=new(1,1);
    private string FilePath=>Path.Combine(directory,"dj-demonstrations.json");
    public async Task<DjDemonstration[]> ReadAsync(CancellationToken ct=default){if(!File.Exists(FilePath))return [];return JsonSerializer.Deserialize<DjDemonstration[]>(await File.ReadAllTextAsync(FilePath,ct))??[];}
    public async Task SaveAsync(DjDemonstration example,CancellationToken ct=default){example.Validate();await Gate.WaitAsync(ct);try{var all=(await ReadAsync(ct)).Where(e=>e.Id!=example.Id).Append(example).TakeLast(2000).ToArray();Directory.CreateDirectory(directory);var temporary=FilePath+"."+Guid.NewGuid().ToString("N")+".partial";try{await File.WriteAllTextAsync(temporary,JsonSerializer.Serialize(all),ct);File.Move(temporary,FilePath,true);}finally{if(File.Exists(temporary))File.Delete(temporary);}}finally{Gate.Release();}}
    public async Task<double?> PreferredBarsAsync(string genreA,string genreB,double bpm,CancellationToken ct=default){var examples=(await ReadAsync(ct)).Where(e=>e.Good==true&&Math.Abs(e.BpmA-bpm)<15&&e.GenreA.Equals(genreA,StringComparison.OrdinalIgnoreCase)&&e.GenreB.Equals(genreB,StringComparison.OrdinalIgnoreCase)).Select(e=>e.OverlapBars).Order().ToArray();return examples.Length<3?null:examples[examples.Length/2];}
}
