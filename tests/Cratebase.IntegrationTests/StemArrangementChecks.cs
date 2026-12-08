using Cratebase.Analysis;
using Cratebase.Core.Models;

internal static class StemArrangementChecks
{
    public static void Run()
    {
        StemEnergyWindow Window(double start,bool incoming,bool collision=false)
        {
            double[] At(double t)
            {
                if(incoming){var pause=t>=38000&&t<40000;var full=t>=40000;return [pause?0:full?.4:.12,pause?0:full?.35:.1,full?.08:.02,collision?.2:0];}
                var outro=t>=240000;return [outro?.12:.5,outro?.1:.45,outro?.03:.25,collision||!outro?.2:0];
            }
            var energy=Enumerable.Range(0,360).Select(i=>At(start+i*250)).ToArray();
            return new(start,250,energy,start,10,Enumerable.Range(0,9000).Select(i=>At(start+i*10)[0]).ToArray());
        }
        var a=new Track{Id=1,DurationMs=300000,Bpm=120,GenreRaw="Techno"};var b=new Track{Id=2,DurationMs=300000,Bpm=120,GenreRaw="Techno"};
        var structure=new ElectronicStructure(120,0,[],.8);var fallback=new ElectronicMixPlan(236000,268000,300000,0,32,.8,"Fallback",[]);
        var report=new StemVocalReport(1,"fixture","cpu",0,[Window(210000,false),Window(0,true)]);
        var result=StemArrangementPlanner.Plan(a,b,structure,structure,report,fallback,0,32);
        Check(result.Safe&&result.Plan.OverlapBars==32,"Measured drum intro and outgoing outro support a 128-beat / 32-bar overlap");
        Check(result.KickReturnsB.Any(t=>Math.Abs(t-40000)<1),"Kick return after a four-beat intro break is marked");
        var quieter=report.Windows[1] with{Energy=report.Windows[1].Energy.Select(r=>r.Select(v=>v*.2).ToArray()).ToArray(),DrumEnvelope=report.Windows[1].DrumEnvelope!.Select(v=>v*.2).ToArray()};
        Check(StemArrangementPlanner.Plan(a,b,structure,structure,new(1,"fixture","cpu",0,[report.Windows[0],quieter]),fallback,0,32).Safe,"A real incoming kick return over a drum-only outro is not rejected solely because its master is quieter");
        var phase=StemArrangementPlanner.Plan(a,b,structure,structure with{GridMs=1500},report,fallback,0,32);
        Check(phase.Plan.IncomingMs<250,"A clean opening starts at its first kick instead of skipping three beats for an uncertain global bar phase");
        Check(Math.Abs(result.Plan.TradeMs-(result.Plan.StartMs+40000))<1&&Math.Abs(result.Plan.TradeMs-(result.Plan.StartMs+32000))>1000,"Bass trade follows the incoming kick return and energy takeover rather than the midpoint");
        var blocked=StemArrangementPlanner.Plan(a,b,structure,structure,new(1,"fixture","cpu",0,[Window(210000,false,true),Window(0,true,true)]),fallback,0,32);
        Check(!blocked.Safe&&blocked.Plan.Warnings.Any(w=>w.Contains("Vocal")),"Unavoidable simultaneous vocals require review rather than an automatic blend");
        var preTrade=StemArrangementPlanner.Plan(a,b,structure,structure,new(1,"fixture","cpu",0,[Window(210000,false,true),Window(0,true,true)]),fallback,0,32,allowVocalDucking:true);
        Check(!preTrade.Safe,"Enabling outgoing vocal removal cannot approve competing vocals before the bass trade");
        var lateVocalA=Window(210000,false) with{Energy=Window(210000,false).Energy.Select((v,i)=>new[]{v[0],v[1],v[2],210000+i*250>=276000?.2:v[3]}).ToArray()};
        var lateVocalB=Window(0,true) with{Energy=Window(0,true).Energy.Select((v,i)=>new[]{v[0],v[1],v[2],i*250>=40000?.2:0}).ToArray()};
        var stemHandoff=StemArrangementPlanner.Plan(a,b,structure,structure,new(1,"fixture","cpu",0,[lateVocalA,lateVocalB]),fallback,0,32,allowVocalDucking:true);
        Check(stemHandoff.Safe&&stemHandoff.Plan.EndMs-stemHandoff.Plan.TradeMs>=16000,"A post-trade vocal handoff retains a 32-bar blend and at least eight bars of outgoing instrumental tail");
        var automatic=StemArrangementPlanner.Plan(a,b,structure,structure,report,fallback,0);
        Check(automatic.Plan.EndMs-automatic.Plan.StartMs>=30000&&automatic.Plan.EndMs-automatic.Plan.StartMs<=90000,"Automatic duration is selected from the measured arrangement within the long-overlap window");
        var flat=new StemEnergyWindow(0,250,Enumerable.Range(0,360).Select(_=>new[]{.2,.2,.02,0.0}).ToArray());
        var flatA=flat with{StartMs=210000};
        var unproven=StemArrangementPlanner.Plan(a,b,structure with{Confidence=.45},structure with{Confidence=.45},new(1,"fixture","cpu",0,[flatA,flat]),fallback,0,32);
        Check(!unproven.Safe&&unproven.Plan.Warnings.Any(w=>w.Contains("Rasterpunkt")),"Flat energy and an arbitrary grid point cannot authorize a bass trade");
        var drumTools=StemArrangementPlanner.Plan(a,b,structure with{Confidence=.9},structure with{Confidence=.9},new(1,"fixture","cpu",0,[flatA,flat]),fallback,0,32);
        Check(drumTools.Safe,"Confirmed bar grids with drum-only intro/outro do not need an invented energy crossover");
        Check(StemArrangementPlanner.KickReturns(Window(210000,false),120,0).Length==0,"The first kick of a cropped outro is not invented as a break return");
        var shifted=Window(0,true);
        // Move the four-beat break and return by one bar: no assumed four-bar
        // epoch can put a marker here, but the measured return still can.
        shifted=shifted with{Energy=shifted.Energy.Select((_,i)=>WindowAt(i*250-2000)).ToArray(),DrumEnvelope=shifted.DrumEnvelope!.Select((_,i)=>WindowAt(i*10-2000)[0]).ToArray()};
        double[] WindowAt(double t){var pause=t>=38000&&t<40000;var full=t>=40000;return [pause?0:full?.4:.12,pause?0:full?.35:.1,full?.08:.02,0];}
        var moved=StemArrangementPlanner.Plan(a,b,structure,structure,new(1,"fixture","cpu",0,[Window(210000,false),shifted]),fallback,0,32);
        Check(moved.Safe&&Math.Abs(moved.Plan.TradeMs-moved.Plan.StartMs-42000)<1,"A measured four-beat break return overrides a wrong four-bar phase");
        var outgoingBreak=Window(210000,false);
        outgoingBreak=outgoingBreak with{DrumEnvelope=outgoingBreak.DrumEnvelope!.Select((v,i)=>i*10+210000>=268000&&i*10+210000<270000?0:v).ToArray(),Energy=outgoingBreak.Energy.Select((v,i)=>i*250+210000>=268000&&i*250+210000<270000?new[]{0.0,0,.03,0}:v).ToArray()};
        var paired=StemArrangementPlanner.Plan(a,b,structure,structure,new(1,"fixture","cpu",0,[outgoingBreak,Window(0,true)]),fallback,0,32);
        Check(paired.Safe&&Math.Abs(paired.Plan.StartMs-230000)<1&&Math.Abs(paired.Plan.TradeMs-270000)<1,"Joint planning moves the whole intro so both measured break returns coincide at the bass trade");
        var refined=StemArrangementPlanner.Plan(a,b,structure,structure,new(1,"fixture","cpu",0,[outgoingBreak,Window(0,true)]),paired.Plan with{EndMs=paired.Plan.EndMs-8000},0,32,300000);
        Check(Math.Abs(refined.Plan.EndMs-paired.Plan.EndMs)<1,"Repeated grid refinement retains a fixed outro limit instead of ratcheting the entire mix earlier");
        var fill=Window(0,true) with{DrumEnvelope=Enumerable.Range(0,9000).Select(i=>i*10>=38000&&i*10<40000?.03:i*10>=40000?.4:.12).ToArray()};
        Check(StemArrangementPlanner.KickReturns(fill,120,0).Any(t=>Math.Abs(t-40000)<1),"A four-beat fill with residual drum noise still exposes its kick return");
        var returns=StemArrangementPlanner.KickReturns(fill,120,0);
        Check(returns.Zip(returns.Skip(1)).All(p=>p.Second-p.First>=2000-.01),"The recovery after one break is not mislabeled as several consecutive phrase starts");
        var longA=new Track{Id=1,DurationMs=390000,Bpm=120,GenreRaw="Techno"};
        var lateWindow=Window(0,true) with{Energy=Enumerable.Range(0,360).Select(i=>WindowAt(i*250-20000)).ToArray(),DrumEnvelope=Enumerable.Range(0,9000).Select(i=>WindowAt(i*10-20000)[0]).ToArray()};
        var lateReport=new StemVocalReport(1,"fixture","cpu",0,[Window(300000,false),lateWindow]);var lateFallback=fallback with{StartMs=326000,TradeMs=358000,EndMs=390000};
        var late=StemArrangementPlanner.Plan(longA,b,structure with{Confidence=.45},structure with{Confidence=.45},lateReport,lateFallback,0);
        Check(late.Safe&&late.Plan.OverlapBars>32&&late.Plan.EndMs-late.Plan.TradeMs>=8000,"A late incoming return expands the overlap instead of ending A immediately after its bass trade");
        Check(late.Candidates!.Where(c=>c.Safe).All(c=>c.Plan.EndMs-c.Plan.TradeMs>=8000-1),"Every automatic alternative preserves at least four bars after the bass handoff");
        var tooShort=StemArrangementPlanner.Plan(longA,b,structure with{Confidence=.45},structure with{Confidence=.45},lateReport,lateFallback,0,32);
        Check(!tooShort.Safe,"A forced length with no post-trade phrase cannot be automatically approved");
        var entranceBreak=Window(210000,false) with{DrumEnvelope=Window(210000,false).DrumEnvelope!.Select((v,i)=>i*10+210000>=256000&&i*10+210000<260000?.005:v).ToArray()};
        Check(!StemArrangementPlanner.HasKickBed(entranceBreak,256000,120)&&StemArrangementPlanner.HasKickBed(entranceBreak,262000,120),"A breakdown cannot masquerade as a usable mix entrance while a later drum outro remains available");
        Check(!StemArrangementPlanner.HasKickBed(Window(0,true),38000,120),"A bass handoff cannot begin inside the incoming track's drum break");
        Check(!StemArrangementPlanner.HasKickBed(entranceBreak,252000,120,16),"Four-bar entrance protection also rejects starting just before a breakdown");
        Check(!StemArrangementPlanner.HasOnlyShortFills(entranceBreak,248000,262000,120),"A long breakdown before the bass handoff cannot be hidden behind a clean entrance");
        Check(StemArrangementPlanner.HasOnlyShortFills(Window(0,true),30000,42000,120),"A normal four-beat fill before its kick return remains usable");
        var sections=StemSectionMap.Analyze(Window(0,true),120,0,300000);
        Check(sections.Any(s=>s.Label.Contains("Break")&&s.StartMs<=38000&&s.EndMs>=40000),"Measured four-beat break appears as a structural section");
        Check(sections.All(s=>s.StartMs>=0&&s.EndMs<=90000)&&!sections.Any(s=>s.Label.Contains("Chorus")),"Local evidence never invents verse/chorus labels or sections outside the analyzed audio");
        Check(StemSectionMap.Analyze(Window(210000,false,true),120,0,300000).Any(s=>s.Label.Contains("Vocal")),"Vocal sections remain visible even when the drum bed is loud");
        var longFlat=new StemEnergyWindow(0,250,Enumerable.Range(0,480).Select(_=>new[]{.2,.2,.02,0.0}).ToArray());
        var longReport=new StemVocalReport(1,"fixture","cpu",0,[longFlat with{StartMs=180000},longFlat]);
        var extended=StemArrangementPlanner.Plan(a,b,structure with{Confidence=.9},structure with{Confidence=.9},longReport,fallback,0,56);
        Check(extended.Safe&&extended.Plan.OverlapBars==56&&extended.Plan.EndMs-extended.Plan.StartMs==112000,"Measured drum-only sections permit a 112-second overlap instead of the old 90-second cap");
        var lateVocals=longFlat with{StartMs=180000,Energy=longFlat.Energy.Select((e,i)=>new[]{e[0],e[1],e[2],i*250+180000>=244000&&i*250+180000<250000?.3:0}).ToArray()};
        var earlyVocals=longFlat with{Energy=longFlat.Energy.Select((e,i)=>new[]{i*250>=16000?.4:e[0],i*250>=16000?.35:e[1],e[2],i*250<15000?.3:0}).ToArray()};
        var avoidVocals=StemArrangementPlanner.Plan(a,b,structure with{Confidence=.9},structure with{Confidence=.9},new(1,"fixture","cpu",0,[lateVocals,earlyVocals]),fallback,236000);
        Check(avoidVocals.Safe&&avoidVocals.Plan.StartMs>=250000,"Two vocal phrases shift an automatic overlap later instead of mixing the voices together");
        Check(avoidVocals.Plan.EndMs-avoidVocals.Plan.TradeMs>=8000,"Delaying for vocals still preserves the post-trade outgoing phrase");
        var extendedA=new Track{Id=11,DurationMs=600000,Bpm=120,GenreRaw="Techno"};
        var broad=new StemEnergyWindow(0,250,Enumerable.Range(0,1440).Select(_=>new[]{.2,.2,.02,0.0}).ToArray());
        var musical=StemArrangementPlanner.Plan(extendedA,b,structure with{Confidence=.9},structure with{Confidence=.9},new(1,"fixture","cpu",0,[broad with{StartMs=240000},broad]),fallback with{StartMs=408000,EndMs=600000,TradeMs=504000},0,96);
        Check(musical.Safe&&musical.Plan.OverlapBars==96&&musical.Plan.EndMs-musical.Plan.StartMs==192000,"A musically valid 96-bar overlap is not rejected by a 120-second ceiling");
        var firstPart=new StemEnergyWindow(0,250,Enumerable.Range(0,480).Select(_=>new[]{.1,.2,.3,.4}).ToArray(),0,10,Enumerable.Repeat(.2,12000).ToArray(),Enumerable.Repeat(.3,12000).ToArray());
        var secondPart=firstPart with{StartMs=116000,DrumStartMs=116000};var stitched=StemVocalProbe.Stitch([firstPart,secondPart],0,236000);
        Check(stitched.Energy.Length==944&&stitched.DrumEnvelope!.All(x=>Math.Abs(x-.2)<1e-8)&&stitched.DrumAttack!.All(x=>Math.Abs(x-.3)<1e-8),"Overlapping inference blocks stitch onto one continuous measured timeline without a 120-second music limit");
        var rounded=StemVocalProbe.Stitch([firstPart with{StartMs=1,DrumStartMs=1},secondPart with{StartMs=116001,DrumStartMs=116001}],.6,236000.6);
        Check(rounded.Energy.Length==944,"Sub-millisecond decoder rounding at span boundaries does not reject a fully covered analysis");
        try{StemVocalProbe.Stitch([firstPart,secondPart with{StartMs=125000}],0,236000);throw new Exception("A real analysis gap was accepted");}catch(ArgumentException){Console.WriteLine("PASS: Genuine missing stem blocks still fail instead of inventing evidence");}
        var whole=new Cratebase.Core.Models.WaveformData{DurationMs=240000,Columns=Enumerable.Range(0,2400).Select(i=>new Cratebase.Core.Models.WaveformColumn(i<200||i>2200?.1f:i>=1000&&i<1200?.01f:.7f,.2f,.15f)).ToArray()};
        var wholeSections=SongStructureMap.Analyze(whole,structure);Check(wholeSections[0].StartMs==0&&wholeSections[^1].EndMs==240000&&wholeSections.All(s=>s.Source=="acoustic-recurrence"&&s.VocalRatio==null),"Whole-song structure covers the recording while retaining unknown vocals outside stem measurements");
        var measured=new[]{new StemSection(100000,120000,"Vocal-Phrase",.8,.7)};var overlay=SongStructureMap.Overlay(wholeSections,measured);
        Check(overlay.Any(s=>s.Label=="Vocal-Phrase")&&overlay.Zip(overlay.Skip(1)).All(p=>p.First.EndMs<=p.Second.StartMs),"Measured vocal evidence replaces only its actual whole-song interval, without overlapping or invented coverage");
    }
    private static void Check(bool condition,string message){if(!condition)throw new Exception(message);Console.WriteLine("PASS: "+message);}
}
