namespace Cratebase.Analysis;
/// <summary>Audit actual incoming attacks, including B-only fills, without treating
/// outgoing A beats during a B vocal breakdown as nonexistent B kicks.</summary>
public static class RenderedKickTargets
{
 public static double[] Create(GuidedKickEvidence incoming,double entry,double length,double tempo,IReadOnlyList<TempoAnchor> anchors){
  return incoming.TimesMs.Select(t=>anchors.Count>=24?ElasticKickAlignment.TargetAtSource(anchors,t-entry):(t-entry)/tempo)
      .Where(t=>double.IsFinite(t)&&t>=0&&t<length).Distinct().Order().ToArray();
 }
}
