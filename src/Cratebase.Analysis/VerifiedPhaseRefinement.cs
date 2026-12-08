namespace Cratebase.Analysis;
/// <summary>Bounded, smoothed local timing correction after independent pair verification.</summary>
public static class VerifiedPhaseRefinement{
 public static ElasticKickAlignment? Create(GuidedKickEvidence a,GuidedKickEvidence b,double start,double end,double entry,double tempo,Action<string>? diagnostic=null){
  ElasticKickAlignment? No(string reason){diagnostic?.Invoke(reason);return null;}
  if(a.TimesMs.Length<24||b.TimesMs.Length<24||!a.Grid.Reliable||!b.Grid.Reliable||end-start<12000||tempo is <.94 or >1.06)return No("input");
  var beat=60000/a.Grid.Bpm;var points=new List<(double Target,double Delta)>();
  foreach(var t in a.TimesMs.Where(t=>t>=start&&t<end)){
   var expected=entry+(t-start)*tempo;var source=b.TimesMs.MinBy(v=>Math.Abs(v-expected));var delta=source-expected;
   if(Math.Abs(delta)<=40)points.Add((t-start,delta));
  }
  if(points.Count<24||points.Count/(double)Math.Max(1,a.TimesMs.Count(t=>t>=start&&t<end))<.85)return No("coverage "+points.Count);
  double Median(IEnumerable<double> values){var sorted=values.Order().ToArray();return sorted[sorted.Length/2];}
  var offsets=points.Select(p=>p.Delta).ToArray();if(offsets.Max()-offsets.Min()<5)return No("already stable");
  var anchors=new List<TempoAnchor>{new(0,0)};var length=end-start;
  for(var target=2*beat;target<length-2*beat;target+=2*beat){
   var local=points.Where(p=>Math.Abs(p.Target-target)<=2*beat).ToArray();if(local.Length<3)continue;
   var delta=Median(local.Select(p=>p.Delta));var source=target*tempo+delta;var previous=anchors[^1];var slope=(source-previous.SourceMs)/(target-previous.TargetMs);
   // At most one percent of local bend around the independently measured tempo.
   if(slope/tempo is <.99 or >1.01)return No("slope "+slope/tempo+" at "+target);anchors.Add(new(source,target));
  }
  if(anchors.Count<24)return No("anchors "+anchors.Count);var tail=points.Where(p=>p.Target>=length-4*beat).ToArray();if(tail.Length<3)tail=points.TakeLast(8).ToArray();
  var sourceEnd=length*tempo+Median(tail.Select(p=>p.Delta));var last=anchors[^1];var finalSlope=(sourceEnd-last.SourceMs)/(length-last.TargetMs);
  if(finalSlope/tempo is <.99 or >1.01)return No("tail slope "+finalSlope/tempo);anchors.Add(new(sourceEnd,length));
  return new(start,entry,end,entry+sourceEnd,anchors.ToArray(),points.Count/(double)Math.Max(1,(end-start)/beat),offsets.Max()-offsets.Min());
 }
}
