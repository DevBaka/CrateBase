namespace Cratebase.Analysis;
public sealed record TimingResidual(double TimeMs,double DelayMs);
public sealed record RenderedBeatCheck(double AdvanceMs,double ResidualMs,double SpreadMs,double Correlation,bool Verified,double MaxLocalErrorMs=0,int CheckedKicks=0,bool ReliableReference=false,TimingResidual[]? Events=null);
/// <summary>Checks rendered B against the same source B on its intended output timeline.
/// The independent A/B beat proof must already have passed before this stage.</summary>
public static class RenderedBeatProbe
{
 public static RenderedBeatCheck Check(StemEnergyWindow sourceB,StemEnergyWindow renderedB,double bpm,double length,double entry,double tempo,IReadOnlyList<TempoAnchor> anchors,IReadOnlyList<double>? kickTargets=null){
  if(sourceB.DrumEnvelope is not {} low||sourceB.DrumAttack is not {} attack||sourceB.DrumStepMs<=0)return new(0,0,0,0,false);
  if(!double.IsFinite(renderedB.DrumStepMs)||renderedB.DrumStepMs<.1||!double.IsFinite(length)||length<8000||length/renderedB.DrumStepMs>2000000)return new(0,0,0,0,false);
  var step=renderedB.DrumStepMs;var origin=renderedB.DrumStartMs;var count=(int)Math.Ceiling(length/step);var referenceLow=new double[count];var referenceAttack=new double[count];
  double Sample(double[] values,double ms){var at=(ms-sourceB.DrumStartMs)/sourceB.DrumStepMs;var i=(int)Math.Floor(at);if(i<0||i>=values.Length)return 0;return i+1<values.Length?values[i]+(values[i+1]-values[i])*(at-i):values[i];}
  for(var i=0;i<count;i++){var target=origin+i*step;var source=entry+(anchors.Count>=24?ElasticKickAlignment.Interpolate(anchors,target):target*tempo);referenceLow[i]=Sample(low,source);referenceAttack[i]=Sample(attack,source);}
  var reference=new StemEnergyWindow(0,250,[],origin,step,referenceLow,referenceAttack);
  var fit=BeatPairAlignment.Analyze(reference,renderedB,0,length,0,1,bpm,sameSource:true);
  var reliable=fit.Reliable&&fit.Correlation>=.6&&Math.Abs(fit.OffsetMs)<=90;
  var verified=reliable&&fit.DriftMs<=4;
  var advance=Math.Abs(fit.OffsetMs)>2?fit.OffsetMs:0;
  if(kickTargets is {Count:>=12}){
      var measured=BeatPairAlignment.MeasureEvents(reference,renderedB,kickTargets,bpm,fit.OffsetMs);
      var events=measured.Where(e=>e.Correlation>=.7&&e.Margin>=.04).ToArray();
      var maximum=events.Select(e=>Math.Abs(e.OffsetMs-advance)).DefaultIfEmpty(99).Max();
      // Tempo processing can change the long-window bass/timbre correlation while
      // every individual attack remains aligned. Accept that independent timing
      // certificate only when ALL measurable kicks agree across the whole mix;
      // at least 95% must additionally have a unique, strong local match.
      var perAttackProof=events.Length>=24&&events.Length>=measured.Length*.95&&events.Length>=kickTargets.Count*.9&&
          measured.All(e=>e.Correlation>=.4&&Math.Abs(e.OffsetMs-advance)<=4)&&
          events.Max(e=>e.TimeMs)-events.Min(e=>e.TimeMs)>=length*.8&&maximum<=4&&fit.DriftMs<=15&&fit.Correlation>=.25&&Math.Abs(fit.OffsetMs)<=90;
      if(perAttackProof){reliable=true;verified=true;}
      verified=verified&&events.Length>=12&&maximum<=4;
      return new(advance,fit.OffsetMs-advance,fit.DriftMs,fit.Correlation,verified,maximum,events.Length,reliable,events.Select(e=>new TimingResidual(e.TimeMs,e.OffsetMs)).ToArray());
  }
  return new(advance,fit.OffsetMs-advance,fit.DriftMs,fit.Correlation,verified,ReliableReference:reliable);
 }
}
