namespace Cratebase.Analysis;

public sealed record VerifiedKickPlan(ElectronicMixPlan Plan,GuidedKickEvidence A,GuidedKickEvidence B,BeatPairFit Pair,double Tempo,double CorrectionMs,ElasticKickAlignment? TimingMap=null);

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
            var pair=GuidedKickGrid.Compare(ga,gb,plan.StartMs,plan.EndMs,plan.IncomingMs,tempo);
            if(!pair.Reliable){
                // Alternatives deserve the same measured (not merely nominal
                // BPM) correction as the initially highest-scoring window.
                // Every corrected attack is still independently audited after
                // rendering; this does not relax the published timing gate.
                if(!KickAlignmentProof.Measure(ga,gb,plan.StartMs,plan.EndMs,plan.IncomingMs,tempo).Supported||Math.Abs(pair.OffsetMs)>8||pair.DriftMs>40)continue;
                var lastKick=ga.TimesMs.Where(t=>t<plan.EndMs).DefaultIfEmpty(plan.StartMs).Max();var tailHasKicks=false;
                for(var at=lastKick+2*60000/bpmA;at+4*60000/bpmA<plan.EndMs;at+=240000/bpmA)
                    if(StemArrangementPlanner.HasKickBed(report.Windows[0],at,bpmA,4)){tailHasKicks=true;break;}
                var required=lastKick<plan.EndMs-2*60000/bpmA&&!tailHasKicks?plan.TradeMs+4*60000/bpmA:plan.EndMs-2*60000/bpmA;
                var refined=MeasuredKickRefinement.Create(ga,gb,plan.StartMs,plan.EndMs,plan.IncomingMs,tempo,requiredUntilMs:required);
                if(refined==null||refined.SourceEndMs>report.Windows[1].StartMs+report.Windows[1].Energy.Length*report.Windows[1].StepMs+1)continue;
                var refinedPlan=plan with{StartMs=refined.StartMs,IncomingMs=refined.IncomingMs};
                if(BassBridgeVerification.Confirmed(refinedPlan,gb,bpmA,refined.Tempo,refined.SourceAtTarget))
                    return new(refinedPlan,ga,gb,new(0,0,refined.Coverage,true,"bounded-measured-kick-refinement"),refined.Tempo,refined.IncomingMs-plan.IncomingMs,refined);
                continue;
            }
            var correction=pair.OffsetMs*tempo;var incoming=plan.IncomingMs+correction;
            var end=report.Windows[1].StartMs+report.Windows[1].Energy.Length*report.Windows[1].StepMs;
            if(incoming<0||incoming+length*tempo>end+1)continue;
            pair=GuidedKickGrid.Compare(ga,gb,plan.StartMs,plan.EndMs,incoming,tempo);
            var corrected=plan with{IncomingMs=incoming};
            var map=pair.Reliable?VerifiedPhaseRefinement.Create(ga,gb,corrected.StartMs,corrected.EndMs,corrected.IncomingMs,tempo):null;
            if(map!=null&&map.SourceEndMs>end+1)map=null;
            if(!KickAlignmentProof.Measure(ga,gb,corrected.StartMs,corrected.EndMs,corrected.IncomingMs,tempo,map).Aligned){
                var exact=MeasuredKickRefinement.Create(ga,gb,corrected.StartMs,corrected.EndMs,corrected.IncomingMs,tempo);
                if(exact==null||exact.SourceEndMs>end+1)continue;
                corrected=corrected with{StartMs=exact.StartMs,IncomingMs=exact.IncomingMs};map=exact;tempo=exact.Tempo;
                if(!KickAlignmentProof.Measure(ga,gb,corrected.StartMs,corrected.EndMs,corrected.IncomingMs,tempo,map).Aligned)continue;
            }
            if(pair.Reliable&&Math.Abs(pair.OffsetMs)<=8&&BassBridgeVerification.Confirmed(corrected,gb,bpmA,tempo,map==null?null:map.SourceAtTarget))return new(corrected,ga,gb,pair,map?.Tempo??tempo,correction,map);
        }
        return null;
    }
}
