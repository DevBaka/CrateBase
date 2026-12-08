using System.Text.Json;
using Cratebase.Analysis;
using Cratebase.Server;
internal static class PreparedMixSchedulingChecks
{
    public static void Run(string? realPlan=null)
    {
        var anchors=Enumerable.Range(0,193).Select(n=>new TempoAnchor(n*500+2*Math.Sin(n*.1),n*500)).ToArray();
        StemSection[] rhythm=[new(0,500000,"Rhythmus",0,.8)];
        var plan=new RoomMixInfo("unchanged-audio",2,new(100000,164000,196000,500),1,"genre","Verified",1,
            BpmA:120,BpmB:120,OverlapBars:48,BeatSyncVerified:true,SectionsA:rhythm,SectionsB:rhythm,TimingAnchors:anchors);
        var recovered=PreparedMixScheduling.LaterPhrase(plan,102000)??throw new Exception("A slightly late verified mix was stranded");
        Check(recovered.Markers.StartMs==132000&&recovered.OverlapBars==32,"Late mix joins the next 16-bar phrase with 32 bars of overlap, not a short fallback");
        Check(recovered.Key==plan.Key&&recovered.Markers.TradeMs==plan.Markers.TradeMs&&recovered.Markers.EndMs==plan.Markers.EndMs,"Scheduling retains the exact rendered audio, bass trade and fade-out");
        CheckClock(plan,recovered);
        Check(PreparedMixScheduling.LaterPhrase(plan with{RequiresReview=true},102000)==null&&PreparedMixScheduling.LaterPhrase(plan with{BeatSyncVerified=false},102000)==null,"Rejected or unverified audio never gains automatic approval through scheduling");
        Check(PreparedMixScheduling.LaterPhrase(plan,164000)==null&&PreparedMixScheduling.LaterPhrase(plan,163000)==null,"A missed bass trade or insufficient remaining overlap is not started late");
        Check(PreparedMixScheduling.LaterPhrase(plan with{SectionsA=[new(0,500000,"Break",0,.8)]},102000)==null,"Recovery does not start the mix in a measured break");
        StemSection[] vocals=[new(0,500000,"Vocal-Phrase",1,.8)];
        Check(PreparedMixScheduling.LaterPhrase(plan with{SectionsA=vocals,SectionsB=vocals},102000)==null,"Recovery does not introduce two vocal phrases together");
        if(realPlan!=null){var actual=JsonSerializer.Deserialize<RoomMixInfo>(File.ReadAllText(realPlan))!;var later=PreparedMixScheduling.LaterPhrase(actual,actual.Markers.StartMs+2000)??throw new Exception("Actual missed Dark-Techno mix cannot be recovered");CheckClock(actual,later);Check(later.OverlapBars>=16,"Actual missed Dark-Techno pair retains a long verified overlap at a later phrase");Console.WriteLine($"REAL RECOVERY: {later.OverlapBars} bars; start {later.Markers.StartMs:0}, trade {later.Markers.TradeMs:0}, end {later.Markers.EndMs:0} ms");}
    }
    private static void CheckClock(RoomMixInfo original,RoomMixInfo later)
    {
        double At(RoomMixInfo p,double absolute)=>p.Markers.IncomingMs+(p.TimingAnchors is {Length:>=24} map?ElasticKickAlignment.Interpolate(map,absolute-p.Markers.StartMs):(absolute-p.Markers.StartMs)*p.Tempo);
        for(var t=later.Markers.StartMs;t<=later.Markers.EndMs;t+=53)if(Math.Abs(At(original,t)-At(later,t))>.00001)throw new Exception("Recovery changed the beat/source-position mapping");
        Check(true,"Every tested source position remains identical after rebasing the elastic beat clock");
    }
    private static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS: "+text);}
}
