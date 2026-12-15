using Cratebase.Analysis;
internal static class GuidedKickChecks
{
    public static async Task DiagnoseAsync(string path)
    {
        using var doc=System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(path));var options=new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);var root=doc.RootElement;
        T Read<T>(string key)=>System.Text.Json.JsonSerializer.Deserialize<T>(root.GetProperty(key),options)!;
        var stems=Read<StemVocalReport>("stemReport");var plan=Read<StemArrangementPlan>("stemPlan").Plan;var sa=Read<ElectronicStructure>("sa");var sb=Read<ElectronicStructure>("sb");var tempo=sa.Bpm/sb.Bpm;
        foreach(var (name,index,from,to,bpm) in new[]{("A",0,plan.StartMs,plan.EndMs,sa.Bpm),("B",1,plan.IncomingMs,plan.IncomingMs+(plan.EndMs-plan.StartMs)*tempo,sb.Bpm)})
        {var rhythm=Read<TrackRhythm>("rhythm"+name);Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new{name,from,to,bpm,guide=rhythm.Fit(from,to,bpm),evidence=GuidedKickGrid.Evidence(stems.Windows[index],rhythm,bpm,from,to)}));}
    }
    public static void Run()
    {
        (StemEnergyWindow Window,TrackRhythm Rhythm) Make(double bpm,double phase,bool loudOffbeat,bool slip=false)
        {
            const int count=12000;var beat=60000/bpm;var low=new double[count];var attacks=new double[count];
            for(var i=0;i<count;i++)
            {
                var time=i*5.0;var shifted=time-(slip&&time>=19000&&time<27000?100:0);var age=((shifted-phase)%beat+beat)%beat;var hat=((time-phase-beat/2)%beat+beat)%beat;
                low[i]=(age<100?Math.Exp(-age/35):0)+(loudOffbeat&&hat<60?.7*Math.Exp(-hat/18):0);
                attacks[i]=(age<30?Math.Exp(-age/5):0)+(loudOffbeat&&hat<30?3*Math.Exp(-hat/8):0);
            }
            var beats=Enumerable.Range(0,(int)(60000/beat)).Select(i=>Math.Round((phase+i*beat)/20)*20).ToArray();var down=beats.Where((_,i)=>i%4==0).ToArray();
            return (new(0,250,Enumerable.Range(0,240).Select(_=>new[]{.2,.1,.1,0.0}).ToArray(),0,5,low,attacks),new(1,"fixture","cpu",beats,down,beats.Select(_=>.9).ToArray(),down.Select(_=>.9).ToArray(),60000,0));
        }
        var a=Make(120,137,false);var b=Make(120.7,237,true);
        var immediate=Make(120,0,false);var edge=GuidedKickGrid.Evidence(immediate.Window,immediate.Rhythm,120,0,58000);
        Check(edge?.Grid.Reliable==true&&edge.TimesMs[0]<10,"A real kick at the beginning of the audio is detected without requiring nonexistent pre-roll samples");
        var ga=GuidedKickGrid.Evidence(a.Window,a.Rhythm,120,1000,58000)!;var gb=GuidedKickGrid.Evidence(b.Window,b.Rhythm,120,1000,58000)!;
        Check(ga.Grid.Reliable&&gb.Grid.Reliable&&Math.Abs(gb.Grid.Bpm-120.7)<.02,"Kick evidence follows the actual drum tempo despite a much louder offbeat attack");
        var tempo=ga.Grid.Bpm/gb.Grid.Bpm;var initial=GuidedKickGrid.Compare(ga,gb,1000,57000,1000,tempo);
        var sourceOnly=ga with{TimesMs=ga.TimesMs.Where(t=>t<19000||t>=27000).ToArray()};
        var auditTargets=RenderedKickTargets.Create(sourceOnly,1137,56000,1,[]);
        Check(auditTargets.Length==sourceOnly.TimesMs.Count(t=>t>=1137&&t<57137)&&!auditTargets.Any(t=>t+1137>=19000&&t+1137<27000),"Post-render audit checks actual incoming attacks instead of inventing B kicks during its drumless break");
        var supported=new ElectronicMixPlan(1137,44137,58137,1137,28,.9,"Support",[],BassBridges:[new(20137,23137)]);
        Check(BassBridgeVerification.Confirmed(supported,ga,120,1),"Each borrowed bass beat must have a verified incoming kick on its actual output clock");
        Check(!BassBridgeVerification.Confirmed(supported,ga with{TimesMs=ga.TimesMs.Select(t=>t+8).ToArray()},120,1),"A bass bridge with an eight-millisecond kick error is rejected");
        Check(!BassBridgeVerification.Confirmed(supported,ga with{TimesMs=ga.TimesMs.Where(t=>Math.Abs(t-21137)>10).ToArray()},120,1),"A missing incoming kick cannot be hidden inside temporary bass support");
        var corrected=GuidedKickGrid.Compare(ga,gb,1000,57000,1000+initial.OffsetMs*tempo,tempo);
        Check(initial.Reliable&&corrected.Reliable&&Math.Abs(corrected.OffsetMs)<3&&corrected.DriftMs<=12,"Tempo-mapped real kick events align without choosing the offbeat peak");
        var syncopated=a.Window with{DrumEnvelope=a.Window.DrumEnvelope!.Select((v,i)=>(int)Math.Floor((i*5.0-137)/500)%4==3?0:v).ToArray(),DrumAttack=a.Window.DrumAttack!.Select((v,i)=>(int)Math.Floor((i*5.0-137)/500)%4==3?0:v).ToArray()};
        var sparse=GuidedKickGrid.Evidence(syncopated,a.Rhythm,120,1000,58000)!;
        Check(sparse.Grid.Reliable&&GuidedKickGrid.Compare(sparse,sparse,1137,57000,1137,1).Reliable,"A stable syncopated drum pattern is verified from its actual entrance kicks without inventing four-on-the-floor kicks");
        var varied=ga with{TimesMs=ga.TimesMs.Select(t=>t+8*Math.Sin(t/7000)).ToArray()};
        var phaseMap=VerifiedPhaseRefinement.Create(ga,varied,ga.TimesMs[0],ga.TimesMs[^1],ga.TimesMs[0],1);
        Check(phaseMap!=null,"A pair with a small changing phase offset receives a bounded local tempo map instead of only one average BPM");
        var mappedErrors=ga.TimesMs.Where(t=>t>phaseMap!.StartMs+3000&&t<phaseMap!.EndMs-3000).Select(t=>Math.Abs(phaseMap!.SourceAtTarget(t)-varied.TimesMs.MinBy(v=>Math.Abs(v-t)))).ToArray();
        Check(mappedErrors.Max()<2,"Smoothed local correction follows an eight-millisecond timing wave to within two milliseconds without chasing individual fills");
        var missedEntrance=gb with{TimesMs=gb.TimesMs.Where(t=>t>3000).ToArray()};
        Check(!GuidedKickGrid.Compare(ga,missedEntrance,1000,57000,1000+initial.OffsetMs*tempo,tempo).Reliable,"A long matching tail cannot certify missing kicks at the actual mix entrance");
        var boundary=ga.TimesMs[10]+1;var entry=1000+initial.OffsetMs*tempo+(boundary-1000)*tempo;
        Check(GuidedKickGrid.Compare(ga,gb,boundary,57000,entry,tempo).Reliable,"A kick one millisecond before a rounded marker is retained as entrance evidence");
        var drifting=Make(120,137,false,true);var invalid=GuidedKickGrid.Evidence(drifting.Window,drifting.Rhythm,120,1000,58000);
        Check(invalid?.Grid.Reliable!=true,"A local hundred-millisecond timing slip cannot be hidden by trimming an inconvenient section");
        var lostStem=a.Window with{DrumEnvelope=new double[a.Window.DrumEnvelope!.Length],DrumAttack=new double[a.Window.DrumAttack!.Length],SourceAudio=a.Window};
        var recovered=GuidedKickGrid.Evidence(lostStem,a.Rhythm,120,1000,58000);
        Check(recovered?.Grid.Reliable==true&&recovered.Source=="source-audio","A lost separated kick can be recovered from measured original audio through the same timing gates");
        Check(GuidedKickGrid.Evidence(lostStem with{SourceAudio=drifting.Window},a.Rhythm,120,1000,58000)?.Grid.Reliable!=true,"Original-audio fallback still rejects a local 100-ms timing slip");
        Check(GuidedKickGrid.Evidence(a.Window with{SourceAudio=drifting.Window},a.Rhythm,120,1000,58000)?.Source=="stems","Valid separated evidence stays authoritative instead of switching to a worse source clock");
        var shifted=drifting.Rhythm with{BeatsMs=drifting.Rhythm.BeatsMs.Select(t=>t>=19000&&t<27000?t+100:t).ToArray()};
        Check(GuidedKickGrid.Evidence(drifting.Window,shifted,120,1000,58000)?.Grid.Reliable!=true,"A model following the same local timing slip cannot hide it from the full-grid audio check");
        var quiet=a.Window with{DrumEnvelope=a.Window.DrumEnvelope!.Select((v,i)=>i*5>=19000&&i*5<27000?0:v).ToArray(),DrumAttack=a.Window.DrumAttack!.Select((v,i)=>i*5>=19000&&i*5<27000?0:v).ToArray()};
        var fillRhythm=a.Rhythm with{BeatsMs=a.Rhythm.BeatsMs.Select(t=>t>=19000&&t<27000?t+100:t).ToArray()};
        Check(GuidedKickGrid.Evidence(quiet,fillRhythm,120,1000,58000)?.Grid.Reliable==true,"Wrong model beats during an actual drumless break do not invalidate otherwise consistent audio kicks");
        var plans=new[]{new StemArrangementCandidate(new(0,30000,60000,0,32,.8,"Long",[]),10,true),new StemArrangementCandidate(new(28000,44000,60000,28000,16,.8,"Short verified window",[]),5,true)};
        var alternative=KickVerifiedPlanSelector.Choose(plans,new(1,"fixture","cpu",0,[a.Window,drifting.Window]),a.Rhythm,drifting.Rhythm,120,120,default);
        Check(alternative?.Plan.Profile=="Short verified window"&&alternative.Pair.Reliable,"A lower-ranked valid window is selected when the longer musical proposal contains an actual timing slip");
        var crowded=Enumerable.Range(0,40).Select(i=>plans[0] with{Score=100-i}).Append(plans[1]).ToArray();
        Check(KickVerifiedPlanSelector.Choose(crowded,new(1,"fixture","cpu",0,[a.Window,drifting.Window]),a.Rhythm,drifting.Rhythm,120,120,default)?.Plan.OverlapBars==16,"Near-duplicate long proposals cannot crowd a verified shorter length out of the bounded search");
    }
    private static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);}
}
