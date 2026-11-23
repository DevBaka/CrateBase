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
    }
    private static void Check(bool condition,string message){if(!condition)throw new Exception(message);Console.WriteLine("PASS: "+message);}
}
