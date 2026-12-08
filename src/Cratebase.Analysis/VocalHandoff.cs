using System.Globalization;
namespace Cratebase.Analysis;
/// <summary>Only outgoing vocals yield after the bass trade; never duck the whole mix.</summary>
public static class VocalHandoff {
 public static VocalActivity[] Collisions(StemVocalReport report,double start,double trade,double end,double entry,double tempo,Func<double,double>? map=null){
  var regions=new List<VocalActivity>();double? first=null;
  for(var t=start;t<=end;t+=250){var active=t<end&&t>=trade&&report.Windows[0].VocalAt(t)&&report.Windows[1].VocalAt(map?.Invoke(t)??entry+(t-start)*tempo);
   if(active){first??=t;continue;}if(first is {} f){regions.Add(new(f,Math.Min(t,end)));first=null;}
  }return regions.ToArray();
 }
 public static string Subtract(string original,string vocals,string output,IReadOnlyList<VocalActivity> regions,double sourceStart,double beatMs){
  string N(double n)=>n.ToString("0.########",CultureInfo.InvariantCulture);
  var ramp=Math.Clamp(beatMs/1000,.08,.6);
  var terms=regions.Select(r=>{var a=(r.StartMs-sourceStart)/1000;var b=(r.EndMs-sourceStart)/1000;return $"max(0,min(1,min((t-({N(a-ramp)}))/{N(ramp)},({N(b+ramp)}-t)/{N(ramp)})))";}).ToArray();
  var envelope=terms.Length==0?"0":terms.Aggregate((a,b)=>$"max({a},{b})");
  return $"[{vocals}]volume='-0.9*({envelope})':eval=frame,adelay={N(Math.Round(sourceStart*44.1))}S:all=1,apad[vocalcut];[{original}][vocalcut]amix=inputs=2:weights='1 1':normalize=0:duration=first[{output}];";
 }
}
