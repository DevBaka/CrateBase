using Cratebase.Analysis;
internal static class MeasuredKickRefinementChecks
{
 public static void Run(){
  const double start=300000,end=364000;var aa=Enumerable.Range(0,128).Select(n=>start+n*500+12*Math.Sin(n*.2)).ToArray();var bb=Enumerable.Range(0,128).Select(n=>n*500d).ToArray();
  GuidedKickEvidence Evidence(double[] times)=>new(new(120,0,times[0],1,12,true,times[^1]),times);
  var a=Evidence(aa);var b=Evidence(bb);var before=GuidedKickGrid.Compare(a,b,start,end,0,1);
  if(before.Reliable||before.DriftMs<=15)throw new Exception("Fixture did not reproduce a rejected drifting pair");
  var map=MeasuredKickRefinement.Create(a,b,start,end,0,1)??throw new Exception("Measured gradual drift was not corrected");
  var error=aa.Select((t,n)=>Math.Abs(map.SourceAtTarget(t)-bb[n])).Max();if(error>4)throw new Exception("Corrected kicks remain offbeat: "+error);
  Check(true,"A pair with >15-ms overall drift gains an explicit bounded kick map with <=4-ms residual instead of relaxing sync tolerance");
  Check(!KickAlignmentProof.Measure(a,b,start,end,0,1).Aligned,"Low median offset cannot hide an audible absolute A/B kick mismatch");
  var aligned=KickAlignmentProof.Measure(a,b,map.StartMs,map.EndMs,map.IncomingMs,map.Tempo,map);
  Check(aligned.Aligned&&aligned.MaxErrorMs<=4,"The mapped source attacks themselves align, independently of processor-added timing error");
  Check(!KickAlignmentProof.Measure(a,Evidence(bb.Select(t=>t+250).ToArray()),start,end,0,1).Aligned,"Absolute proof rejects a half-beat mismatch instead of relabeling it as a different matched beat");
  Check(!KickAlignmentProof.Measure(a,Evidence(bb.Select((t,n)=>n==64?t+40:t).ToArray()),start,end,0,1).Aligned,"A single displaced attack cannot hide behind an otherwise low median error");
  var outro=aa.Where((t,n)=>n%2==1&&n<74&&(n<56||n>=68)).ToArray();var incoming=Evidence(bb.Select(t=>t+100).ToArray());
  var sparse=Evidence(outro);
  Check(MeasuredKickRefinement.Create(sparse,incoming,start,end,100,1)==null,"An unexplained missing outgoing clock at the end remains blocked");
  var tail=MeasuredKickRefinement.Create(sparse,incoming,start,end,100,1,requiredUntilMs:start+34000);
  Check(tail!=null&&outro.Select(t=>Math.Abs(tail.SourceAtTarget(t)-incoming.TimesMs.MinBy(v=>Math.Abs(v-tail.SourceAtTarget(t))))).Max()<=4,"Confirmed drumless outgoing tail and genuine fills do not veto measured sync through the bass handoff");
  Check(MeasuredKickRefinement.Create(a,Evidence(bb.Select(t=>t+250).ToArray()),start,end,0,1)==null,"Half-beat mismatch is rejected rather than bent into another beat");
  var jump=bb.Select((t,n)=>n==64?t+40:t).ToArray();Check(MeasuredKickRefinement.Create(a,Evidence(jump),start,end,0,1)==null,"A sudden implausible kick displacement cannot create an extreme local tempo bend");
  Check(MeasuredKickRefinement.Create(a,b with{Grid=b.Grid with{Reliable=false}},start,end,0,1)==null,"Unreliable kick evidence remains blocked");
  Check(MeasuredKickRefinement.Create(a,Evidence(bb.Skip(1).ToArray()),start,end,0,1)==null,"An unproved first kick is not silently skipped");
  var syncopated=Evidence(bb.Where((t,n)=>n%4!=3).ToArray());
  var sparseMap=MeasuredKickRefinement.Create(a,syncopated,start,end,0,1);
  Check(sparseMap!=null&&KickAlignmentProof.Measure(a,syncopated,sparseMap.StartMs,sparseMap.EndMs,sparseMap.IncomingMs,sparseMap.Tempo,sparseMap).Aligned,"An actual three-of-four kick pattern is aligned using its shared attacks, without inventing its absent kicks");
  var fill=Evidence(bb.Where((t,n)=>n<32||n>=36).ToArray());
  Check(MeasuredKickRefinement.Create(a,fill,start,end,0,1)!=null,"An actual one-bar incoming kick omission is not confused with an observed displaced kick");
  Check(MeasuredKickRefinement.Create(a,Evidence(bb.Where((t,n)=>n<32||n>=40).ToArray()),start,end,0,1)==null,"An eight-beat incoming gap cannot silently bypass measured alignment");
 }
 private static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS: "+label);}
}
