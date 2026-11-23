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
        var columns=wave.Columns;var beat=60000/bpm;var bar=beat*4;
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
        var bar=240000/sa.Bpm;var overlap=Math.Min(16*bar,110000); // sixteen bars; short one-beat bass swap inside it
        var boundary=sa.Phrases.Where(p=>p.AudioEvidence&&p.PositionMs>a.DurationMs*.55&&p.PositionMs<a.DurationMs-bar*4&&p.PositionMs>=bar*12)
            .OrderByDescending(p=>p.Strength+p.PositionMs/(double)a.DurationMs*.5).FirstOrDefault();
        var trade=boundary?.PositionMs??(long)(sa.GridMs+Math.Floor((a.DurationMs-sa.GridMs-4*bar)/bar)*bar);
        var fade=Math.Clamp(trade+4*bar,Math.Min(1000,a.DurationMs),a.DurationMs);
        var start=Math.Max(0,fade-overlap);trade=(long)Math.Clamp(trade,start,fade-1);
        var preTrade=(trade-start)*sa.Bpm/sb.Bpm;
        var drop=sb.Phrases.Where(p=>p.AudioEvidence&&p.PositionMs>=preTrade&&p.PositionMs<b.DurationMs*.5&&p.PositionMs-preTrade+(fade-start)*sa.Bpm/sb.Bpm<b.DurationMs)
            .OrderByDescending(p=>p.Strength).FirstOrDefault();
        var entry=drop==null?sb.GridMs:(long)(drop.PositionMs-preTrade);
        outgoing.PlayMs=(long)start;outgoing.BassTradeMs=(long)trade;outgoing.FadeOutMs=(long)fade;
        incoming.MixInMs=Math.Clamp(entry,0,Math.Max(0,b.DurationMs-(long)((fade-start)*sa.Bpm/sb.Bpm)-1));
        var bars=(fade-start)/bar;
        var warnings=new List<string>();
        if(sa.Confidence<=.5||sb.Confidence<=.5)warnings.Add("Beat-/Taktphase geschätzt");
        if(boundary==null)warnings.Add("Ausstieg nur aus Taktraster; kein starker Strukturwechsel");
        if(drop==null)warnings.Add("Einstieg ohne passenden erkannten Strukturwechsel");
        outgoing.AnalysisNote=$"Audio-Phrasen: {bars:0.#}-Takt-Blend, kurzer Basswechsel · Vocals und Lautheit nicht geprüft"+(warnings.Count==0?" · Strukturwechsel ausgerichtet":" · Bitte prüfen: "+string.Join("; ",warnings));
    }
}
