using Cratebase.Core.Models;

namespace Cratebase.Analysis;

public sealed record StemArrangementCandidate(ElectronicMixPlan Plan,double Score,bool Safe);
public sealed record StemArrangementPlan(ElectronicMixPlan Plan,bool Safe,double[] KickReturnsA,double[] KickReturnsB,IReadOnlyList<StemArrangementCandidate>? Candidates=null);

/// <summary>Joint intro/outro planning from measured drum, bass, other and vocal stems.
/// This is bounded audio analysis, not a language model guessing timestamps.</summary>
public static class StemArrangementPlanner
{
    private static double End(StemEnergyWindow w)=>w.StartMs+w.StepMs*w.Energy.Length;
    private static double Power(StemEnergyWindow w,double from,double to,int stem)
    {
        var lo=Math.Max(0,(int)Math.Floor((from-w.StartMs)/w.StepMs));
        var hi=Math.Min(w.Energy.Length,(int)Math.Ceiling((to-w.StartMs)/w.StepMs));
        if(hi<=lo)return 0;
        double sum=0;for(var i=lo;i<hi;i++)sum+=w.Energy[i][stem]*w.Energy[i][stem];return sum/(hi-lo);
    }
    private static double Energy(StemEnergyWindow w,double from,double to)
        =>Math.Sqrt(Power(w,from,to,0)+Power(w,from,to,1)+.5*Power(w,from,to,2));
    private static double Scale(StemEnergyWindow w)=>Math.Max(.0001,w.Energy.Select(e=>Math.Sqrt(e[0]*e[0]+e[1]*e[1]+.5*e[2]*e[2])).Order().ElementAt((int)((w.Energy.Length-1)*.8)));
    private static double DrumPower(StemEnergyWindow w,double from,double to)
    {
        if(w.DrumEnvelope is not {} low||w.DrumStepMs<=0)return Power(w,from,to,0);
        var first=Math.Max(0,(int)Math.Floor((from-w.DrumStartMs)/w.DrumStepMs));var last=Math.Min(low.Length,(int)Math.Ceiling((to-w.DrumStartMs)/w.DrumStepMs));
        if(last<=first)return 0;double sum=0;for(var n=first;n<last;n++)sum+=low[n]*low[n];return sum/(last-first);
    }
    public static bool HasKickBed(StemEnergyWindow w,double from,double bpm,int beats=8)
    {
        var beat=60000/bpm;if(from<w.StartMs-5||from+beats*beat>End(w)+5)return false;
        var powers=new List<double>();for(var at=w.StartMs;at+beat<=End(w);at+=beat)powers.Add(DrumPower(w,at,at+beat));
        if(powers.Count==0)return false;powers.Sort();var reference=powers[powers.Count/2];if(reference<1e-10)return false;
        var supported=Enumerable.Range(0,beats).Select(n=>DrumPower(w,from+n*beat,from+(n+1)*beat)>=reference*.08).ToArray();
        if(!supported[0]||supported.Count(v=>v)<Math.Ceiling(beats*.75))return false;
        var gap=0;foreach(var present in supported){gap=present?0:gap+1;if(gap>Math.Min(4,Math.Max(1,beats/4)))return false;}return true;
    }
    public static bool HasOnlyShortFills(StemEnergyWindow w,double from,double to,double bpm)
    {
        var beat=60000/bpm;var powers=new List<double>();for(var at=w.StartMs;at+beat<=End(w);at+=beat)powers.Add(DrumPower(w,at,at+beat));
        if(powers.Count==0)return false;powers.Sort();var reference=powers[powers.Count/2];if(reference<1e-10)return false;
        var gap=0;for(var at=from;at+beat<=to+1;at+=beat)
        {gap=DrumPower(w,at,at+beat)<reference*.08?gap+1:0;if(gap>4)return false;}
        return true;
    }
    public static double[] KickReturns(StemEnergyWindow w,double bpm,double grid)
    {
        if(w.DrumEnvelope is not {Length:>128} values||w.DrumStepMs<=0)return [];
        var beat=60000/bpm;var beats=new List<(double Time,double Power)>();
        for(var at=grid+Math.Ceiling((w.StartMs-grid)/beat)*beat;at+beat<=End(w);at+=beat)
        {
            var lo=Math.Max(0,(int)((at-w.DrumStartMs)/w.DrumStepMs));var hi=Math.Min(values.Length,(int)((at+beat-w.DrumStartMs)/w.DrumStepMs));
            double sum=0;for(var i=lo;i<hi;i++)sum+=values[i]*values[i];beats.Add((at,hi>lo?sum/(hi-lo):0));
        }
        if(beats.Count<8)return [];
        var reference=beats.Select(b=>b.Power).Order().ElementAt((int)((beats.Count-1)*.7));if(reference<1e-9)return [];
        // A cropped outro starts in the middle of music; its first observed
        // kick is not evidence of a preceding break.
        var result=new List<double>();var quiet=w.StartMs<1?4:0;
        for(var i=0;i<beats.Count-3;i++)
        {
            var local=beats.Skip(Math.Max(0,i-8)).Take(Math.Min(i,8)+4).Select(b=>b.Power).Order().ToArray();
            var threshold=Math.Max(1e-10,local[(int)((local.Length-1)*.7)]*.16);
            // A fill can retain hats/noise: require a large low-drum drop,
            // not near-total silence, over at least two consecutive beats.
            if(beats[i].Power<threshold){quiet++;continue;}
            var previous=i>=2?beats.Skip(Math.Max(0,i-4)).Take(Math.Min(4,i)).Average(b=>b.Power):0;
            var following=beats.Skip(i).Take(4).Average(b=>b.Power);
            var realReturn=i>=2&&previous<reference*.25&&following>Math.Max(1e-9,previous*3);
            if((quiet>=2||realReturn)&&(i==0&&w.StartMs<1||realReturn)&&beats.Skip(i).Take(4).Count(b=>b.Power>=threshold)>=3
                &&(result.Count==0||beats[i].Time-result[^1]>=beat*4-.01))result.Add(beats[i].Time);
            quiet=0;
        }
        return result.ToArray();
    }
    public static StemArrangementPlan Plan(Track a,Track b,ElectronicStructure sa,ElectronicStructure sb,
        StemVocalReport report,ElectronicMixPlan fallback,double earliestStartMs,int requestedBars=0,double? latestEndMs=null,double? learnedBars=null,bool allowVocalDucking=false)
    {
        var wa=report.Windows[0];var wb=report.Windows[1];var bar=240000/sa.Bpm;var barB=240000/sb.Bpm;var tempo=sa.Bpm/sb.Bpm;
        var returnsA=KickReturns(wa,sa.Bpm,sa.GridMs);var returnsB=KickReturns(wb,sb.Bpm,sb.GridMs);
        var incoming=(double)sb.GridMs;
        var firstReturn=returnsB.FirstOrDefault(incoming);
        // In a clean opening, do not skip the first one to three kicks just
        // because a global downbeat estimator chose a later bar phase.
        if(firstReturn<incoming&&firstReturn<=60000/sb.Bpm)incoming=firstReturn;
        if(firstReturn>incoming&&Power(wb,incoming,firstReturn,0)<Power(wb,firstReturn,firstReturn+2*barB,0)*.1)incoming=firstReturn;
        // Start only in B's opening section; never hunt for an interior drop.
        if(incoming>Math.Min(30000,b.DurationMs*.15))return new(fallback,false,returnsA,returnsB);
        var endLimit=Math.Min(latestEndMs??fallback.EndMs,Math.Min(a.DurationMs,End(wa)));
        var tailEnd=sa.GridMs+Math.Floor((endLimit-sa.GridMs+2)/bar)*bar;
        if(tailEnd>a.DurationMs)tailEnd-=bar;
        var phrasesA=StemPhraseMap.Analyze(wa,sa.Bpm,sa.GridMs);var phrasesB=StemPhraseMap.Analyze(wb,sb.Bpm,sb.GridMs);
        var scaleA=Scale(wa);var scaleB=Scale(wb);
        var baseOther=Power(wb,incoming,incoming+4*barB,2);var introEnd=End(wb);
        // A sustained tonal/vocal arrival marks the end of a simple drum intro.
        for(var at=incoming+8*barB;at+4*barB<=introEnd;at+=4*barB)
        {
            var other=Power(wb,at,at+4*barB,2);
            if(other>baseOther*2.5+scaleB*scaleB*.08||Enumerable.Range(0,8).Count(i=>wb.VocalAt(at+i*barB/2))>=5){introEnd=at+4*barB;break;}
        }
        var candidates=new List<(ElectronicMixPlan Plan,double Score,bool Safe)>();
        var desired=requestedBars>0?requestedBars:learnedBars is >0?(int)Math.Round(learnedBars.Value):ElectronicTransitionPlanner.OverlapBars(a,b,fallback.Profile.Contains("sanfter",StringComparison.OrdinalIgnoreCase)?"smooth":"genre");
        // An intro followed by a few bars of outgoing tail need not total a
        // power of two: e.g. 32 intro bars + 8 fade bars is a normal 40-bar mix.
        var availableBars=(int)Math.Floor(Math.Min(tailEnd-Math.Max(wa.StartMs,earliestStartMs),(End(wb)-incoming)/tempo)/bar);
        foreach(var bars in Enumerable.Range(2,Math.Max(0,availableBars/4-1)).Select(n=>n*4))
        {
            if(requestedBars>0&&bars!=requestedBars)continue;
            var length=bars*bar;
            // A real outro boundary may precede the final fade by a partial phrase.
            // Search joint start/end positions instead of anchoring every proposal
            // to the very last detected kick.
            var outgoingLandmarks=phrasesA.Where(p=>p.TonalExit||p.KickReturn).Select(p=>p.TimeMs).Concat(returnsA).Distinct().ToArray();
            var alignedEnds=outgoingLandmarks.SelectMany(at=>returnsB.Where(t=>t>incoming+4*barB).Select(bt=>at-(bt-incoming)/tempo+length));
            foreach(var end in new[]{tailEnd}.Concat(phrasesA.Where(p=>p.TonalExit||p.KickReturn).Select(p=>p.TimeMs+length)).Concat(alignedEnds).Concat(Enumerable.Range(0,9).Select(n=>tailEnd-n*4*bar)).Where(t=>t<=tailEnd+1&&t>=wa.StartMs+8*bar).Distinct())
            {
            var start=end-length;
            if(start<Math.Max(wa.StartMs,earliestStartMs)||incoming+length*tempo>End(wb)+1)continue;
            // A tonal exit can be the beginning of a breakdown, not an outro.
            // Both decks need a real low-drum bed at the actual mix entrance.
            if(!HasKickBed(wa,start,sa.Bpm,16)||!HasKickBed(wb,incoming,sb.Bpm,16))continue;
            // B may develop into its first vocal/melody while A is already a
            // drum-only outro. That does not justify shortening a clean blend.
            if(incoming+length*tempo>introEnd+1)
            {
                var tonal=Power(wa,start,end,2)+(allowVocalDucking?0:Power(wa,start,end,3));var rhythm=Power(wa,start,end,0)+Power(wa,start,end,1);
                if(tonal>rhythm*.18)continue;
            }
            double collision=0;for(var t=start;t<end;t+=250)if(wa.VocalAt(t)&&wb.VocalAt(incoming+(t-start)*tempo))collision+=250;
            var startBefore=Energy(wa,Math.Max(wa.StartMs,start-4*bar),start)/scaleA;
            var startAfter=Energy(wa,start,start+4*bar)/scaleA;
            var vocalBefore=Power(wa,Math.Max(wa.StartMs,start-4*bar),start,3);
            var vocalAfter=Power(wa,start,start+4*bar,3);
            var bestTrade=double.NegativeInfinity;var trade=start+length/2;var takeover=false;
            // Measured break returns are stronger evidence than an assumed bar epoch.
            // Include them even when the guessed four-bar phase is wrong.
            var trades=Enumerable.Range(1,Math.Max(0,bars/4-1)).Select(n=>start+n*4*bar)
                .Concat(returnsA).Concat(returnsB.Select(t=>start+(t-incoming)/tempo))
                // Reserve a real outgoing phrase after the trade. A strong
                // final return must not beat a useful earlier handoff merely
                // because it scores well, then cut A immediately afterwards.
                .Where(t=>t>=start+4*bar&&t<=end-4*bar+1).Distinct().Order();
            var breakTrade=false;var incomingReturn=false;var structuralTrade=false;
            foreach(var at in trades)
            {
                var bin=incoming+(at-start)*tempo;
                if(!HasKickBed(wb,bin,sb.Bpm))continue;
                if(!HasOnlyShortFills(wa,start,at,sa.Bpm)||!HasOnlyShortFills(wb,incoming,bin,sb.Bpm))continue;
                var lowA=(DrumPower(wa,at-bar,at)+Power(wa,at-bar,at,1))/(scaleA*scaleA);
                var lowB=(DrumPower(wb,bin,bin+barB)+Power(wb,bin,bin+barB,1))/(scaleB*scaleB);
                // A full-band return is not enough if B is still a thin
                // percussion intro. Compare its actual low-end takeover,
                // normalized per track so mastering differences alone do not veto it.
                if(lowB<Math.Max(.2,lowA*.6))continue;
                var ea=Energy(wa,at,at+2*bar)/scaleA;var eb=Energy(wb,bin,bin+2*barB)/scaleB;
                var previousA=Energy(wa,at-2*bar,at)/scaleA;var previousB=Energy(wb,bin-2*barB,bin)/scaleB;
                var drums=Power(wb,bin,bin+barB,0);if(drums<scaleB*scaleB*.015)continue;
                var returnB=returnsB.Any(t=>Math.Abs(t-bin)<60000/sb.Bpm*.15);
                var returnA=returnsA.Any(t=>Math.Abs(t-at)<60000/sa.Bpm*.15);
                var returnBonus=(returnB?3.0:0)+(returnA?2.0:0);
                var change=previousA-ea>.12||eb-previousB>.12;
                var crossing=eb>=ea*.95;
                var score=(crossing?1:0)+Math.Clamp(previousA-ea,-1,1)+Math.Clamp(eb-previousB,-1,1)+returnBonus-Math.Abs(eb-ea)*.3;
                if(score>bestTrade){bestTrade=score;trade=at;takeover=crossing;breakTrade=returnA||returnB;incomingReturn=returnB;structuralTrade=change;}
            }
            if(!double.IsFinite(bestTrade))continue;
            var warnings=new List<string>();
            var tonalA=Power(wa,start,end,2)+Power(wa,start,end,3);var drumA=Power(wa,start,end,0)+Power(wa,start,end,1);
            var tonalB=Power(wb,incoming,incoming+length*tempo,2)+Power(wb,incoming,incoming+length*tempo,3);var drumB=Power(wb,incoming,incoming+length*tempo,0)+Power(wb,incoming,incoming+length*tempo,1);
            var measuredStart=phrasesA.Any(p=>Math.Abs(p.TimeMs-start)<bar/8&&(p.TonalExit||p.KickReturn));
            var percussive=sa.Confidence>=.75&&sb.Confidence>=.75&&tonalA<drumA*.18&&tonalB<drumB*.18;
            // A bass trade removes A's low end. A genuine B kick return into a
            // drum-only A outro need not exceed A's full-band RMS: different
            // mastering levels are not evidence of an unsuitable phrase.
            var energyFit=takeover||percussive||incomingReturn&&tonalA<drumA*.18;
            double earlyCollision=0;for(var t=start;t<trade;t+=250)if(wa.VocalAt(t)&&wb.VocalAt(incoming+(t-start)*tempo))earlyCollision+=250;
            var duckable=allowVocalDucking&&length<=128000&&earlyCollision<750&&end-trade>=8*bar;
            var safe=(collision<750||duckable)&&energyFit&&(breakTrade||structuralTrade||percussive);
            if(collision>=750&&!duckable)warnings.Add($"{collision/1000:0.#} s mögliche Vocalüberlagerung; vorhören/freigeben.");
            if(!energyFit)warnings.Add("Kein eindeutiger Energieübergang von A zu B; Basswechsel vorhören.");
            if(!breakTrade&&!structuralTrade&&!percussive)warnings.Add("Keine belegte Break-Rückkehr oder Energieänderung am Basswechsel; Rasterpunkt allein genügt nicht.");
            if(sa.Confidence<.65||sb.Confidence<.65)warnings.Add("Taktphase weiterhin geschätzt; Kick-Sync allein beweist keine Phrasengrenze.");
            var tailGoal=desired>=32?8:4;
            var tailUtility=Math.Min(tailGoal,(end-trade)/bar)*.25;
            var scorePlan=(safe?10:0)-(duckable?earlyCollision:collision)/1000*3+Math.Clamp(startBefore-startAfter,-1,1)*2+
                (vocalBefore>vocalAfter*2+.0001?1:0)+Math.Min(bars,desired)/10.0-Math.Max(0,bars-desired)*.14+tailUtility+bestTrade+(measuredStart?3:0)-(tailEnd-end)/bar*.08;
            candidates.Add((new(start,trade,end,incoming,bars,Math.Min(sa.Confidence,sb.Confidence),
                $"Stem-Intro → Outro · {bars*4} Beats / {bars} Takte · Basswechsel "+(breakTrade?"an erkannter Kick-Rückkehr":"am Energieübergang"),warnings),scorePlan,safe));
            }
        }
        if(candidates.Count==0)
        {
            var warnings=fallback.Warnings.Append("Kein durchgehend belegtes Intro/Outro für die gewünschte Länge; keine automatische Verkürzung.").Distinct().ToList();
            var overlap=0;for(var t=fallback.StartMs;t<fallback.EndMs;t+=250)if(wa.VocalAt(t)&&wb.VocalAt(fallback.IncomingMs+(t-fallback.StartMs)*tempo))overlap+=250;
            if(overlap>=750)warnings.Add($"{overlap/1000.0:0.#} s mögliche Vocalüberlagerung im bisherigen Vorschlag.");
            return new(fallback with{Warnings=warnings},false,returnsA,returnsB);
        }
        var preferred=candidates.Where(c=>c.Safe).ToArray();
        var chosen=(preferred.Length>0?preferred:candidates.ToArray()).OrderByDescending(c=>c.Score).First();return new(chosen.Plan,chosen.Safe,returnsA,returnsB,candidates.Select(c=>new StemArrangementCandidate(c.Plan,c.Score,c.Safe)).ToArray());
    }
}
