using System.Globalization;

namespace Cratebase.Analysis;

public sealed record TempoAnchor(double SourceMs,double TargetMs);
public enum OfflineTempoProfile { Fine, Percussive, SampleRate }

/// <summary>Two-pass offline timing, with measured kick anchors when available.</summary>
public static class OfflineTempoRenderer
{
    public static bool NeedsStretch(double tempo,double durationMs,bool elastic)=>elastic||Math.Abs(tempo-1)*durationMs>2;
    public static async Task RenderAsync(string ffmpeg,string executable,string source,string output,double entryMs,double durationMs,double tempo,IReadOnlyList<TempoAnchor>? anchors,CancellationToken ct,OfflineTempoProfile profile=OfflineTempoProfile.Fine)
    {
        if(!double.IsFinite(entryMs)||!double.IsFinite(durationMs)||!double.IsFinite(tempo)||entryMs<0||durationMs<500||tempo is <.94 or >1.06)throw new ArgumentException("Ungültiges Offline-Tempo-Fenster.");
        if(profile==OfflineTempoProfile.SampleRate){await SampleRateTempoRenderer.RenderAsync(ffmpeg,source,output,entryMs,durationMs,tempo,anchors,ct);return;}
        var input=output+".input.wav";var map=output+".map.txt";
        string N(double value)=>value.ToString("0.#########",CultureInfo.InvariantCulture);
        try
        {
            await TransitionRenderer.RunAsync(ffmpeg,["-nostdin","-v","error","-y","-i",source,"-af",AudioSampleClock.Slice(entryMs,entryMs+durationMs*tempo),"-ac","2","-ar","44100","-c:a","pcm_f32le",input],ct);
            var args=new List<string>{"--quiet"};
            args.AddRange(profile==OfflineTempoProfile.Percussive?["--fast","--crisp","6"]:["--fine","--centre-focus"]);
            args.AddRange(["--tempo",N(tempo)]);
            if(anchors is {Count:>=24})
            {
                var points=new List<(long Source,long Target)>{(0,0)};
                foreach(var anchor in anchors.OrderBy(p=>p.SourceMs))
                {
                    var s=(long)Math.Round(anchor.SourceMs*44.1);var t=(long)Math.Round(anchor.TargetMs*44.1);
                    if(!double.IsFinite(anchor.SourceMs)||!double.IsFinite(anchor.TargetMs)||s<=points[^1].Source||t<=points[^1].Target||s>=(long)(durationMs*tempo*44.1)||t>=(long)(durationMs*44.1))continue;
                    // A map may refine timing, not invent a drastic local tempo jump.
                    var slope=(s-points[^1].Source)/(double)(t-points[^1].Target);if(slope is <.9 or >1.1)continue;
                    points.Add((s,t));
                }
                var end=((long)Math.Round(durationMs*tempo*44.1),(long)Math.Round(durationMs*44.1));
                if(end.Item1>points[^1].Source&&end.Item2>points[^1].Target)points.Add(end);
                await File.WriteAllLinesAsync(map,points.Select(p=>$"{p.Source} {p.Target}"),ct);args.Add("--timemap");args.Add(map);
            }
            args.Add(input);args.Add(output);await TransitionRenderer.RunAsync(executable,args.ToArray(),ct);
        }
        finally{if(File.Exists(input))File.Delete(input);if(File.Exists(map))File.Delete(map);}
    }
}
