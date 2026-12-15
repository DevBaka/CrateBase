namespace Cratebase.Analysis;
public sealed record KickAlignmentResult(int Checked,int Expected,double MaxErrorMs)
{
 public bool Supported=>Checked>=24&&Checked==Expected;
 public bool Aligned=>Supported&&MaxErrorMs<=4;
}
/// <summary>Absolute two-track attack alignment, separate from processor-added error.</summary>
public static class KickAlignmentProof
{
 public static KickAlignmentResult Measure(GuidedKickEvidence a,GuidedKickEvidence b,double start,double end,double entry,double tempo,ElasticKickAlignment? map=null){
  if(!a.Grid.Reliable||!b.Grid.Reliable||b.TimesMs.Length==0||tempo<=0)return new(0,1,double.PositiveInfinity);
  var beat=60000/a.Grid.Bpm;
  var outgoing=a.TimesMs.Where(t=>t>=start-1&&t<end).GroupBy(t=>(long)Math.Round((t-start)/beat)).ToDictionary(g=>g.Key,g=>g.MinBy(t=>Math.Abs(t-start-g.Key*beat)));
  double Target(double source)=>map==null?start+(source-entry)/tempo:map.StartMs+ElasticKickAlignment.TargetAtSource(map.Anchors,source-map.IncomingMs);
  var incoming=b.TimesMs.Select(Target).Where(t=>t>=start-1&&t<end).GroupBy(t=>(long)Math.Round((t-start)/beat)).ToDictionary(g=>g.Key,g=>g.MinBy(t=>Math.Abs(t-start-g.Key*beat)));
  var shared=outgoing.Keys.Where(incoming.ContainsKey).ToArray();
  var errors=shared.Select(n=>Math.Abs(outgoing[n]-incoming[n])).ToArray();
  // Match observed events on the same beat, not an imaginary kick in the
  // other deck's intentional gap. Every shared attack must meet the bound;
  // rounding labels a beat and never moves or corrects an audio event.
  return new(errors.Length,shared.Length,errors.Length==0?double.PositiveInfinity:errors.Max());
 }
}
