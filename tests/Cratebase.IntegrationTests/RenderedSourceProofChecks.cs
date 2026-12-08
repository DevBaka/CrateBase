using Cratebase.Analysis;
internal static class RenderedSourceProofChecks{
 public static void Run(){
 const int count=13000;const double step=5;var low=new double[count];var attack=new double[count];
 for(var i=0;i<count;i++){var t=i*step;var beat=(int)Math.Floor(t/500);var age=t%500;var level=.7+.2*Math.Sin(beat*.41);low[i]=age<150?level*Math.Exp(-age/40):0;attack[i]=age<30?level*Math.Exp(-age/7):0;}
 var source=new StemEnergyWindow(0,250,[],0,step,low,attack);
 double At(double[] a,double time){var p=time/step;var i=(int)Math.Floor(p);return i<0||i+1>=a.Length?0:a[i]+(a[i+1]-a[i])*(p-i);}
 StemEnergyWindow Render(bool slip)=>new(0,250,[],0,step,Enumerable.Range(0,12000).Select(i=>At(low,(i*step-50-(slip&&i*step>=20000&&i*step<28000?100:0))*1.01)).ToArray(),Enumerable.Range(0,12000).Select(i=>At(attack,(i*step-50-(slip&&i*step>=20000&&i*step<28000?100:0))*1.01)).ToArray());
 var correct=RenderedBeatProbe.Check(source,Render(false),121.2,60000,0,1.01,[]);
 if(!correct.Verified||Math.Abs(correct.AdvanceMs-50)>5)throw new Exception("A stable output delay was not verified against its same-source tempo reference: "+correct);
 var quietLow=low.Select((v,i)=>i*step<12000?v*.3:v).ToArray();var quietAttack=attack.Select((v,i)=>i*step<12000?v*.3:v).ToArray();
 var quietSource=source with{DrumEnvelope=quietLow,DrumAttack=quietAttack};
 var quietOutput=source with{DrumEnvelope=Enumerable.Range(0,12000).Select(i=>At(quietLow,i*step-50)).ToArray(),DrumAttack=Enumerable.Range(0,12000).Select(i=>At(quietAttack,i*step-50)).ToArray()};
 if(!RenderedBeatProbe.Check(quietSource,quietOutput,120,60000,0,1,[]).Verified)throw new Exception("A quiet but uniquely matching source intro failed the same-source processing proof");
 if(BeatPairAlignment.Analyze(quietSource,quietOutput,0,60000,0,1,120).Reliable)throw new Exception("The generic two-track proof lost its minimum attack-support guard");
 Console.WriteLine("PASS: A quiet same-source intro is verified by strong unique correlation while the independent two-track beat guard remains strict");
 var targets=Enumerable.Range(2,110).Select(n=>n*500/1.01).ToArray();
 var oneSlip=source with{DrumEnvelope=Enumerable.Range(0,12000).Select(i=>At(low,(i*step-50-(i*step>=19700&&i*step<20100?8:0))*1.01)).ToArray(),DrumAttack=Enumerable.Range(0,12000).Select(i=>At(attack,(i*step-50-(i*step>=19700&&i*step<20100?8:0))*1.01)).ToArray()};
 var ordinary=RenderedBeatProbe.Check(source,Render(false),121.2,60000,0,1.01,[],targets);if(!ordinary.Verified)throw new Exception("A correctly rendered per-attack audit failed: "+ordinary);
 var isolated=RenderedBeatProbe.Check(source,oneSlip,121.2,60000,0,1.01,[],targets);if(isolated.Verified||isolated.MaxLocalErrorMs<6)throw new Exception("One isolated eight-millisecond flam was hidden by the whole-transition average: "+isolated);
 var feedback=StretchFeedback.Correct(isolated,60000,1.01,[]);if(feedback==null||feedback.Length<24)throw new Exception("A bounded local rendering correction was not generated");
 var repeated=StretchFeedback.Correct(isolated,60000,1.01,[],feedback);if(repeated==null)throw new Exception("A second bounded processor correction failed");
 var eventTime=isolated.Events!.MaxBy(e=>Math.Abs(e.DelayMs-isolated.AdvanceMs))!.TimeMs;
 if(ElasticKickAlignment.Interpolate(repeated,eventTime)<=ElasticKickAlignment.Interpolate(feedback,eventTime))throw new Exception("Processor feedback did not retain the first correction before advancing a still late kick");
 Console.WriteLine("PASS: Per-attack audit catches one isolated 8-ms timing error; bounded feedback accumulates processor corrections without changing source cues");
 var wrong=RenderedBeatProbe.Check(source,Render(true),121.2,60000,0,1.01,[]);if(wrong.Verified)throw new Exception("An actual local rendering slip was accepted");
 Console.WriteLine("PASS: Same-source post-render proof finds a 50-ms delay after tempo conversion and rejects an actual 100-ms local timing slip");
 }
}
