using Cratebase.Analysis;
namespace Cratebase.Server;

/// <summary>Schedules a suffix of already verified audio. Never changes the render,
/// its bass trade, beat alignment or fade-out to make a missed deadline fit.</summary>
internal static class PreparedMixScheduling
{
    internal static RoomMixInfo? LaterPhrase(RoomMixInfo plan,double position)
    {
        if(plan.RequiresReview||!plan.BeatSyncVerified||plan.ContinuityFallback||
           !double.IsFinite(position)||!double.IsFinite(plan.BpmA)||!double.IsFinite(plan.Tempo)||plan.Tempo<=0||plan.BpmA is <40 or >300)return null;
        var m=plan.Markers;var bar=240000/plan.BpmA;
        if(position<m.StartMs-3000||position>=m.TradeMs)return null;
        var anchors=plan.TimingAnchors;
        double SourceAt(double target)=>m.IncomingMs+(anchors is {Length:>=24}
            ?ElasticKickAlignment.Interpolate(anchors,target-m.StartMs):(target-m.StartMs)*plan.Tempo);
        StemSection? Section(StemSection[]? sections,double from,double to)=>sections?.FirstOrDefault(s=>
            s.Source=="stems"&&s.Confidence>=.6&&s.StartMs<=from+1&&s.EndMs>=to&&
            !s.Label.Contains("Break",StringComparison.OrdinalIgnoreCase));
        for(var phrase=1;phrase<=32;phrase++)
        {
            var offset=phrase*16*bar;
            if(anchors is {Length:>=24}){
                var kick=anchors.MinBy(a=>Math.Abs(a.TargetMs-offset))!;
                if(Math.Abs(kick.TargetMs-offset)>bar/40)continue;
                offset=kick.TargetMs;
            }
            var start=m.StartMs+offset;
            if(start<position+3000)continue;
            // Retain a meaningful intro/outro overlap and time on both sides of the trade.
            if(m.EndMs-start<16*bar||m.TradeMs-start<4*bar||m.EndMs-m.TradeMs<4*bar)return null;
            var incoming=SourceAt(start);var a=Section(plan.SectionsA,start,start+bar);
            var b=Section(plan.SectionsB,incoming,SourceAt(start+bar));
            if(a==null||b==null||a.VocalRatio>.15&&b.VocalRatio>.15)continue;
            TempoAnchor[]? suffix=null;
            if(anchors is {Length:>=24}){
                var delta=incoming-m.IncomingMs;var length=m.EndMs-start;
                suffix=anchors.Where(p=>p.TargetMs>offset&&p.TargetMs<offset+length)
                    .Select(p=>new TempoAnchor(p.SourceMs-delta,p.TargetMs-offset))
                    .Prepend(new(0,0)).Append(new(SourceAt(m.EndMs)-incoming,length)).ToArray();
                if(suffix.Length<24)return null; // never silently discard the elastic source clock
            }
            return plan with{Markers=m with{StartMs=start,IncomingMs=incoming},TimingAnchors=suffix,
                OverlapBars=(int)Math.Round((m.EndMs-start)/bar),
                Note=plan.Note+" · Spät fertig: geprüften Mix an späterer 16-Takt-Phrase eingeplant."};
        }
        return null;
    }
}
