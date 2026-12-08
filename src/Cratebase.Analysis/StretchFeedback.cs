namespace Cratebase.Analysis;
/// <summary>Processor-only correction. The intended source/cue timeline never changes.</summary>
public static class StretchFeedback{
 public static TempoAnchor[]? Correct(RenderedBeatCheck check,double length,double tempo,IReadOnlyList<TempoAnchor> intended,IReadOnlyList<TempoAnchor>? previousMap=null){
  if(!check.ReliableReference||check.Events is not {Length:>=12} events||check.MaxLocalErrorMs>20)return null;
  var points=new List<TempoAnchor>{new(0,0)};
  foreach(var sample in events.OrderBy(e=>e.TimeMs)){
   var residual=sample.DelayMs-check.AdvanceMs;
   var source=intended.Count>=24?ElasticKickAlignment.Interpolate(intended,sample.TimeMs):sample.TimeMs*tempo;
   var oldTarget=sample.TimeMs;
   if(previousMap is {Count:>=24}){
    for(var i=1;i<previousMap.Count;i++)if(source<=previousMap[i].SourceMs){var a=previousMap[i-1];var b=previousMap[i];oldTarget=a.TargetMs+(source-a.SourceMs)/(b.SourceMs-a.SourceMs)*(b.TargetMs-a.TargetMs);break;}
   }
   var target=oldTarget-(Math.Abs(residual)>2?residual:0);var previous=points[^1];
   if(target<=previous.TargetMs||source<=previous.SourceMs||target>=length)continue;
   if((source-previous.SourceMs)/(target-previous.TargetMs)/tempo is <.96 or >1.04)return null;points.Add(new(source,target));
  }
  var endSource=intended.Count>=24?ElasticKickAlignment.Interpolate(intended,length):length*tempo;var last=points[^1];
  if(last.TargetMs>=length||endSource<=last.SourceMs||(endSource-last.SourceMs)/(length-last.TargetMs)/tempo is <.96 or >1.04)return null;
  points.Add(new(endSource,length));if(points.Count<14)return null;
  // Midpoints preserve the exact piecewise-linear map for shorter transitions.
  if(points.Count<24){var dense=new List<TempoAnchor>();for(var i=1;i<points.Count;i++){dense.Add(points[i-1]);dense.Add(new((points[i-1].SourceMs+points[i].SourceMs)/2,(points[i-1].TargetMs+points[i].TargetMs)/2));}dense.Add(points[^1]);return dense.ToArray();}
  return points.ToArray();
 }
}
