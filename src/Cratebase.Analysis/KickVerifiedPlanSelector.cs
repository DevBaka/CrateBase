namespace Cratebase.Analysis;

public sealed record VerifiedKickPlan(ElectronicMixPlan Plan,GuidedKickEvidence A,GuidedKickEvidence B,BeatPairFit Pair,double Tempo,double CorrectionMs);

/// <summary>Try another structurally valid window before discarding the pair.
/// A longer musical proposal must not displace a shorter, actually verified one.</summary>
public static class KickVerifiedPlanSelector
{
    public static VerifiedKickPlan? Choose(IReadOnlyList<StemArrangementCandidate> candidates,StemVocalReport report,TrackRhythm rhythmA,TrackRhythm rhythmB,double bpmA,double bpmB,CancellationToken ct)
    {
        var distinct=candidates.Where(c=>c.Safe).GroupBy(c=>(c.Plan.OverlapBars,Beat:Math.Round(c.Plan.StartMs/(60000/bpmA)))).Select(g=>g.MaxBy(c=>c.Score)!);
        var bounded=distinct.GroupBy(c=>c.Plan.OverlapBars).SelectMany(g=>g.OrderByDescending(c=>c.Score).Take(8)).OrderByDescending(c=>c.Score).Take(48);
        foreach(var candidate in bounded)
        {
            ct.ThrowIfCancellationRequested();var plan=candidate.Plan;var length=plan.EndMs-plan.StartMs;
            var ga=GuidedKickGrid.Evidence(report.Windows[0],rhythmA,bpmA,plan.StartMs,plan.EndMs);
            var gb=GuidedKickGrid.Evidence(report.Windows[1],rhythmB,bpmB,plan.IncomingMs,plan.IncomingMs+length*bpmA/bpmB);
            if(ga?.Grid.Reliable!=true||gb?.Grid.Reliable!=true)continue;
            var tempo=ga.Grid.Bpm/gb.Grid.Bpm;if(tempo is <.94 or >1.06)continue;
            gb=GuidedKickGrid.Evidence(report.Windows[1],rhythmB,gb.Grid.Bpm,plan.IncomingMs,plan.IncomingMs+length*tempo);
            if(gb?.Grid.Reliable!=true)continue;tempo=ga.Grid.Bpm/gb.Grid.Bpm;if(tempo is <.94 or >1.06)continue;
            var pair=GuidedKickGrid.Compare(ga,gb,plan.StartMs,plan.EndMs,plan.IncomingMs,tempo);if(!pair.Reliable)continue;
            var correction=pair.OffsetMs*tempo;var incoming=plan.IncomingMs+correction;
            var end=report.Windows[1].StartMs+report.Windows[1].Energy.Length*report.Windows[1].StepMs;
            if(incoming<0||incoming+length*tempo>end+1)continue;
            pair=GuidedKickGrid.Compare(ga,gb,plan.StartMs,plan.EndMs,incoming,tempo);
            if(pair.Reliable&&Math.Abs(pair.OffsetMs)<=8)return new(plan with{IncomingMs=incoming},ga,gb,pair,tempo,correction);
        }
        return null;
    }
}
