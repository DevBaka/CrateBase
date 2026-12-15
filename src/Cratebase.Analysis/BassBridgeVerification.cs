namespace Cratebase.Analysis;
/// <summary>Temporary bass support requires a measured incoming attack on each borrowed beat.</summary>
public static class BassBridgeVerification
{
 public static bool Confirmed(ElectronicMixPlan plan,GuidedKickEvidence? incoming,double bpmA,double tempo,Func<double,double>? map=null){
  if(plan.BassBridges is not {Count:>0} bridges)return true;
  if(incoming?.Grid.Reliable!=true||bpmA is <40 or >300||tempo is <.94 or >1.06)return false;
  var beat=60000/bpmA;
  foreach(var bridge in bridges){
   if(!double.IsFinite(bridge.StartMs)||!double.IsFinite(bridge.EndMs)||bridge.StartMs<plan.StartMs||bridge.EndMs>plan.TradeMs+1||bridge.EndMs<=bridge.StartMs||bridge.EndMs-bridge.StartMs>8.1*beat)return false;
   for(var at=bridge.StartMs;at<bridge.EndMs-1;at+=beat){
    var expected=map?.Invoke(at)??plan.IncomingMs+(at-plan.StartMs)*tempo;
    if(incoming.TimesMs.Length==0||incoming.TimesMs.Min(t=>Math.Abs(t-expected))/tempo>4)return false;
   }
  }
  return true;
 }
 public static double[] Targets(ElectronicMixPlan plan,double bpmA)=>plan.BassBridges?.SelectMany(b=>Enumerable.Range(0,(int)Math.Ceiling((b.EndMs-b.StartMs)/(60000/bpmA))).Select(n=>b.StartMs+n*60000/bpmA)).Where(t=>t>=plan.StartMs&&t<plan.EndMs).ToArray()??[];
}
