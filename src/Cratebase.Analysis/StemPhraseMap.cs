namespace Cratebase.Analysis;

public sealed record StemPhrasePoint(double TimeMs,double Strength,bool TonalExit,bool TonalEntry,bool KickReturn);
/// <summary>Local structural evidence from stem balance; uniform mastering fades are not phrase changes.</summary>
public static class StemPhraseMap
{
    public static StemPhrasePoint[] Analyze(StemEnergyWindow window,double bpm,double grid)
    {
        if(bpm is <40 or >300||window.Energy.Length<8)return [];
        var beat=60000/bpm;var bar=beat*4;var end=window.StartMs+window.Energy.Length*window.StepMs;
        double[] Mean(double from,double to)
        {
            var lo=Math.Max(0,(int)Math.Floor((from-window.StartMs)/window.StepMs));var hi=Math.Min(window.Energy.Length,(int)Math.Ceiling((to-window.StartMs)/window.StepMs));var result=new double[4];
            if(hi<=lo)return result;for(var i=lo;i<hi;i++)for(var k=0;k<4;k++)result[k]+=window.Energy[i][k]*window.Energy[i][k]/(hi-lo);return result;
        }
        var returns=StemArrangementPlanner.KickReturns(window,bpm,grid);var points=new List<StemPhrasePoint>();
        for(var at=grid+Math.Ceiling((window.StartMs+bar*2-grid)/beat)*beat;at+bar*2<=end;at+=beat)
        {
            var before=Mean(at-2*bar,at);var after=Mean(at,at+2*bar);
            var sb=Math.Max(1e-8,before.Sum());var sa=Math.Max(1e-8,after.Sum());
            var balance=Enumerable.Range(0,4).Sum(i=>Math.Abs(before[i]/sb-after[i]/sa));
            var tonalBefore=(before[2]+before[3])/sb;var tonalAfter=(after[2]+after[3])/sa;
            var exit=tonalBefore-tonalAfter>.12&&before[2]+before[3]>(after[2]+after[3])*1.5;
            var entry=tonalAfter-tonalBefore>.12&&after[2]+after[3]>(before[2]+before[3])*1.5;
            var kick=returns.Any(t=>Math.Abs(t-at)<beat*.2);
            var strength=balance+(exit||entry?.5:0)+(kick?.6:0);
            if(strength>=.3)points.Add(new(at,strength,exit,entry,kick));
        }
        // Stronger local candidates suppress the broad shoulders of one change.
        var selected=new List<StemPhrasePoint>();
        foreach(var point in points.OrderByDescending(p=>p.Strength))if(selected.All(p=>Math.Abs(p.TimeMs-point.TimeMs)>=bar*2))selected.Add(point);
        foreach(var time in returns)if(selected.All(p=>Math.Abs(p.TimeMs-time)>beat*.2))selected.Add(new(time,.6,false,false,true));
        return selected.OrderBy(p=>p.TimeMs).ToArray();
    }
    public static (double Epoch,double Confidence) PhraseEpoch(IReadOnlyList<StemPhrasePoint> points,double bpm,double grid)
    {
        var bar=240000/bpm;var span=bar*8;var candidates=new double[8];
        foreach(var point in points)
        {
            var nearest=(int)Math.Round((point.TimeMs-grid)/bar);if(Math.Abs(grid+nearest*bar-point.TimeMs)>bar/8)continue;
            candidates[(nearest%8+8)%8]+=Math.Min(2,point.Strength);
        }
        var best=Array.IndexOf(candidates,candidates.Max());var sum=candidates.Sum();
        var confidence=sum>0?candidates[best]/sum:0;
        return (((grid+best*bar)%span+span)%span,confidence);
    }
}
