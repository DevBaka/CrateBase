using Cratebase.Core.Models;

namespace Cratebase.Analysis;

public sealed record PhraseBoundary(long PositionMs,double Strength,bool Break,bool AudioEvidence=true);
public sealed record ElectronicStructure(double Bpm,long GridMs,IReadOnlyList<PhraseBoundary> Phrases,double Confidence,double IntroBass=0,double OutroBass=0);

/// <summary>Three-band energy novelty on a four-beat bar grid. Does not assume every change is 32 bars.</summary>
public static class ElectronicPhraseAnalyzer
{
    public static ElectronicStructure Analyze(WaveformData wave,long duration,double bpm,long? gridMs=null)
    {
        if(duration<=0||bpm is <40 or >300||!double.IsFinite(bpm)||wave.Columns.Count<64)
            throw new ArgumentException("Für die Phrasenanalyse werden Audioenergie, Dauer und BPM (40–300) benötigt.");
        var columns=wave.Columns;bpm=RefineTempo(wave,duration,bpm);var beat=60000/bpm;var bar=beat*4;
        double Energy(double ms,int band)
        {
            var c=columns[Math.Clamp((int)(ms/duration*columns.Count),0,columns.Count-1)];
            return band==0?c.Low:band==1?c.Mid:c.High;
        }
        var offset=(double)(gridMs??0);
        if(gridMs==null)
        {
            // Analyze positive bass onsets at decode resolution, not the downsampled display.
            // A kick's peak is later than its onset; using energy maxima alone shifts bass swaps.
            var resolution=duration/(double)columns.Count;
            var onset=new double[columns.Count];
            for(var i=1;i<columns.Count;i++)onset[i]=Math.Max(0,columns[i].Low-columns[Math.Max(0,i-2)].Low);
            double best=-1;
            for(var phase=0.0;phase<beat;phase+=Math.Max(2,Math.Min(10,resolution/2)))
            {
                double score=0;var samples=0;
                for(var t=phase+beat;t<Math.Min(duration,180000);t+=beat)
                {
                    var index=Math.Clamp((int)Math.Round(t/resolution),0,onset.Length-1);
                    score+=onset[index];samples++;
                }
                score/=Math.Max(1,samples);
                if(score>best){best=score;offset=phase;}
            }
            // Four candidate bar phases: favor changes/accented downbeats over assuming beat one at 0.
            var beatOffset=offset;double bestBar=double.NegativeInfinity;
            for(var phase=0;phase<4;phase++)
            {
                var candidate=beatOffset+phase*beat;double score=0;
                for(var t=candidate+bar;t<Math.Min(duration,180000)-bar;t+=bar)
                {
                    var before=Energy(t-beat*.5,0);var after=Energy(t+beat*.5,0);
                    score+=Math.Abs(after-before)+Math.Max(0,after-before)*.5;
                }
                if(score>bestBar){bestBar=score;offset=candidate;}
            }
        }
        offset=((offset%bar)+bar)%bar;
        var bars=new List<double[]>();
        for(var t=offset;t+bar<=duration;t+=bar)
        {
            var energy=new double[3];for(var k=0;k<32;k++)for(var band=0;band<3;band++)energy[band]+=Energy(t+(k+.5)*bar/32,band)/32;
            bars.Add(energy);
        }
        var boundaries=new List<PhraseBoundary>();
        for(var i=4;i<bars.Count-4;i++)
        {
            double novelty=0;
            for(var band=0;band<3;band++)
            {
                var before=Enumerable.Range(i-4,4).Average(n=>bars[n][band]);var after=Enumerable.Range(i,4).Average(n=>bars[n][band]);
                novelty+=Math.Abs(after-before)/(before+after+.03)*(band==0?1.5:1);
            }
            var dip=bars[i-1][0]<Enumerable.Range(i-4,3).Average(n=>bars[n][0])*.65;
            var periodic=i%32==0?.25:i%16==0?.18:i%8==0?.1:0;
            if(novelty>.3||dip||periodic>0)boundaries.Add(new((long)(offset+i*bar),novelty+periodic+(dip?.25:0),dip,novelty>.3||dip));
        }
        var selected=new List<PhraseBoundary>();
        foreach(var candidate in boundaries.OrderByDescending(p=>p.Strength))
            if(selected.All(p=>Math.Abs(p.PositionMs-candidate.PositionMs)>=bar*4))selected.Add(candidate);
        return new(bpm,(long)offset,selected.OrderBy(p=>p.PositionMs).ToArray(),gridMs.HasValue?.8:.45,bars.Take(16).Select(x=>x[0]).DefaultIfEmpty().Average(),bars.TakeLast(16).Select(x=>x[0]).DefaultIfEmpty().Average());
    }

    // Correct small metadata rounding errors using long-range kick-onset coherence. This is
    // deliberately bounded: a melody or a half-time section must not double the playback tempo.
    public static double RefineTempo(WaveformData wave,long duration,double metadataBpm)
    {
        if(wave.Columns.Count<256||duration<30000||metadataBpm is <40 or >300||!double.IsFinite(metadataBpm))return metadataBpm;
        var resolution=duration/(double)wave.Columns.Count;var count=Math.Min(wave.Columns.Count,(int)(180000/resolution));
        var onset=new double[count];for(var i=2;i<count;i++)onset[i]=Math.Max(0,wave.Columns[i].Low-wave.Columns[i-2].Low);
        if(onset.Max()<.025)return metadataBpm;
        double Score(double bpm)
        {
            var beat=60000/bpm;double best=0;
            for(var phase=0;phase<48;phase++)
            {
                double sum=0;var n=0;
                for(var time=beat*(2+phase/48.0);time<count*resolution;time+=beat)
                {var index=Math.Clamp((int)Math.Round(time/resolution),1,count-2);sum+=Math.Max(onset[index],Math.Max(onset[index-1],onset[index+1]));n++;}
                best=Math.Max(best,sum/Math.Max(1,n));
            }return best;
        }
        var baseline=Score(metadataBpm);var bestScore=baseline;var chosen=metadataBpm;
        for(var step=-12;step<=12;step++)
        {var bpm=metadataBpm*(1+step*.0005);if(bpm is <40 or >300)continue;var score=Score(bpm);if(score>bestScore){bestScore=score;chosen=bpm;}}
        return bestScore>baseline*1.15?chosen:metadataBpm;
    }

    public static IReadOnlyList<Track> Order(IReadOnlyList<Track> tracks,IReadOnlyDictionary<long,ElectronicStructure> structures,SetPlanningOptions options,CancellationToken ct)
    {
        List<Track>? best=null;double bestCost=double.PositiveInfinity;
        foreach(var seed in tracks.OrderBy(t=>t.Bpm).Take(32))
        {
            var route=new List<Track>{seed};var remaining=tracks.Where(t=>t.Id!=seed.Id).ToList();double cost=ClubSetPlanner.EnergyCost(seed,0,options.EnergyFlow);
            while(remaining.Count>0)
            {
                ct.ThrowIfCancellationRequested();var a=route[^1];
                var progress=route.Count/(double)Math.Max(1,tracks.Count-1);
                var candidates=remaining.Select(b=>(Track:b,Fit:ClubSetPlanner.Assess(a,b,options)))
                    .Select(x=>(x.Track,Cost:(x.Fit.Allowed?x.Fit.Cost:1000+Math.Abs((a.Bpm??128)-(x.Track.Bpm??128))*10)+Math.Abs(structures[a.Id].OutroBass-structures[x.Track.Id].IntroBass)*8+ClubSetPlanner.EnergyCost(x.Track,progress,options.EnergyFlow)))
                    .OrderBy(x=>x.Cost).ThenBy(x=>x.Track.Id).ToArray();
                route.Add(candidates[0].Track);remaining.Remove(candidates[0].Track);cost+=candidates[0].Cost;
            }
            if(best==null||route.Count>best.Count||route.Count==best.Count&&cost<bestCost){best=route;bestCost=cost;}
        }
        return best??[];
    }

    public static void PlanPair(Track a,Track b,ElectronicStructure sa,ElectronicStructure sb,SetPlanEntry outgoing,SetPlanEntry incoming)
    {
        var bar=240000/sa.Bpm;var incomingBar=240000/sb.Bpm;
        var count=ElectronicTransitionPlanner.OverlapBars(a,b,"genre");
        while(count>2&&(count*bar>a.DurationMs*.25||count*incomingBar>b.DurationMs*.25))count/=2;
        var fade=Math.Min(a.DurationMs,sa.GridMs+Math.Floor((a.DurationMs-sa.GridMs)/bar)*bar);
        var start=Math.Max(0,fade-count*bar);var trade=start+(fade-start)*.5;
        outgoing.PlayMs=(long)start;outgoing.BassTradeMs=(long)trade;outgoing.FadeOutMs=(long)fade;
        incoming.MixInMs=Math.Clamp(sb.GridMs,0,Math.Max(0,b.DurationMs-(long)((fade-start)*sa.Bpm/sb.Bpm)-1));
        outgoing.AnalysisNote=$"Intro/Outro: {count} Takte, kurzer Basswechsel · Keine Sprünge zu Drops im Trackinneren · Bitte prüfen: Beat-/Taktphase, Vocals und Lautheit";
    }
}
