using System.Globalization;
using Cratebase.Core.Models;
namespace Cratebase.Analysis;

/// <summary>Continuous offline audition at one explicit target tempo; not a live deck engine.</summary>
public sealed class ContinuousSetRenderer(string ffmpeg)
{
    public async Task RenderAsync(IReadOnlyList<Track> tracks,IReadOnlyList<SetPlanEntry> entries,IReadOnlyList<string> sources,string destination,IProgress<string>? progress,CancellationToken ct)
    {
        if(tracks.Count<2||tracks.Count!=entries.Count||tracks.Count!=sources.Count)throw new ArgumentException("Mindestens zwei vollständig zugeordnete Tracks benötigt.");
        var target=tracks[0].Bpm??0;if(!double.IsFinite(target)||target<=0)throw new ArgumentException("BPM des ersten Tracks fehlen.");
        foreach(var track in tracks)if(track.Bpm is not >0||!double.IsFinite(track.Bpm.Value)||target/track.Bpm.Value is <.8 or >1.25)throw new ArgumentException("Set-Vorschau mit festem Tempo benötigt bekannte BPM und höchstens −20/+25 % Anpassung je Track.");
        for(var i=0;i<tracks.Count;i++){if(entries[i].TrackId!=tracks[i].Id||!File.Exists(sources[i]))throw new ArgumentException("Track-Zuordnung oder Quelldatei fehlt.");entries[i].Validate(tracks[i]);}
        if(SetTransitionAudit.Inspect(entries,tracks.DistinctBy(t=>t.Id).ToDictionary(t=>t.Id)).Transitions.Any(t=>t.NeedsReview))throw new ArgumentException("Zuerst die technischen Prüfpunkte des Set-Plans korrigieren; Dreifachüberblendungen werden nicht automatisch verändert.");
        var folder=Path.GetDirectoryName(Path.GetFullPath(destination))!;Directory.CreateDirectory(folder);
        var estimatedBytes=tracks.Sum(t=>t.DurationMs/1000.0/(target/t.Bpm!.Value))*176400*2+50*1024*1024;
        if(new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace<estimatedBytes)throw new IOException("Nicht genug freier Speicher für die durchgehende Set-Vorschau.");
        var work=Path.Combine(folder,".set-render-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(work);
        var temporary=Path.Combine(work,"complete.flac");
        string N(double value)=>value.ToString("0.########",CultureInfo.InvariantCulture);
        try
        {
            var segments=new List<string>();double from=entries[0].MixInMs??0;
            async Task Segment(string path,double start,double end,double tempo)
            {
                if(end-start<1)return;var file=Path.Combine(work,$"{segments.Count:D4}.flac");
                await TransitionRenderer.RunAsync(ffmpeg,["-nostdin","-v","error","-i",path,"-af",$"atrim=start={N(start/1000)}:end={N(end/1000)},asetpts=PTS-STARTPTS,atempo={N(tempo)},aresample=44100","-ac","2","-c:a","flac",file],ct);segments.Add(file);
            }
            for(var i=0;i<tracks.Count;i++)
            {
                ct.ThrowIfCancellationRequested();progress?.Report($"Durchgehende Set-Vorschau {i+1}/{tracks.Count}: {tracks[i].DisplayTitle} · Ziel {target:0.##} BPM");
                var entry=entries[i];var tempo=target/tracks[i].Bpm!.Value;
                var end=i==tracks.Count-1?tracks[i].DurationMs:entry.PlayMs;
                if(from>end)throw new ArgumentException("Überblendung reicht in den nächsten Ausstieg hinein.");
                await Segment(sources[i],from,end,tempo);
                if(i==tracks.Count-1)break;
                var pair=Path.Combine(work,"pair.wav");await new TransitionRenderer(ffmpeg).RenderAsync(sources[i],sources[i+1],tracks[i],tracks[i+1],entry,entries[i+1],pair,ct);
                await Segment(pair,0,entry.FadeOutMs-entry.PlayMs,tempo);File.Delete(pair);
                from=(entries[i+1].MixInMs??entries[i+1].PlayMs)+(entry.FadeOutMs-entry.PlayMs)*tracks[i].Bpm!.Value/tracks[i+1].Bpm!.Value;
            }
            var manifest=Path.Combine(work,"segments.txt");await File.WriteAllLinesAsync(manifest,segments.Select(p=>"file '"+Path.GetFileName(p)+"'"),ct);
            await TransitionRenderer.RunAsync(ffmpeg,["-nostdin","-v","error","-f","concat","-safe","1","-i",manifest,"-c:a","flac",temporary],ct);
            ct.ThrowIfCancellationRequested();File.Move(temporary,destination,true);
        }
        finally{PrivateRuntimeFiles.DeleteChildDirectory(folder,work);}
    }
}
