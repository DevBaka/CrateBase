namespace Cratebase.Analysis;
public sealed record ElasticKickAlignment(double StartMs,double IncomingMs,double EndMs,double SourceEndMs,TempoAnchor[] Anchors,double Coverage,double DriftMs)
{
    public double Tempo=>(SourceEndMs-IncomingMs)/(EndMs-StartMs);
    public double SourceAtTarget(double absoluteTarget){var t=absoluteTarget-StartMs;return IncomingMs+Interpolate(Anchors,t);}
    public static double TargetAtSource(IReadOnlyList<TempoAnchor> points,double source){if(points.Count==0)return source;if(source<=points[0].SourceMs)return points[0].TargetMs+source-points[0].SourceMs;for(var i=1;i<points.Count;i++)if(source<=points[i].SourceMs){var a=points[i-1];var b=points[i];return a.TargetMs+(source-a.SourceMs)/(b.SourceMs-a.SourceMs)*(b.TargetMs-a.TargetMs);}return points[^1].TargetMs+source-points[^1].SourceMs;}
    public static double Interpolate(IReadOnlyList<TempoAnchor> points,double target){if(points.Count==0)return target;if(target<=points[0].TargetMs)return points[0].SourceMs+target-points[0].TargetMs;for(var i=1;i<points.Count;i++)if(target<=points[i].TargetMs){var a=points[i-1];var b=points[i];return a.SourceMs+(target-a.TargetMs)/(b.TargetMs-a.TargetMs)*(b.SourceMs-a.SourceMs);}return points[^1].SourceMs+target-points[^1].TargetMs;}

}
/// <summary>Beat-model guidance is verified independently against separated low-drum attacks. Maps each supported kick rather than demanding constant tempo.</summary>
public static class ElasticKickMap
{
    private sealed record Kick(int Beat,double Time,double Strength);
    private static List<Kick> Detect(StemEnergyWindow w,TrackRhythm model,double from,double to,double bpm)
    {
        if(w.DrumEnvelope is not {} low||w.DrumAttack is not {} attack||low.Length!=attack.Length||w.DrumStepMs<=0)return [];
        var predictions=model.BeatsMs.Where((t,i)=>t>=from-100&&t<=to+100&&i<model.BeatConfidence.Length&&model.BeatConfidence[i]>=.5).Order().ToArray();if(predictions.Length<24)return [];
        var period=60000/bpm;var kicks=new List<Kick>();var beat=0;var previous=predictions[0];
        foreach(var prediction in predictions){if(prediction!=previous){var distance=(prediction-previous)/period;var steps=(int)Math.Round(distance);if(steps is <1 or >8||Math.Abs(distance-steps)>.2)return [];beat+=steps;}previous=prediction;
            var lo=Math.Max(2,(int)((prediction-Math.Min(80,period*.2)-w.DrumStartMs)/w.DrumStepMs));var hi=Math.Min(low.Length-1,(int)((prediction+Math.Min(80,period*.2)-w.DrumStartMs)/w.DrumStepMs));if(hi<=lo)continue;
            double Score(int i)=>Math.Max(0,low[i]-low[i-2])*Math.Max(0,attack[i]-attack[i-2]);var best=lo;for(var i=lo+1;i<=hi;i++)if(Score(i)>Score(best))best=i;
            kicks.Add(new(beat,w.DrumStartMs+best*w.DrumStepMs,Score(best)));
        }
        if(kicks.Count<24)return [];var reference=kicks.Select(k=>k.Strength).Order().ElementAt((int)((kicks.Count-1)*.7));if(reference<1e-10)return [];
        return kicks.Where(k=>k.Strength>=reference*.2).ToList();
    }
    public static double[] MeasuredKicks(StemEnergyWindow window,TrackRhythm rhythm,double from,double to,double bpm)=>Detect(window,rhythm,from,to,bpm).Select(k=>k.Time).ToArray();
    public static ElasticKickAlignment? Analyze(StemEnergyWindow a,StemEnergyWindow b,TrackRhythm ra,TrackRhythm rb,double bpmA,double bpmB,double start,double end,double entry)
    {
        if(bpmA is <40 or >300||bpmB is <40 or >300||end<=start)return null;var nominal=bpmA/bpmB;if(nominal is <.94 or >1.06)return null;
        var aa=Detect(a,ra,start,end,bpmA);var bb=Detect(b,rb,entry,entry+(end-start)*nominal,bpmB);if(aa.Count<24||bb.Count<24)return null;
        var firstA=aa.MinBy(k=>Math.Abs(k.Time-start))!;var firstB=bb.MinBy(k=>Math.Abs(k.Time-entry))!;
        if(Math.Abs(firstA.Time-start)>60000/bpmA*.2||Math.Abs(firstB.Time-entry)>60000/bpmB*.2)return null;
        bool Downbeat(TrackRhythm rhythm,Kick kick,double bpm)=>rhythm.DownbeatsMs.Where((t,i)=>i<rhythm.DownbeatConfidence.Length&&rhythm.DownbeatConfidence[i]>=.5).Any(t=>Math.Abs(t-kick.Time)<=60000/bpm*.25);
        if(!Downbeat(ra,firstA,bpmA)||!Downbeat(rb,firstB,bpmB))return null;

        var pairs=new List<(Kick A,Kick B)>();foreach(var ka in aa.Where(k=>k.Beat>=firstA.Beat)){var kb=bb.FirstOrDefault(k=>k.Beat-firstB.Beat==ka.Beat-firstA.Beat);if(kb!=null)pairs.Add((ka,kb));}
        var expected=(end-start)*bpmA/60000;var coverage=pairs.Count/Math.Max(1,expected);if(pairs.Count<24||coverage<.85)return null;
        if(pairs.Take(8).Count(p=>p.A.Beat-firstA.Beat<8)<7||pairs[^1].A.Time<end-60000/bpmA*2)return null;
        for(var i=1;i<pairs.Count;i++){var gap=pairs[i].A.Beat-pairs[i-1].A.Beat;if(gap>4)return null;var slope=(pairs[i].B.Time-pairs[i-1].B.Time)/(pairs[i].A.Time-pairs[i-1].A.Time);if(slope is <.94 or >1.06)return null;}
        var targetEnd=pairs[^1].A.Time;var sourceEnd=pairs[^1].B.Time;var tempo=(sourceEnd-firstB.Time)/(targetEnd-firstA.Time);if(tempo is <.94 or >1.06)return null;
        var offsets=pairs.Select(p=>(p.B.Time-firstB.Time)/nominal-(p.A.Time-firstA.Time)).ToArray();
        return new(firstA.Time,firstB.Time,targetEnd,sourceEnd,pairs.Select(p=>new TempoAnchor(p.B.Time-firstB.Time,p.A.Time-firstA.Time)).ToArray(),coverage,offsets.Max()-offsets.Min());
    }
}
