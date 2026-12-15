namespace Cratebase.Analysis;

/// <summary>Follow measured kicks when two reliable local clocks drift slightly.
/// This builds an explicit bounded warp, rather than accepting a larger sync error.</summary>
public static class MeasuredKickRefinement
{
 public static ElasticKickAlignment? Create(GuidedKickEvidence a,GuidedKickEvidence b,double start,double end,double entry,double tempo,Action<string>? diagnostic=null,double? requiredUntilMs=null)
 {
  ElasticKickAlignment? No(string reason){diagnostic?.Invoke(reason);return null;}
  if(!a.Grid.Reliable||!b.Grid.Reliable||a.TimesMs.Length<24||b.TimesMs.Length<24||
     !double.IsFinite(start)||!double.IsFinite(end)||!double.IsFinite(entry)||!double.IsFinite(tempo)||!double.IsFinite(a.Grid.Bpm)||a.Grid.Bpm is <40 or >300||end-start<12000||tempo is <.94 or >1.06)return No("input");
  var beat=60000/a.Grid.Bpm;var firstA=a.TimesMs.MinBy(t=>Math.Abs(t-start));var aa=a.TimesMs.Where(t=>t>=firstA&&t<end).Order().ToArray();
  if(aa.Length<24||Math.Abs(firstA-start)>beat*1.1)return No("entrance A "+(firstA-start));
  var firstB=b.TimesMs.MinBy(t=>Math.Abs(t-(entry+(aa[0]-start)*tempo)));
  var incoming=firstB-(firstA-start)*tempo;
  if(incoming<0||Math.Abs(incoming-entry)>40)return No("entrance B");
  // Retain a phrase's bar boundary if its first kick is intentionally absent.
  // When the supported kick is already at that boundary, start on its exact sample.
  if(Math.Abs(firstA-start)<=beat*.1){start=firstA;incoming=firstB;}
  var points=new List<TempoAnchor>{new(0,0)};var matched=new List<(double Target,double Source)>();
  var used=new HashSet<double>();var missing=0;
  foreach(var t in aa){
   var expected=incoming+(t-start)*tempo;var source=b.TimesMs.MinBy(v=>Math.Abs(v-expected));
   // A real, intentionally absent B kick cannot be aligned to an A kick.
   // Permit only an empty beat neighbourhood, never an observed displaced
   // attack. Reliable independent grids, at least 24 shared kicks and a maximum
   // one-bar omission keep this distinct from accepting an offbeat entrance.
   if(Math.Abs(source-expected)>beat*.45){if(++missing>4)return No("incoming gap");continue;}
   missing=0;
   if(Math.Abs(source-expected)>40||!used.Add(source))return No("matching "+(t-start));
   var target=t-start;var relative=source-incoming;
   if(target<2){if(Math.Abs(relative-target*tempo)>4)return No("first kick");matched.Add((target,relative));continue;}
   var previous=points[^1];if(relative<=previous.SourceMs||target<=previous.TargetMs)return No("monotonic");
   var slope=(relative-previous.SourceMs)/(target-previous.TargetMs)/tempo;
   // Reliable guided evidence already rejects runs of unsupported strong
   // attacks. A genuine fill/break can omit kicks: interpolate its bounded
   // clock, rather than treating an intentionally absent kick as lost sync.
   if(slope is <.94 or >1.06||target-previous.TargetMs>16.1*beat)return No("slope "+slope+" gap "+(target-previous.TargetMs)+" at "+target);
   points.Add(new(relative,target));matched.Add((target,relative));
  }
  var length=end-start;var last=points[^1];if(points.Count<24||matched.Count(p=>p.Target<8*beat)<4||start+last.TargetMs<(requiredUntilMs??(end-2*beat)))return No("tail");
  var endSource=last.SourceMs+(length-last.TargetMs)*tempo;points.Add(new(endSource,length));
  if(matched.Any(p=>Math.Abs(ElasticKickAlignment.Interpolate(points,p.Target)-p.Source)>4))return null;
  var offsets=matched.Select(p=>p.Source/tempo-p.Target).ToArray();
  return new(start,incoming,end,incoming+endSource,points.ToArray(),matched.Count/(double)aa.Length,offsets.Max()-offsets.Min());
 }
}
