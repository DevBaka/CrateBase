namespace Cratebase.Analysis;
public sealed record GuidedKickEvidence(LocalBeatEstimate Grid,double[] TimesMs,int ModelBeats=0,int EligibleBeats=0,int AcceptedBeats=0,int LongestUnsupportedRun=0,string Source="stems");

/// <summary>Uses model beats only to locate a narrow kick search region. Timing
/// is fitted from the separated audio attacks, not quantized model frame times.</summary>
public static class GuidedKickGrid
{
    // Permission to attempt a bounded phase correction, never permission to play.
    // Final A/B attack and rendered-audio proofs remain separate requirements.
    public static bool CanCorrectPhase(BeatPairFit fit,GuidedKickEvidence? a,GuidedKickEvidence? b)=>
        double.IsFinite(fit.OffsetMs)&&Math.Abs(fit.OffsetMs)<=40&&(fit.Reliable||
        a?.Grid.Reliable==true&&b?.Grid.Reliable==true&&fit.Method=="guided-kick-events"&&fit.Correlation>=.85&&fit.DriftMs is >=0 and <=40);
    public static LocalBeatEstimate? Fit(StemEnergyWindow window,TrackRhythm rhythm,double expected,double from,double to)
        => Evidence(window,rhythm,expected,from,to)?.Grid;
    public static GuidedKickEvidence? Evidence(StemEnergyWindow window,TrackRhythm rhythm,double expected,double from,double to)
    {
        var guide=rhythm.Fit(from,to,expected);
        var model=EvidenceFromGuide(window,guide,expected,from,to);
        if(model?.Grid.Reliable==true)return model;
        // A model miss is not proof of missing kicks. Independently estimate
        // the clock from separated drum audio, then apply the same per-kick
        // support, drift and entrance checks instead of weakening acceptance.
        var local=window.DrumGrid(expected,from,to);
        if(local?.Reliable==true){
            var measured=EvidenceFromGuide(window,new(local.Bpm,local.FirstBeatMs,local.DriftMs,local.Coverage,0,false,true),expected,from,to);
            if(measured?.Grid.Reliable==true)return measured;
        }
        if(window.SourceAudio is {} original){
            var source=Evidence(original with{SourceAudio=null},rhythm,expected,from,to);
            if(source?.Grid.Reliable==true)return source with{Source="source-audio"};
        }
        return model;
    }
    private static GuidedKickEvidence? EvidenceFromGuide(StemEnergyWindow window,RhythmGrid guide,double expected,double from,double to)
    {
        // A model may subdivide a fill or a drumless break incorrectly. The
        // dominant clock can still guide audio verification, but every grid
        // position must then be checked (including rejected model predictions).
        if(guide.ResidualMs>25||guide.Coverage is <.7 or >1.15||window.DrumEnvelope is not {Length:>128} low||window.DrumAttack is not {} attack||low.Length!=attack.Length||window.DrumStepMs<=0)return null;
        var step=window.DrumStepMs;var period=60000/guide.Bpm;var rise=new double[low.Length];var onset=new double[low.Length];
        var firstIndex=window.StartMs<1&&window.DrumStartMs<10?0:2;
        var smooth=new double[low.Length];var radius=Math.Max(2,(int)Math.Round(15/step));
        double sum=0;for(var i=0;i<low.Length;i++){sum+=low[i]*low[i];if(i>=radius)sum-=low[i-radius]*low[i-radius];smooth[i]=Math.Sqrt(Math.Max(0,sum)/Math.Min(radius,i+1));}
        for(var i=firstIndex;i<low.Length;i++)rise[i]=Math.Max(0,smooth[i]-(i<2?0:smooth[i-2]));
        for(var i=firstIndex;i<low.Length;i++)
        {double bass=0;for(var j=Math.Max(firstIndex,i-1);j<Math.Min(low.Length,i+Math.Max(2,(int)Math.Round(30/step)));j++)bass=Math.Max(bass,rise[j]);onset[i]=bass*Math.Max(0,attack[i]-(i<2?0:attack[i-2]));}
        var candidates=new List<(double Index,double Time,double Strength,double Wide)>();
        // Retain the real first kick when a stored marker rounds just after it.
        for(var prediction=guide.GridMs+Math.Ceiling((from-guide.GridMs-20)/period)*period;prediction<=to;prediction+=period)
        {
            var index=Math.Round((prediction-guide.GridMs)/period);
            var first=Math.Max(firstIndex,(int)Math.Floor((prediction-60-window.DrumStartMs)/step));var last=Math.Min(onset.Length-1,(int)Math.Ceiling((prediction+60-window.DrumStartMs)/step));
            if(last<=first)continue;var best=first;
            for(var i=first+1;i<=last;i++)if(onset[i]>onset[best])best=i;
            var wideFirst=Math.Max(firstIndex,(int)Math.Floor((prediction-period*.4-window.DrumStartMs)/step));var wideLast=Math.Min(onset.Length-1,(int)Math.Ceiling((prediction+period*.4-window.DrumStartMs)/step));
            double wide=0;for(var n=wideFirst;n<=wideLast;n++)wide=Math.Max(wide,onset[n]);
            candidates.Add((index,window.DrumStartMs+best*step,onset[best],wide));
        }
        if(candidates.Count<24)return null;
        var strengths=candidates.Select(p=>p.Wide).Order().ToArray();var threshold=strengths[strengths.Length/2]*.08;
        if(threshold<=1e-12)return null;
        var points=candidates.Where(p=>p.Strength>=threshold).GroupBy(p=>p.Index).Select(g=>g.MaxBy(p=>p.Strength)).ToArray();
        // Missing kicks inside a real break are harmless. Strong kicks outside
        // the guide's narrow region must not disappear as "no evidence".
        var originalCount=candidates.Count(p=>p.Wide>=threshold);
        if(points.Length<24)return null;
        var slope=period;var origin=guide.GridMs;
        for(var iteration=0;iteration<3;iteration++)
        {
            var mx=points.Average(p=>p.Index);var my=points.Average(p=>p.Time);var denominator=points.Sum(p=>(p.Index-mx)*(p.Index-mx));if(denominator<=0)return null;
            slope=points.Sum(p=>(p.Index-mx)*(p.Time-my))/denominator;origin=my-slope*mx;
            var errors=points.Select(p=>Math.Abs(p.Time-origin-p.Index*slope)).Order().ToArray();var limit=Math.Max(12,errors[errors.Length/2]*3);
            points=points.Where(p=>Math.Abs(p.Time-origin-p.Index*slope)<=limit).ToArray();if(points.Length<24)return null;
        }
        var residual=points.Select(p=>Math.Abs(p.Time-origin-p.Index*slope)).Order().ToArray();var drift=residual[(int)((residual.Length-1)*.95)];
        var bpm=60000/slope;var coverage=points.Length/Math.Max(1,(to-from)/slope);
        var accepted=points.Select(p=>p.Index).ToHashSet();var run=0;var longest=0;
        foreach(var candidate in candidates.OrderBy(p=>p.Index)){run=candidate.Wide>=threshold&&!accepted.Contains(candidate.Index)?run+1:0;longest=Math.Max(longest,run);}
        // Short fills and syncopated bass rebounds can produce strong wide-window
        // energy without a kick at every model prediction. Keep the 15-ms timing
        // limit and reject four consecutive unsupported beats; pair entrance and
        // drift are still verified independently before release.
        var reliable=Math.Abs(bpm/expected-1)<.03&&coverage>=.5&&drift<=15&&points.Length>=originalCount*.75&&longest<4;
        var phase=((origin%slope)+slope)%slope;
        return new(new(bpm,phase,points.Min(p=>p.Time),coverage,drift,reliable,points.Max(p=>p.Time)),points.Select(p=>p.Time).Order().ToArray(),candidates.Count,originalCount,points.Length,longest);
    }
    public static BeatPairFit Compare(GuidedKickEvidence a,GuidedKickEvidence b,double start,double end,double entry,double tempo)
    {
        if(!a.Grid.Reliable||!b.Grid.Reliable)return new(0,0,0,false);
        var period=60000/a.Grid.Bpm;var errors=new List<(double Time,double Offset)>();
        foreach(var at in a.TimesMs.Where(t=>t>=start-20&&t<end))
        {
            var source=entry+(at-start)*tempo;var nearest=b.TimesMs.MinBy(t=>Math.Abs(t-source));var delta=(nearest-source)/tempo;
            if(Math.Abs(delta)<period*.45)errors.Add((at,delta));
        }
        if(errors.Count<24)return new(0,0,0,false);
        var sorted=errors.Select(p=>p.Offset).Order().ToArray();var offset=sorted[sorted.Length/2];
        var deviations=sorted.Select(v=>Math.Abs(v-offset)).Order().ToArray();var drift=deviations[(int)((deviations.Length-1)*.95)]*2;
        var coverage=errors.Count/(double)Math.Max(1,a.TimesMs.Count(t=>t>=start-20&&t<end));
        var entrance=errors.Where(e=>e.Time<start+8*period).ToArray();
        var observedEntrance=a.TimesMs.Count(t=>t>=start-20&&t<start+8*period);
        var requiredEntrance=Math.Max(4,(int)Math.Ceiling(observedEntrance*.85));
        var entranceVerified=entrance.Length>=requiredEntrance&&entrance[0].Time-start<=period*.45&&entrance.All(e=>Math.Abs(e.Offset-offset)<=10);
        return new(offset,drift,coverage,coverage>=.75&&drift<=20&&entranceVerified,"guided-kick-events");
    }
}
