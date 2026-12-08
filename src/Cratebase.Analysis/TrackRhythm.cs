namespace Cratebase.Analysis;

public sealed record RhythmGrid(double Bpm,double GridMs,double ResidualMs,double Coverage,double BarConfidence,bool Reliable,bool BeatReliable=false);
public sealed record TrackRhythm(int Version,string Model,string Device,double[] BeatsMs,double[] DownbeatsMs,double[] BeatConfidence,double[] DownbeatConfidence,double DurationMs,double ElapsedSeconds)
{
    public RhythmGrid Fit(double from,double to,double expected)
    {
        var empty=new RhythmGrid(expected,0,0,0,0,false);
        if(expected is <40 or >300||!double.IsFinite(expected)||to-from<8000||Version!=1||BeatsMs.Length!=BeatConfidence.Length)return empty;
        var beats=BeatsMs.Where(t=>t>=from&&t<=to).ToArray();if(beats.Length<24)return empty;
        var period=60000/expected;
        // Long-baseline intervals avoid treating 20-ms output quantization as tempo drift.
        var slopes=new List<double>();
        for(var i=0;i<beats.Length;i+=4)for(var j=i+16;j<Math.Min(beats.Length,i+80);j+=8)
        {var count=Math.Round((beats[j]-beats[i])/period);if(count>=12)slopes.Add((beats[j]-beats[i])/count);}
        if(slopes.Count<3)return empty;
        // Extra subdivisions near the beginning can contaminate interval counts.
        // Choose the tempo/phase supported across the whole window rather than
        // anchoring every later beat to the first (possibly false) prediction.
        double Wrap(double t,double p)=>t-Math.Round(t/p)*p;
        var epoch=beats[0];var bestCount=0;var bestError=double.MaxValue;
        foreach(var candidate in slopes.Append(period).Distinct().Where(p=>Math.Abs(60000/p/expected-1)<=.03))
        foreach(var anchor in beats.Where((_,i)=>i%Math.Max(1,beats.Length/12)==0))
        {
            var supported=beats.Select(t=>Math.Abs(Wrap(t-anchor,candidate))).Where(e=>e<=Math.Min(40,candidate*.1)).ToArray();
            var error=supported.Length==0?double.MaxValue:supported.Sum(e=>e*e)/supported.Length;
            if(supported.Length>bestCount||supported.Length==bestCount&&error<bestError)
            {bestCount=supported.Length;bestError=error;period=candidate;epoch=anchor;}
        }
        for(var iteration=0;iteration<3;iteration++)
        {
            var points=beats.Where(t=>Math.Abs(Wrap(t-epoch,period))<=Math.Min(40,period*.1)).Select(t=>(Index:Math.Round((t-epoch)/period),Time:t)).ToArray();
            if(points.Length<24)return empty;
            var mx=points.Average(p=>p.Index);var my=points.Average(p=>p.Time);var denominator=points.Sum(p=>(p.Index-mx)*(p.Index-mx));if(denominator<=0)return empty;
            period=points.Sum(p=>(p.Index-mx)*(p.Time-my))/denominator;epoch=my-period*mx;
        }
        var bpm=60000/period;if(Math.Abs(bpm/expected-1)>.03)return empty;
        var inliers=beats.Where(t=>Math.Abs(Wrap(t-epoch,period))<=Math.Min(40,period*.1)).ToArray();if(inliers.Length<24)return empty;
        var errors=inliers.Select(t=>Math.Abs(Wrap(t-epoch,period))).Order().ToArray();var residual=errors[(int)((errors.Length-1)*.9)];
        var coverage=inliers.Length/Math.Max(1,(to-from)/period);
        var run=0;var longest=0;foreach(var t in beats){run=Math.Abs(Wrap(t-epoch,period))>Math.Min(40,period*.1)?run+1:0;longest=Math.Max(longest,run);}
        var beatReliable=residual<=25&&coverage is >=.7 and <=1.15&&inliers.Length>=beats.Length*.8&&longest<4;
        var phases=new int[4];
        foreach(var t in DownbeatsMs.Where(t=>t>=from&&t<=to))
        {
            var index=(int)Math.Round((t-epoch)/period);if(Math.Abs(Wrap(t-epoch,period))<35)phases[(index%4+4)%4]++;
        }
        var best=Array.IndexOf(phases,phases.Max());var total=phases.Sum();var barConfidence=total==0?0:phases[best]/(double)total;
        var runner=phases.Where((_,i)=>i!=best).DefaultIfEmpty().Max();
        var barReliable=total>=6&&barConfidence>=.68&&phases[best]>=runner*1.8;
        var grid=epoch+best*period;grid=((grid%(4*period))+4*period)%(4*period);
        return new(bpm,grid,residual,coverage,barConfidence,beatReliable&&barReliable,beatReliable);
    }
}
