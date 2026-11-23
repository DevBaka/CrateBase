using Cratebase.Core.Models;

namespace Cratebase.Analysis;

public sealed record PlannedTransitionReview(int Index,long TrackId,double OverlapSeconds,IReadOnlyList<string> Warnings)
{
    public bool NeedsReview=>Warnings.Count>0;
}
public sealed record SetTimelineReview(double DurationSeconds,IReadOnlyList<PlannedTransitionReview> Transitions);

/// <summary>Checks the same time/tempo mapping as TransitionRenderer, including adjacent overlaps.</summary>
public static class SetTransitionAudit
{
    public static SetTimelineReview Inspect(IReadOnlyList<SetPlanEntry> entries,IReadOnlyDictionary<long,Track> tracks)
    {
        var reviews=new List<PlannedTransitionReview>();double duration=0;
        for(var i=0;i<entries.Count;i++)
        {
            var entry=entries[i];var warnings=new List<string>();
            if(!tracks.TryGetValue(entry.TrackId,out var a)){reviews.Add(new(i,entry.TrackId,0,["Track wurde aus der Collection entfernt."]));continue;}
            try{entry.Validate(a);}catch(ArgumentException){warnings.Add("Marker liegen außerhalb des Tracks oder in falscher Reihenfolge.");}
            var incoming=entry.MixInMs??(i==0?0:entry.PlayMs);
            if(incoming<0||incoming>=a.DurationMs)warnings.Add("Einstieg liegt außerhalb des Tracks.");
            if(i==entries.Count-1){duration+=Math.Max(0,a.DurationMs-incoming)/1000.0;if(warnings.Count>0)reviews.Add(new(i,entry.TrackId,0,warnings));break;}
            var overlap=(entry.FadeOutMs-entry.PlayMs)/1000.0;
            duration+=Math.Max(0,entry.PlayMs-incoming)/1000.0;
            if(entry.PlayMs<incoming)warnings.Add("Ausstieg beginnt vor dem eigenen Einstieg.");
            if(overlap is <1 or >120)warnings.Add("Vorschau benötigt einen Übergang zwischen 1 und 120 Sekunden.");
            if(tracks.TryGetValue(entries[i+1].TrackId,out var b))
            {
                var tempo=a.Bpm is >0&&b.Bpm is >0?a.Bpm.Value/b.Bpm.Value:1;
                if(a.Bpm is not >0||b.Bpm is not >0)warnings.Add("BPM fehlen: keine zuverlässige Tempoausrichtung.");
                if(tempo is <.8 or >1.25)warnings.Add("Tempoanpassung überschreitet die Vorschaugrenze.");
                var nextIn=entries[i+1].MixInMs??entries[i+1].PlayMs;
                var nextEnd=nextIn+Math.Max(0,overlap)*tempo*1000;
                if(nextEnd>b.DurationMs)warnings.Add("Nächster Track endet während der Überblendung.");
                if(i+1<entries.Count-1&&entries[i+1].PlayMs<nextEnd)
                    warnings.Add("Drei Tracks würden gleichzeitig überlappen: nächsten Ausstieg später setzen oder Einstieg vorziehen.");
            }
            else warnings.Add("Nächster Track fehlt.");
            reviews.Add(new(i,entry.TrackId,overlap,warnings));
        }
        return new(duration,reviews);
    }
}
