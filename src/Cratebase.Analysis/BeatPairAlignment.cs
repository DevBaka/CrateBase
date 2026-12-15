namespace Cratebase.Analysis;

public sealed record BeatPairFit(double OffsetMs,double DriftMs,double Correlation,bool Reliable,string Method="onset-correlation");

/// <summary>Tests relative kick timing of the actual proposed overlap. Two separately
/// regular grids do not prove that the decks are aligned to each other.</summary>
public static class BeatPairAlignment
{
    private sealed record Onsets(double Start,double Step,double[] Values)
    {
        public double At(double time){var p=(time-Start)/Step;if(p<0||p>=Values.Length-1)return 0;var i=(int)p;return Values[i]+(Values[i+1]-Values[i])*(p-i);}
    }
    private static Onsets? Extract(StemEnergyWindow w)
    {
        if(w.DrumEnvelope is not {Length:>128} low||w.DrumAttack is not {} attack||attack.Length!=low.Length||!double.IsFinite(w.DrumStepMs)||!double.IsFinite(w.DrumStartMs)||w.DrumStepMs<=0)return null;
        if(low.Any(v=>!double.IsFinite(v)||v<0)||attack.Any(v=>!double.IsFinite(v)||v<0))return null;
        var smooth=new double[low.Length];var radius=Math.Max(2,(int)Math.Round(20/w.DrumStepMs));
        double sum=0;for(var i=0;i<low.Length;i++){sum+=low[i]*low[i];if(i>=radius)sum-=low[i-radius]*low[i-radius];smooth[i]=Math.Sqrt(Math.Max(0,sum)/Math.Min(i+1,radius));}
        var bass=new double[low.Length];var clicks=new double[low.Length];
        for(var i=2;i<low.Length;i++){bass[i]=Math.Max(0,smooth[i]-smooth[i-2]);clicks[i]=Math.Max(0,attack[i]-attack[i-2]);}
        var bm=bass.Max();var cm=clicks.Max();if(bm<.00001||cm<.000001)return null;
        var result=new double[low.Length];var look=Math.Max(2,(int)Math.Round(30/w.DrumStepMs));
        for(var i=2;i<result.Length;i++)
        {
            double kick=0;for(var n=Math.Max(0,i-1);n<Math.Min(bass.Length,i+look);n++)kick=Math.Max(kick,bass[n]/bm);
            // Preserve kick dominance. A square root boosted quiet offbeat hats
            // and bass rebounds enough to compete with real kick attacks.
            result[i]=kick*clicks[i]/cm;
        }
        return new(w.DrumStartMs,w.DrumStepMs,result);
    }
    public static BeatPairFit Analyze(StemEnergyWindow a,StemEnergyWindow b,double startA,double endA,double entryB,double tempo,double bpmA,bool sameSource=false)
    {
        var oa=Extract(a);var ob=Extract(b);if(oa==null||ob==null||new[]{startA,endA,entryB,tempo,bpmA}.Any(v=>!double.IsFinite(v))||tempo<=0||bpmA is <40 or >300||endA-startA<8000)return new(0,0,0,false);
        var period=60000/bpmA;var step=Math.Max(2,Math.Min(5,Math.Min(oa.Step,ob.Step/tempo)));
        var width=Math.Min(12000,(endA-startA)/3);var fits=new List<(double Offset,double Score,double Margin,int Beats)>();
        var segments=Math.Max(3,(int)Math.Ceiling((endA-startA-width)/6000)+1);
        foreach(var fraction in Enumerable.Range(0,segments).Select(i=>i/(double)(segments-1)))
        {
            var from=startA+fraction*(endA-startA-width);var to=from+width;
            double Score(double lag)
            {
                double dot=0,aa=0,bb=0;
                for(var t=from;t<to;t+=step){var x=oa.At(t);var y=ob.At(entryB+(t-startA+lag)*tempo);dot+=x*y;aa+=x*x;bb+=y*y;}
                return aa>.00001&&bb>.00001?dot/Math.Sqrt(aa*bb):0;
            }
            var scores=new List<(double Offset,double Score)>();
            for(var lag=-period/2;lag<=period/2;lag+=step)scores.Add((lag,Score(lag)));
            var best=scores.OrderByDescending(s=>s.Score).ThenBy(s=>Math.Abs(s.Offset)).First();
            double Distance(double offset){var d=offset-best.Offset;return Math.Abs(d-Math.Round(d/period)*period);}
            var alternative=scores.Where(s=>Distance(s.Offset)>period*.2).Select(s=>s.Score).DefaultIfEmpty().Max();
            var beats=0;for(var t=from;t+period<=to;t+=period)if(Enumerable.Range(0,128).Any(n=>oa.At(t+n*period/128)>.1)&&Enumerable.Range(0,128).Any(n=>ob.At(entryB+(t-startA+best.Offset+n*period/128)*tempo)>.1))beats++;
            fits.Add((best.Offset,best.Score,best.Score-alternative,beats));
        }
        var anchor=fits[fits.Count/2].Offset;
        double Unwrap(double value)=>anchor+(value-anchor)-Math.Round((value-anchor)/period)*period;
        var offsets=fits.Select(f=>Unwrap(f.Offset)).ToArray();var offset=offsets.Order().ElementAt(offsets.Length/2);var drift=offsets.Max()-offsets.Min();
        var reliable=fits.All(f=>(sameSource||f.Beats>=6)&&f.Score>=(sameSource ? .6 : .25)&&f.Margin>=.06)&&drift<=15;
        return new(offset,drift,fits.Min(f=>f.Score),reliable);
    }
    public sealed record EventFit(double TimeMs,double OffsetMs,double Correlation,double Margin,double ReferencePower=0);
    public static EventFit[] MeasureEvents(StemEnergyWindow expected,StemEnergyWindow actual,IReadOnlyList<double> times,double bpm,double centre){
        var a=Extract(expected);var b=Extract(actual);if(a==null||b==null||bpm is <40 or >300)return [];
        var beat=60000/bpm;var result=new List<EventFit>();
        foreach(var at in times){
            var from=at-beat*.15;var to=at+beat*.4;
            if(from<a.Start||to>a.Start+(a.Values.Length-1)*a.Step||from+centre-20<b.Start||to+centre+20>b.Start+(b.Values.Length-1)*b.Step)continue;
            double Score(double lag){double dot=0,aa=0,bb=0;for(var t=from;t<to;t+=1){var x=a.At(t);var y=b.At(t+lag);dot+=x*y;aa+=x*x;bb+=y*y;}return aa>1e-8&&bb>1e-8?dot/Math.Sqrt(aa*bb):0;}
            var scores=Enumerable.Range(-20,41).Select(i=>(Lag:centre+i,Score:Score(centre+i))).ToArray();var best=scores.MaxBy(p=>p.Score);
            var alternative=scores.Where(p=>Math.Abs(p.Lag-best.Lag)>=8).Select(p=>p.Score).DefaultIfEmpty().Max();double power=0;for(var t=from;t<to;t+=1){var value=a.At(t);power+=value*value;}result.Add(new(at,best.Lag,best.Score,best.Score-alternative,power));
        }
        return result.ToArray();
    }

}
