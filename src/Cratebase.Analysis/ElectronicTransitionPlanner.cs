using Cratebase.Core.Models;

namespace Cratebase.Analysis;

public sealed record ElectronicMixPlan(double StartMs,double TradeMs,double EndMs,double IncomingMs,
    int OverlapBars,double Confidence,string Profile,IReadOnlyList<string> Warnings,double? OutgoingReleaseMs=null,IReadOnlyList<BassBridge>? BassBridges=null);
/// <summary>Temporary B bass ownership during a short measured A fill, on A's source clock.</summary>
public sealed record BassBridge(double StartMs,double EndMs);

/// <summary>Arrangement-aware planning. Mid-band density is a conflict warning, never a claimed vocal detector.</summary>
public static class ElectronicTransitionPlanner
{
    public static int OverlapBars(Track a,Track b,string style)
    {
        var genre=$"{a.GenreRaw} {a.SubGenre} {a.RelativePath} {b.GenreRaw} {b.SubGenre} {b.RelativePath}".ToLowerInvariant();
        var fast=new[]{"hardstyle","hands up","handsup","big room","bigroom","melbourne","hardcore","hardtekk"}.Any(genre.Contains);
        // "Short" describes the bass handoff, not a short overall blend.
        return style=="smooth"?32:!fast&&(genre.Contains("techno")||genre.Contains("house"))?32:16;
    }
    public static ElectronicMixPlan Plan(Track a,Track b,WaveformData wa,WaveformData wb,ElectronicStructure sa,ElectronicStructure sb,string style,double earliestStartMs=0,int requestedBars=0)
    {
        if(wa.Columns.Count==0||wb.Columns.Count==0)throw new ArgumentException("Audioenergie für Intro/Outro fehlt.");
        var tempo=sa.Bpm/sb.Bpm;var bar=240000/sa.Bpm;var incomingBar=240000/sb.Bpm;
        double Energy(WaveformColumn c)=>Math.Max(c.Low,Math.Max(c.Mid,c.High));
        (double First,double Last) Audible(WaveformData w,long duration)
        {
            if(w.DurationMs>0)duration=w.DurationMs;
            var threshold=Math.Max(.008,w.Columns.Max(Energy)*.04);var first=0;var last=w.Columns.Count-1;
            while(first<last&&Energy(w.Columns[first])<threshold)first++;
            while(last>first&&Energy(w.Columns[last])<threshold)last--;
            return(first/(double)w.Columns.Count*duration,(last+1)/(double)w.Columns.Count*duration);
        }
        double Mean(WaveformData w,long duration,double from,double to,int band)
        {
            if(w.DurationMs>0)duration=w.DurationMs;
            var start=Math.Clamp((int)(from/duration*w.Columns.Count),0,w.Columns.Count-1);
            var end=Math.Clamp((int)(to/duration*w.Columns.Count),start+1,w.Columns.Count);
            double sum=0;for(var i=start;i<end;i++){var c=w.Columns[i];sum+=band==0?c.Low:band==1?c.Mid:band==3?c.High:Energy(c);}return sum/(end-start);
        }
        // Arrangement density must not confuse a mastering fade or a louder kick
        // with the return of vocals/melody. Compare spectral balance as well as level.
        double Density(WaveformData w,long duration,double from,double to)
        {
            var mid=Mean(w,duration,from,to,1);
            return mid/Math.Max(.001,mid+Mean(w,duration,from,to,0)+Mean(w,duration,from,to,3));
        }
        var audibleA=Audible(wa,a.DurationMs);var audibleB=Audible(wb,b.DurationMs);
        // Never search the middle of B for a strong drop. Skip leading silence only,
        // then take its first complete bar. A always exits in its final quarter.
        var incoming=Math.Max(0,sb.GridMs+Math.Ceiling(Math.Max(0,audibleB.First-sb.GridMs)/incomingBar)*incomingBar);
        var endA=sa.GridMs+Math.Floor((Math.Min(a.DurationMs,audibleA.Last)-sa.GridMs)/bar)*bar;
        var introLimit=Math.Min(audibleB.Last,Math.Min(incoming+32*incomingBar,b.DurationMs*.25));
        var outroFloor=Math.Max(earliestStartMs,a.DurationMs*.75);
        var tailMid=Mean(wa,a.DurationMs,Math.Max(0,endA-4*bar),endA,1);
        var tailDensity=Density(wa,a.DurationMs,Math.Max(0,endA-4*bar),endA);
        for(var n=4;endA-(n+2)*bar>=outroFloor;n++)
        {
            var at=endA-(n+2)*bar;
            var mid=Math.Min(Mean(wa,a.DurationMs,at,at+bar,1),Mean(wa,a.DurationMs,at+bar,at+2*bar,1));
            var density=Math.Min(Density(wa,a.DurationMs,at,at+bar),Density(wa,a.DurationMs,at+bar,at+2*bar));
            if(mid>tailMid*1.65+.03&&density>tailDensity+.1){outroFloor=Math.Max(outroFloor,at+2*bar);break;}
        }
        var baseMid=Mean(wb,b.DurationMs,incoming,incoming+4*incomingBar,1);
        var baseEnergy=Mean(wb,b.DurationMs,incoming,incoming+4*incomingBar,2);
        var baseDensity=Density(wb,b.DurationMs,incoming,incoming+4*incomingBar);
        for(var n=4;incoming+(n+2)*incomingBar<=introLimit;n++)
        {
            var at=incoming+n*incomingBar;
            var mid=Math.Min(Mean(wb,b.DurationMs,at,at+incomingBar,1),Mean(wb,b.DurationMs,at+incomingBar,at+2*incomingBar,1));
            var density=Math.Min(Density(wb,b.DurationMs,at,at+incomingBar),Density(wb,b.DurationMs,at+incomingBar,at+2*incomingBar));
            if(mid>baseMid*1.65+.03&&density>baseDensity+.1){introLimit=at;break;}
        }
        var desired=requestedBars>0?requestedBars:OverlapBars(a,b,style);var bars=desired;
        while(bars>2&&(bars*bar>endA-outroFloor||bars*incomingBar>introLimit-incoming))bars/=2;
        var length=bars*bar;var startA=endA-length;
        if(startA<outroFloor||endA<=startA||incoming+length*tempo>introLimit+1)
            throw new ArgumentException("Kein ausreichend langes zukünftiges Intro/Outro-Fenster; normale Wiedergabe bleibt aktiv.");
        var trade=startA+length*.5;
        var warnings=new List<string>();
        if(sa.Confidence<.65||sb.Confidence<.65)warnings.Add("Beat 1/Taktphase geschätzt – Raster vorhören und bei Bedarf verschieben");
        if(bars<desired)warnings.Add("Überlappung auf das verfügbare Intro/Outro gekürzt; kein Sprung zu einem späteren Drop");
        if(!sa.Phrases.Any(p=>p.AudioEvidence&&Math.Abs(p.PositionMs-startA)<bar))warnings.Add("Outro aus dem Endabschnitt begrenzt; kein belegter Strukturwechsel am Start");
        if(Math.Min(Mean(wa,a.DurationMs,startA,endA,1),Mean(wb,b.DurationMs,incoming,incoming+length*tempo,1))>.25)
            warnings.Add("Dichte Mitten im Intro/Outro: mögliche Vocal-/Melodiekollision; keine sichere Vocalerkennung");
        var fit=ClubSetPlanner.Assess(a,b,new(MaxBpmStep:50,AllowGenreChanges:true));if(!fit.Allowed||fit.Cost>=8)warnings.Add(fit.Explanation);
        return new(startA,trade,endA,incoming,bars,Math.Min(sa.Confidence,sb.Confidence),$"Intro → Outro · {bars} Takte · "+(style=="smooth"?"sanfter Basswechsel":"kurzer Basswechsel"),warnings);
    }
}
