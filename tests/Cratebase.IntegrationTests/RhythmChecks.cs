using System.Text.Json;
using Cratebase.Analysis;
internal static class RhythmChecks
{
    public static void Run()
    {
        TrackRhythm Report(double phase=137,double bpm=128,bool ambiguous=false)
        {
            var beats=Enumerable.Range(0,400).Select(i=>Math.Round((phase+i*60000/bpm)/20)*20).ToArray();
            var down=beats.Where((_,i)=>i%4==2||ambiguous&&i%4==0).ToArray();
            return new(1,"fixture","cpu",beats,down,beats.Select(_=>.9).ToArray(),down.Select(_=>.9).ToArray(),190000,0);
        }
        var fit=Report().Fit(1000,90000,128);
        Check(fit.Reliable&&Math.Abs(fit.Bpm-128)<.02&&Math.Abs(fit.GridMs-(137+2*60000d/128))<20,"Long-baseline fitting removes 20-ms output quantization and recovers the bar phase");
        Check(!Report(ambiguous:true).Fit(1000,90000,128).Reliable,"Competing downbeat phases are not called a reliable bar grid");
        Check(!Report(bpm:64).Fit(1000,90000,128).Reliable,"Half-time model output cannot silently replace a four-on-the-floor grid");
        var normal=Report();var extra=normal.BeatsMs.Concat(normal.BeatsMs.Where((_,i)=>i<8).Select(t=>t+60000d/128/2)).Order().ToArray();
        var noisy=normal with{BeatsMs=extra,BeatConfidence=extra.Select(_=>.9).ToArray()};
        Check(noisy.Fit(1000,16000,128).BeatReliable,"Occasional extra eighth-note predictions do not invalidate an otherwise regular kick grid");
        double[] intro=[1040,1280,1480,1700,1880,2140,2320,2540,2960,3380,3780,4200,4620,5040,5440,5860,6280,6700,7120,7540,7940,8360,8780,9200,9620,10040,10440,10860,11280,11700,12120,12540,12940,13360,13780,14220];
        var subdivided=new TrackRhythm(1,"fixture","cpu",intro,[],intro.Select(_=>.9).ToArray(),[],15000,0).Fit(894,14227,144);
        Check(subdivided.BeatReliable&&Math.Abs(subdivided.Bpm-144)<.15,"A short intro with early extra subdivisions retains the tempo supported by its later full beats");
    }
    public static async Task ResearchAsync(string directory)
    {
        using var tracks=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(directory,"tracks.json")));
        foreach(var track in tracks.RootElement.EnumerateArray())
        {
            var id=track.GetProperty("id").GetInt64();var bpm=track.GetProperty("bpm").GetDouble();
            var report=JsonSerializer.Deserialize<TrackRhythm>(await File.ReadAllTextAsync(Path.Combine(directory,id+".json")),new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            Console.WriteLine(JsonSerializer.Serialize(new{id,title=track.GetProperty("title").GetString(),intro=report.Fit(0,Math.Min(90000,report.DurationMs),bpm),outro=report.Fit(Math.Max(0,report.DurationMs-90000),report.DurationMs,bpm)}));
        }
    }
    private static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);}
}
