using Cratebase.Core.Models;
namespace Cratebase.Analysis;

public sealed record BeatTimingPoint(double PositionMs,double OffsetMs,double Confidence);
public sealed record BeatTimingReport(IReadOnlyList<BeatTimingPoint> Points,double DriftMs,double OffsetMs,bool Stable)
{
    public bool HasEvidence=>Points.Count>=2;
}
/// <summary>Measures local bass-onset phase against a constant grid. Not a kick/vocal classifier.</summary>
public static class BeatDriftAnalyzer
{
    public static BeatTimingReport Analyze(WaveformData wave,long duration,double bpm,double grid,double from,double to)
    {
        if(wave.Columns.Count<128||duration<=0||bpm is <40 or >300||!double.IsFinite(bpm))return new([],0,0,false);
        var step=duration/(double)wave.Columns.Count;var beat=60000/bpm;var window=beat*32;
        var flux=new double[wave.Columns.Count];for(var i=2;i<flux.Length;i++)flux[i]=Math.Max(0,wave.Columns[i].Low-wave.Columns[i-2].Low);
        from=Math.Max(0,from);to=Math.Min(duration,to);var points=new List<BeatTimingPoint>();
        for(var start=from;start+beat*16<=to;start+=window*.5)
        {
            var end=Math.Min(to,start+window);var first=Math.Clamp((int)(start/step),0,flux.Length-1);var last=Math.Clamp((int)(end/step),first+1,flux.Length);
            var maximum=0.0;var average=0.0;for(var i=first;i<last;i++){maximum=Math.Max(maximum,flux[i]);average+=flux[i];}average/=(last-first);
            if(maximum<.025)continue;
            var best=0.0;var phase=0.0;
            for(var offset=-beat*.5;offset<beat*.5;offset+=Math.Max(3,step))
            {
                var origin=grid+offset;var time=origin+Math.Ceiling((start-origin)/beat)*beat;double score=0;var n=0;
                for(;time<end;time+=beat){var index=Math.Clamp((int)Math.Round(time/step),1,flux.Length-2);score+=Math.Max(flux[index],Math.Max(flux[index-1],flux[index+1]));n++;}
                score/=Math.Max(1,n);if(score>best){best=score;phase=offset;}
            }
            if(best<maximum*.18||best<average*2.5)continue;
            var confidence=Math.Clamp((best/Math.Max(.001,maximum)),0,1);
            // Unwrap neighboring phases so an accumulating drift does not look like a sudden jump.
            if(points.Count>0){while(phase-points[^1].OffsetMs>beat*.5)phase-=beat;while(phase-points[^1].OffsetMs< -beat*.5)phase+=beat;}
            points.Add(new((start+end)*.5,phase,confidence));
        }
        var drift=points.Count<2?0:points.Max(p=>p.OffsetMs)-points.Min(p=>p.OffsetMs);
        var baseline=points.Count==0?0:points.Select(p=>p.OffsetMs).Order().ElementAt(points.Count/2);
        return new(points,drift,baseline,points.Count>=2&&drift<=Math.Max(25,beat*.08));
    }
}
