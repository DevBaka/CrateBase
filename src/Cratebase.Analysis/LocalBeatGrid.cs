using Cratebase.Core.Models;
namespace Cratebase.Analysis;
public sealed record LocalBeatEstimate(double Bpm,double PhaseMs,double FirstBeatMs,double Coverage,double DriftMs,bool Reliable,double LastBeatMs=0);
/// <summary>Local percussive onset fit. Missing/ambiguous evidence is never presented as synchronized audio.</summary>
public static class LocalBeatGrid
{
    public static LocalBeatEstimate Analyze(WaveformData wave,long duration,double expected,double from,double to,double? epochHint=null)
    {
        if(expected is <40 or >300||duration<=0||wave.Columns.Count<128)return new(expected,0,0,0,0,false);
        var step=duration/(double)wave.Columns.Count;from=Math.Max(0,from);to=Math.Min(duration,to);
        if(to-from<60000/expected*12)return new(expected,0,0,0,0,false);
        var first=Math.Clamp((int)(from/step),2,wave.Columns.Count-1);var last=Math.Clamp((int)(to/step),first+1,wave.Columns.Count);
        var l=new double[wave.Columns.Count];var m=new double[l.Length];var h=new double[l.Length];double ml=0,mm=0,mh=0;
        // RGB columns contain sub-bass carrier peaks, not kick envelopes. Smooth over
        // multiple carrier cycles before differentiating; otherwise 50 Hz is mistaken for rhythm.
        var radius=Math.Max(2,(int)Math.Round(40/step));
        double Bass(int i){double sum=0;var begin=Math.Max(0,i-radius+1);for(var n=begin;n<=i;n++){var v=wave.Columns[n].Low;sum+=v*v;}return Math.Sqrt(sum/(i-begin+1));}
        for(var i=first;i<last;i++){var a=wave.Columns[i];var b=wave.Columns[i-2];l[i]=Math.Max(0,Bass(i)-Bass(i-2));m[i]=Math.Max(0,a.Mid-b.Mid);h[i]=Math.Max(0,a.High-b.High);ml=Math.Max(ml,l[i]);mm=Math.Max(mm,m[i]);mh=Math.Max(mh,h[i]);}
        if(ml<.025)return new(expected,0,0,0,0,false);
        var flux=new double[l.Length];double peak=0;
        for(var i=first;i<last;i++){var low=l[i]/ml;var click=(mm>.015?m[i]/mm*.6:0)+(mh>.015?h[i]/mh*.4:0);flux[i]=mm>.015||mh>.015?.35*low+.65*Math.Sqrt(low*click):low;peak=Math.Max(peak,flux[i]);}
        double Sample(double ms){var i=Math.Clamp((int)Math.Round(ms/step),first,last-1);return Math.Max(flux[i],Math.Max(flux[Math.Max(first,i-1)],flux[Math.Min(last-1,i+1)]));}
        (double Score,double Phase) Fit(double bpm,double begin,double end)
        {
            var beat=60000/bpm;double best=-1,phase=0;
            for(var bin=0;bin<64;bin++){var offset=bin*beat/64;if(epochHint is {} hint){var delta=offset-hint;delta-=Math.Round(delta/beat)*beat;if(Math.Abs(delta)>Math.Min(80,beat*.2))continue;}var t=offset+Math.Ceiling((begin-offset)/beat)*beat;double sum=0;var n=0;for(;t<end;t+=beat){sum+=Sample(t)-.25*Sample(t+beat*.5);n++;}var score=sum/Math.Max(1,n);if(score>best){best=score;phase=offset;}}
            return(best,phase);
        }
        var bpm=expected;var best=Fit(bpm,from,to);
        for(var n=-20;n<=20;n++){var candidate=expected*(1+n*.001);var fit=Fit(candidate,from,to);if(fit.Score>best.Score){best=fit;bpm=candidate;}}
        var coarse=bpm;
        for(var n=-10;n<=10;n++){var candidate=coarse*(1+n*.0001);var fit=Fit(candidate,from,to);if(fit.Score>best.Score){best=fit;bpm=candidate;}}
        var period=60000/bpm;
        double Wrap(double v)=>v-Math.Round(v/period)*period;
        // Breaks contain no beat evidence. Do not let an empty half-window invent
        // a phase, or classify missing kicks as drift. Compare supported local grids.
        var offsets=new List<double>();var window=period*16;
        for(var begin=from;begin+window<=to+1;begin+=window)
        {
            var fit=Fit(bpm,begin,begin+window);var hits=0;var total=0;
            for(var t=fit.Phase+Math.Ceiling((begin-fit.Phase)/period)*period;t<begin+window;t+=period){total++;if(Sample(t)>peak*.2)hits++;}
            if(hits>=8&&hits/(double)Math.Max(1,total)>=.5&&fit.Score>peak*.15)offsets.Add(Wrap(fit.Phase-best.Phase));
        }
        var drift=offsets.Count>=2?offsets.Max()-offsets.Min():period;var phase=best.Phase;
        // Sharpen the phase below the coarse search-bin width.
        var phaseBest=double.NegativeInfinity;
        for(var shift=-period/64;shift<=period/64;shift+=Math.Max(1,step/2)){var candidate=best.Phase+shift;double score=0;var n=0;for(var t=candidate+Math.Ceiling((from-candidate)/period)*period;t<to;t+=period){score+=Sample(t);n++;}score/=Math.Max(1,n);if(score>phaseBest){phaseBest=score;phase=candidate;}}
        var count=0;var covered=0;double? initial=null;var final=0.0;
        for(var t=phase+Math.Ceiling((from-phase)/period)*period;t<to;t+=period){count++;if(Sample(t)>peak*.2){covered++;initial??=t;final=t;}}
        var coverage=covered/(double)Math.Max(1,count);
        return new(bpm,((phase%period)+period)%period,initial??from,coverage,drift,covered>=24&&coverage>=.45&&drift<=Math.Max(15,step*2)&&best.Score>peak*.15,final);
    }
}
