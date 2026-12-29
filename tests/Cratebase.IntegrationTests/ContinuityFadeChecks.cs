using Cratebase.Analysis;
using Cratebase.Core.Models;
internal static class ContinuityFadeChecks
{
 public static void Run(){
  WaveformData Wave(Func<double,double> level)=>new(){DurationMs=60000,Columns=Enumerable.Range(0,600).Select(n=>new WaveformColumn((float)level(n*100),0,0)).ToArray()};
  var a=Wave(t=>t<58000?.3:0);var instant=Wave(t=>.3);
  var quick=ContinuityFadePlanner.Plan(a,instant);Check(quick.OverlapMs is >=1000 and <=2500,"Immediate full-level entrances use a short 1–2.5-second handoff");
  var build=Wave(t=>.3*Math.Clamp(t/12000,.02,1));var slow=ContinuityFadePlanner.Plan(a,build);
  Check(slow.OverlapMs is >=8000 and <=20000,"A quiet build-up receives a longer overlap based on its measured rise");
  Check(slow.OutgoingGain.Where(p=>p.TimeMs<3000).All(p=>p.Gain>.8),"Outgoing audio is held up while the incoming build is still quiet");
  var delayed=Wave(t=>t<45000?.02:.02+.28*Math.Min(1,(t-45000)/5000));var capped=ContinuityFadePlanner.Plan(a,delayed);
  Check(capped.OverlapMs<=20000&&capped.IncomingMs>20000,"An overlong quiet intro is entered within 20 seconds of useful energy instead of leaving quiet solo playback");
  Check(slow.EndMs<=58250&&slow.IncomingMs+slow.OverlapMs<build.DurationMs,"Silent outgoing padding is excluded and handoff retains the correct incoming source position");
  Check(slow.OutgoingGain[0].Gain==1&&slow.OutgoingGain[^1].Gain==0&&slow.OutgoingGain.All(p=>double.IsFinite(p.Gain)&&p.Gain is >=0 and <=1),"Gain automation stays bounded and ends fully on the incoming track");
  var late=ContinuityFadePlanner.Plan(a,build,55000);Check(late.StartMs>=55000&&late.OverlapMs is >=1000 and <=3000&&Math.Abs(late.IncomingMs+late.OverlapMs-slow.IncomingMs-slow.OverlapMs)<1,"Late preparation shortens the fade and skips the quiet part instead of missing its deadline");
  var tail=ContinuityFadePlanner.Plan(a,build,59000);Check(tail.StartMs>=59000&&tail.OverlapMs>=1000&&tail.EndMs<=a.DurationMs,"A late request inside an already quiet outro still schedules within the remaining original audio");
  var emergency=ContinuityFadePlanner.SingleRhythm(a,instant,120,128);
  double Gain(FadeGain[] points,double t){for(var i=1;i<points.Length;i++)if(t<=points[i].TimeMs){var x=points[i-1];var y=points[i];return x.Gain+(y.Gain-x.Gain)*(t-x.TimeMs)/(y.TimeMs-x.TimeMs);}return points[^1].Gain;}
  Check(emergency.BeatOverlapAvoided&&Enumerable.Range(0,501).All(t=>Gain(emergency.OutgoingGain,t)*Gain(emergency.IncomingGain!,t)==0),"An unverified rhythmic emergency never sums two unsynchronized drum tracks");
 }
 private static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS: "+label);}
}
