using Cratebase.Core.Models;
namespace Cratebase.Analysis;
public sealed record FadeGain(double TimeMs,double Gain);
public sealed record ContinuityFadePlan(double StartMs,double EndMs,double IncomingMs,double TakeoverMs,FadeGain[] OutgoingGain,FadeGain[]? IncomingGain=null,bool BeatOverlapAvoided=false)
{
 public double OverlapMs=>EndMs-StartMs;
}
/// <summary>Energy-aware full-band handoff for a successor without a verified beat mix.</summary>
public static class ContinuityFadePlanner
{
 public static ContinuityFadePlan SingleRhythm(WaveformData a,WaveformData b,double bpmA,double bpmB,double earliestStartMs=0)
 {
  var ordinary=Plan(a,b,earliestStartMs);var handoff=Math.Min(a.DurationMs-250,ordinary.EndMs-250);
  var ga=LocalBeatGrid.Analyze(a,a.DurationMs,bpmA,Math.Max(0,handoff-30000),handoff);
  if(ga.Reliable){var aligned=ga.PhaseMs+Math.Floor((handoff-ga.PhaseMs)/(60000/ga.Bpm))*(60000/ga.Bpm);if(aligned-250>=earliestStartMs)handoff=aligned;}
  var entry=ordinary.IncomingMs+Math.Max(0,ordinary.OverlapMs-500);
  var gb=LocalBeatGrid.Analyze(b,b.DurationMs,bpmB,entry,Math.Min(b.DurationMs,entry+30000));
  if(gb.Reliable){var kick=gb.PhaseMs+Math.Ceiling((entry+250-gb.PhaseMs)/(60000/gb.Bpm))*(60000/gb.Bpm);if(kick+500<b.DurationMs)entry=kick-250;}
  if(handoff-250<earliestStartMs||entry+500>=b.DurationMs)throw new ArgumentException("Zu wenig Audio für einen sicheren Einzeldeckwechsel.");
  return new(handoff-250,handoff+250,entry,handoff,[new(0,1),new(245,1),new(250,0),new(500,0)],
      [new(0,0),new(250,0),new(255,1),new(500,1)],true);
 }
 public static ContinuityFadePlan Plan(WaveformData a,WaveformData b,double earliestStartMs=0)
 {
  if(a.Columns.Count<2||b.Columns.Count<2||a.DurationMs<2000||b.DurationMs<2000)throw new ArgumentException("Zu wenig Audio für eine Überblendung.");
  double Envelope(WaveformData w,double from,double to){
   if(w.RmsEnvelope is {Count:>0} rms&&w.EnergyStepMs>0){var first=Math.Clamp((int)(from/w.EnergyStepMs),0,rms.Count-1);var last=Math.Clamp((int)Math.Ceiling(to/w.EnergyStepMs),first+1,rms.Count);double power=0;for(var i=first;i<last;i++)power+=rms[i]*rms[i];return Math.Sqrt(power/(last-first));}
   var lo=Math.Clamp((int)(from/w.DurationMs*w.Columns.Count),0,w.Columns.Count-1);var hi=Math.Clamp((int)Math.Ceiling(to/w.DurationMs*w.Columns.Count),lo+1,w.Columns.Count);double sum=0;for(var i=lo;i<hi;i++){var c=w.Columns[i];sum+=c.Low*c.Low+c.Mid*c.Mid+c.High*c.High;}return Math.Sqrt(sum/(hi-lo))*w.LinearScale;
  }
  double Reference(WaveformData w){var levels=new List<double>();for(var t=0d;t<w.DurationMs;t+=500)levels.Add(Envelope(w,t,t+500));return Math.Max(.001,levels.Order().ElementAt((int)((levels.Count-1)*.9)));}
  var ra=Reference(a);var rb=Reference(b);
  var end=(double)a.DurationMs;
  while(end>1500&&Envelope(a,end-250,end)<ra*.5)end-=250;
  if(earliestStartMs>0)end=Math.Max(end,Math.Min(a.DurationMs,earliestStartMs+1500));
  var firstIndex=0;for(;firstIndex<b.Columns.Count-1;firstIndex++){var c=b.Columns[firstIndex];if(Math.Sqrt(c.Low*c.Low+c.Mid*c.Mid+c.High*c.High)*b.LinearScale>=rb*.03)break;}
  var first=firstIndex/(double)b.Columns.Count*b.DurationMs;
  if(first+1500>=b.DurationMs)throw new ArgumentException("Kein ausreichend langer hörbarer Einstieg.");
  var dominant=first;var limit=Math.Min(b.DurationMs-1500,Math.Max(120000,b.DurationMs*.3));
  for(;dominant<limit;dominant+=250){if(Enumerable.Range(0,4).Count(i=>Envelope(b,dominant+i*250,dominant+(i+1)*250)>=rb*.7)>=3)break;}
  if(dominant>=limit)dominant=first; // genuinely quiet material keeps its own level
  var entry=Math.Max(first,dominant-18500);var overlap=Math.Clamp(dominant-entry+1500,1000,20000);
  overlap=Math.Min(overlap,Math.Min(end-500,b.DurationMs-entry-500));
  if(end-overlap<earliestStartMs){var available=Math.Max(0,end-earliestStartMs);entry+=overlap-available;overlap=available;}
  if(overlap<1000)throw new ArgumentException("Zu wenig Audio für eine Überblendung.");
  var start=end-overlap;var initial=Envelope(a,start,start+1000);var final=Envelope(b,entry+overlap-1000,entry+overlap);
  var gains=new List<FadeGain>();var previous=1d;var takeover=overlap/2;var taken=false;
  var fadeIn=Math.Min(1000,overlap*.25);var release=Math.Min(1500,overlap*.4);
  for(var t=0d;t<overlap;t+=250){
   var u=t/overlap;var smooth=u*u*(3-2*u);var target=initial*initial*(1-smooth)+final*final*smooth;
   var incoming=Envelope(b,entry+t,entry+t+500)*Math.Sin(Math.PI/2*Math.Min(1,t/fadeIn));
   var outgoing=Envelope(a,start+t,start+t+500);
   var desired=Math.Clamp(Math.Sqrt(Math.Max(0,target-incoming*incoming))/Math.Max(.001,outgoing),0,1);
   var gain=previous+(desired-previous)*.5;
   gain=Math.Min(gain,Math.Cos(Math.PI/2*Math.Clamp((t-(overlap-release))/release,0,1)));
   if(!taken&&incoming*incoming>=outgoing*outgoing*gain*gain){takeover=t;taken=true;}
   gains.Add(new(t,gain));previous=gain;
  }
  gains[0]=new(0,1);gains.Add(new(overlap,0));
  return new(start,end,entry,start+takeover,gains.ToArray());
 }
}
