using Cratebase.Analysis;
using Cratebase.Core.Models;

internal static class PhraseChecks
{
    public static void Run()
    {
        // 128 bars, changing bass/mid arrangements every 32 bars and a one-bar break before each drop.
        const double bpm=128;const int duration=240000;
        var columns=Enumerable.Range(0,24000).Select(i=>
        {
            var bar=(int)(i/100.0/(240/bpm));var section=bar/32;var gap=bar%32==31;
            return new WaveformColumn(gap?.02f:section%2==0?.8f:.4f,section%2==0?.2f:.9f,.3f);
        }).ToArray();
        var structure=ElectronicPhraseAnalyzer.Analyze(new(){Columns=columns},duration,bpm,0);
        Check(structure.Phrases.Any(p=>Math.Abs(p.PositionMs-60000)<4000),"Audio novelty locates the 32-bar arrangement change / preceding break");
        Check(structure.Phrases.All(p=>p.PositionMs>=0&&p.PositionMs<=duration),"All phrase candidates remain inside the source");
        var a=new Track{Id=1,Bpm=bpm,DurationMs=duration,GenreRaw="Techno",MusicalKey="8A"};
        var b=new Track{Id=2,Bpm=130,DurationMs=duration,GenreRaw="Techno",MusicalKey="9A"};
        var ea=SetPlanEntry.For(a);var eb=SetPlanEntry.For(b);var prior=eb.PlayMs;
        ElectronicPhraseAnalyzer.PlanPair(a,b,structure,structure,ea,eb);ea.Validate(a);eb.Validate(b);
        Check(eb.PlayMs==prior&&eb.MixInMs!=null,"Incoming cue is separate from the same track's outgoing transition");
        Check(ea.FadeOutMs-ea.PlayMs<=120000&&ea.BassTradeMs>ea.PlayMs,"Planned overlap is renderable and contains a bass swap");
        var steady=ElectronicPhraseAnalyzer.Analyze(new(){Columns=Enumerable.Repeat(new WaveformColumn(.5f,.3f,.2f),24000).ToArray()},duration,bpm,0);
        Check(steady.Phrases.All(p=>!p.AudioEvidence),"A uniform waveform does not turn periodic grid positions into detected audio structure");
        var sourceWave=new WaveformData{Columns=columns};
        const double actualBpm=128.384;var beatMs=60000/actualBpm;
        var kickWave=new WaveformData{Columns=Enumerable.Range(0,60000).Select(i=>{var phase=((i*5-123)%beatMs+beatMs)%beatMs;return new WaveformColumn((float)Math.Exp(-Math.Pow(Math.Min(phase,beatMs-phase)/9,2)),.1f,.1f);}).ToArray()};
        Check(Math.Abs(ElectronicPhraseAnalyzer.RefineTempo(kickWave,300000,128)-actualBpm)<.08,"Long-range kick coherence corrects a small rounded metadata tempo without an octave jump");
        var live=ElectronicTransitionPlanner.Plan(a,b,sourceWave,sourceWave,structure,structure,"genre");
        Check(live.OverlapBars==32&&live.EndMs-live.StartMs>=59000,"Techno genre profile overlaps for 32 bars, about a minute, independently of the bass-swap speed");
        var arrangement=new WaveformData{Columns=Enumerable.Range(0,30000).Select(i=>i<3200||i>=23600?new WaveformColumn(.2f,.08f,.08f):new WaveformColumn(.8f,.8f,.6f)).ToArray()};
        var outroTrack=new Track{Id=901,Bpm=120,DurationMs=300000,GenreRaw="Techno"};var introTrack=new Track{Id=902,Bpm=120,DurationMs=300000,GenreRaw="Techno"};
        var outroStructure=new ElectronicStructure(120,0,[new(180000,100,false),new(236000,1,false)],.8);var introStructure=new ElectronicStructure(120,0,[new(120000,100,false),new(32000,2,false)],.8);
        var conservative=ElectronicTransitionPlanner.Plan(outroTrack,introTrack,arrangement,arrangement,outroStructure,introStructure,"genre");
        Check(conservative.IncomingMs==0&&conservative.StartMs>=225000&&conservative.EndMs>=298000,"Stronger interior drops never displace the actual track intro and final outro");
        Check(conservative.OverlapBars==16&&conservative.IncomingMs+(conservative.EndMs-conservative.StartMs)<=32000,"A short intro shortens the blend instead of seeking past it into a later drop");
        var shortOutro=new WaveformData{Columns=Enumerable.Range(0,30000).Select(i=>i>=28400?new WaveformColumn(.2f,.08f,.08f):new WaveformColumn(.8f,.8f,.6f)).ToArray()};var quietIntro=new WaveformData{Columns=Enumerable.Repeat(new WaveformColumn(.2f,.08f,.08f),30000).ToArray()};
        var tailOnly=ElectronicTransitionPlanner.Plan(outroTrack,introTrack,shortOutro,quietIntro,outroStructure,introStructure,"genre");Check(tailOnly.StartMs>=284000&&tailOnly.OverlapBars==8,"A short low-density outro does not pull a long blend back into the final drop");
        var fadingOutro=new WaveformData{Columns=Enumerable.Range(0,30000).Select(i=>{var gain=i<26800?1f:Math.Max(.06f,(30000-i)/3200f);return new WaveformColumn(.6f*gain,.2f*gain,.2f*gain);}).ToArray()};
        var fullBlend=ElectronicTransitionPlanner.Plan(outroTrack,introTrack,fadingOutro,quietIntro,outroStructure,introStructure,"genre");
        Check(fullBlend.OverlapBars==32,"A global outro volume fade does not collapse a 32-bar transition into four bars");
        WaveformData Pulses(double drift)=>new(){Columns=Enumerable.Range(0,24000).Select(i=>{var t=i*5.0;var phase=((t-123-drift*t/120000)%500+500)%500;return new WaveformColumn((float)Math.Exp(-Math.Pow(Math.Min(phase,500-phase)/8,2)),.05f,.05f);}).ToArray()};
        var steadyTiming=BeatDriftAnalyzer.Analyze(Pulses(0),120000,120,0,0,120000);var movingTiming=BeatDriftAnalyzer.Analyze(Pulses(200),120000,120,0,0,120000);
        Check(steadyTiming.HasEvidence&&steadyTiming.Stable&&Math.Abs(steadyTiming.OffsetMs)>80,"A constant off-grid offset is distinguished from tempo drift");
        Check(movingTiming.HasEvidence&&!movingTiming.Stable&&movingTiming.DriftMs>80,"A gradually drifting beat is detected across multiple timing windows");
        var late=ElectronicTransitionPlanner.Plan(a,b,sourceWave,sourceWave,structure,structure,"genre",210000);Check(late.StartMs>=210000,"Late activation only chooses a future transition and shortens the phrase length when necessary");
        var fastA=new Track{Id=3,Bpm=150,DurationMs=duration,GenreRaw="Hardstyle"};var fastB=new Track{Id=4,Bpm=150,DurationMs=duration,GenreRaw="Hardstyle"};
        var fastStructure=ElectronicPhraseAnalyzer.Analyze(sourceWave,duration,150,0);var fast=ElectronicTransitionPlanner.Plan(fastA,fastB,sourceWave,sourceWave,fastStructure,fastStructure,"genre");
        Check(fast.OverlapBars==16&&Math.Abs(fast.EndMs-fast.StartMs-25600)<1,"Hardstyle baseline uses a 64-beat overlap with a separate short bass trade; measured stems decide the final length");
        Check(ElectronicTransitionPlanner.OverlapBars(fastA,fastB,"smooth")==32,"A long blend remains explicitly selectable even for hard dance");
        var denseWave=new WaveformData{Columns=Enumerable.Repeat(new WaveformColumn(.5f,.6f,.2f),24000).ToArray()};var uncertain=ElectronicTransitionPlanner.Plan(a,b,denseWave,denseWave,steady,steady,"short");
        Check(uncertain.Warnings.Any(w=>w.Contains("Strukturwechsel"))&&uncertain.Warnings.Any(w=>w.Contains("Vocal")),"Unproven phrases and dense overlapping mids are warned about instead of claiming reliable vocal detection");
        var steadyA=SetPlanEntry.For(a);var steadyB=SetPlanEntry.For(b);ElectronicPhraseAnalyzer.PlanPair(a,b,steady,steady,steadyA,steadyB);
        Check(steadyA.AnalysisNote.Contains("Bitte prüfen"),"Missing structural evidence produces an explicit review warning");
        var energyTracks=Enumerable.Range(1,5).Select(n=>new Track{Id=100+n,Bpm=128,DurationMs=duration,GenreRaw="Techno",Rating=n}).ToArray();var energies=energyTracks.ToDictionary(t=>t.Id,_=>steady);
        var rising=ElectronicPhraseAnalyzer.Order(energyTracks,energies,new(EnergyFlow:SetEnergyFlow.Rising),default);
        Check(rising.Select(t=>t.Rating).SequenceEqual(new[]{1,2,3,4,5}),"Rising energy orders rated tracks from low to high without dropping tracks");
        var arc=ElectronicPhraseAnalyzer.Order(energyTracks,energies,new(EnergyFlow:SetEnergyFlow.Arc),default);
        Check(arc[2].Rating>=4&&arc[0].Rating<=2&&arc[^1].Rating<=3,"Build-and-release energy places the peak inside the set");
        var incompatible=new[]{new Track{Id=201,Bpm=128,DurationMs=duration,GenreRaw="Techno"},new Track{Id=202,Bpm=180,DurationMs=duration,GenreRaw="Hardstyle"}};
        var retained=ElectronicPhraseAnalyzer.Order(incompatible,incompatible.ToDictionary(t=>t.Id,_=>steady),new(),default);
        Check(retained.Count==2&&!ClubSetPlanner.Assess(retained[0],retained[1],new()).Allowed,"Incompatible selected tracks remain in the ordered set with a reviewable transition");
        var c=new Track{Id=3,Bpm=128,DurationMs=duration};
        var chain=new[]{new SetPlanEntry{TrackId=1,PlayMs=100000,BassTradeMs=110000,FadeOutMs=120000,MixInMs=0},new SetPlanEntry{TrackId=2,PlayMs=15000,BassTradeMs=20000,FadeOutMs=30000,MixInMs=0},new SetPlanEntry{TrackId=3,PlayMs=0,BassTradeMs=200000,FadeOutMs=duration,MixInMs=0}};
        var audit=SetTransitionAudit.Inspect(chain,new Dictionary<long,Track>{{1,a},{2,b},{3,c}});
        Check(audit.Transitions[0].Warnings.Any(w=>w.Contains("Drei Tracks")),"Adjacent transition audit catches unintended triple-deck overlaps");
        chain[1].PlayMs=50000;chain[1].BassTradeMs=60000;chain[1].FadeOutMs=70000;
        audit=SetTransitionAudit.Inspect(chain,new Dictionary<long,Track>{{1,a},{2,b},{3,c}});
        Check(!audit.Transitions.Any(t=>t.NeedsReview)&&audit.DurationSeconds>0,"A coherent sequence has a positive estimated duration and no technical warnings");
        var references=new[]{new SetReference("https://example.org/set-a","00:00 Alpha Artist - Deep Machine\n04:00 Beta Artist - Night Drive"),new SetReference("https://example.org/set-b","01:00 Alpha Artist - Deep Machine")};
        var matches=SetReferenceMatcher.Match([new(){Id=1,Artist="Alpha Artist",Title="Deep Machine"},new(){Id=2,Artist="Different",Title="Night Drive"}],references);
        Check(matches.Count==2&&matches.All(m=>m.TrackId==1),"Reference evidence requires both artist and title and retains multiple set sources");
        Check(SetReferenceMatcher.Evidence(2,matches).Contains("Keine belegte"),"Unmatched tracks are explicitly marked as unverified suggestions");
        var cache=Path.Combine(Path.GetTempPath(),"Cratebase-mix-cache-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(cache);var pin=new string('A',64);var fresh=new string('B',64);var old=new string('C',64);
        foreach(var name in new[]{pin,fresh,old,"not-a-mix"}){var file=Path.Combine(cache,name+".flac");File.WriteAllBytes(file,new byte[1000]);File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddHours(-1));}File.SetLastWriteTimeUtc(Path.Combine(cache,fresh+".flac"),DateTime.UtcNow);
        typeof(Cratebase.Server.RoomMixInfo).Assembly.GetType("Cratebase.Server.RoomMixRenderer")!.GetMethod("EvictOldMixes",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!.Invoke(null,[cache,new HashSet<string>{pin},2500L]);
        Check(!File.Exists(Path.Combine(cache,old+".flac"))&&new[]{pin,fresh,"not-a-mix"}.All(n=>File.Exists(Path.Combine(cache,n+".flac"))),"Long-running automix evicts old disposable renders while preserving pinned, fresh and unrelated files");
    }
    private static void Check(bool condition,string message){if(!condition)throw new Exception(message);Console.WriteLine("PASS: "+message);}
}
