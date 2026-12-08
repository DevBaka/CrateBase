using System.Diagnostics;
using System.Text.Json;
using Cratebase.Analysis;
using Cratebase.Core.Models;
using Cratebase.Server;
internal static class AutomixCorpusChecks
{
    private sealed record Item(long Id,string Title,string Artist,double Bpm,int DurationMs,string Genre,string File,string Group);
    public static async Task RunAsync(string manifest,string directory)
    {
        Directory.CreateDirectory(directory);var rows=JsonSerializer.Deserialize<Item[]>(await File.ReadAllTextAsync(manifest),new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var ffmpeg=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","tools","ffmpeg.exe");
        using var output=new StreamWriter(Path.Combine(directory,"results.jsonl"),append:true){AutoFlush=true};
        foreach(var group in rows.GroupBy(r=>r.Group))for(var i=0;i<group.Count()-1;i++)
        {
            var a=group.ElementAt(i);var b=group.ElementAt(i+1);var watch=Stopwatch.StartNew();
            try
            {
                Track Track(Item item)=>new(){Id=item.Id,Title=item.Title,Artist=item.Artist,Bpm=item.Bpm,DurationMs=item.DurationMs,GenreRaw=item.Genre,RelativePath=item.File};
                using var budget=new CancellationTokenSource(TimeSpan.FromMinutes(4));
                var result=await RoomMixRenderer.Prepare("corpus-"+a.Id+"-"+b.Id,directory,a.File,b.File,Track(a),Track(b),"genre",null,ffmpeg,budget.Token,allowStemBeatSync:true);
                var record=JsonSerializer.Serialize(new{group=group.Key,a=a.Title,b=b.Title,seconds=watch.Elapsed.TotalSeconds,plan=result.Info,file=result.File});await output.WriteLineAsync(record);Console.WriteLine(record);
            }
            catch(Exception ex){var record=JsonSerializer.Serialize(new{group=group.Key,a=a.Title,b=b.Title,seconds=watch.Elapsed.TotalSeconds,error=ex.Message});await output.WriteLineAsync(record);Console.WriteLine(record);}
        }
    }
}
