using System.Globalization;
namespace Cratebase.Analysis;
/// <summary>One shared crossover/envelope implementation for the studio and offline audition.</summary>
public static class BassTradeDsp
{
    private static string N(double n)=>n.ToString("0.########",CultureInfo.InvariantCulture);
    // Include kick body / upper bass. A 180-Hz crossover left much of a
    // distorted techno kick in the uncut branch of both decks.
    public static string Split(string input,string low,string high)=>$"[{input}]acrossover=split=300:order=12th:precision=double[{low}][{high}];";
    public static double HandoffSeconds(double bpm,bool smooth=false)
    {
        if(!double.IsFinite(bpm)||bpm<=0)throw new ArgumentOutOfRangeException(nameof(bpm));
        return 60/bpm*(smooth?4:1);
    }
    public static string Blend(string al,string ah,string bl,string bh,double duration,double trade,double bassFade,string output,double? outgoingRelease=null,IReadOnlyList<BassBridge>? bridges=null)
    {
        var fade=Math.Clamp(bassFade,.005,Math.Max(.005,duration));var start=Math.Max(0,trade-fade);
        var outStart=Math.Clamp(outgoingRelease??trade,trade,Math.Max(trade,duration-.02));var outLength=Math.Max(.02,duration-outStart);
        if(bridges is {Count:>0}){
            var gain=$"clip((t-{N(start)})/{N(fade)},0,1)";
            foreach(var bridge in bridges){
                var from=bridge.StartMs/1000;var to=bridge.EndMs/1000;
                if(!double.IsFinite(from)||!double.IsFinite(to)||from<0||to<=from||to>trade+.001)throw new ArgumentException("Ungültige temporäre Bassübergabe.");
                var ramp=Math.Min(fade,(to-from)/2);var begin=Math.Max(0,from-ramp);
                var support=$"min(clip((t-{N(begin)})/{N(Math.Max(.001,from-begin))},0,1),clip(({N(to)}-t)/{N(ramp)},0,1))";
                gain=$"max({gain},{support})";
            }
            // Both low-band gains remain complementary at every point. The
            // outgoing vocal/high-band envelope is independent of these fills.
            return $"[{al}]asetnsamples=n=64:p=0,volume='1-({gain})':eval=frame[{output}al];[{ah}]afade=t=out:st={N(outStart)}:d={N(outLength)}[{output}ah];"+
                $"[{bl}]asetnsamples=n=64:p=0,volume='{gain}':eval=frame[{output}bl];[{bh}]afade=t=in:st=0:d={N(Math.Min(.08,duration/8))}[{output}bh];"+
                $"[{output}al][{output}ah][{output}bl][{output}bh]amix=inputs=4:normalize=0:duration=shortest[{output}];";
        }
        return $"[{al}]afade=t=out:st={N(start)}:d={N(fade)}[{output}al];[{ah}]afade=t=out:st={N(outStart)}:d={N(outLength)}[{output}ah];"+
            $"[{bl}]afade=t=in:st={N(start)}:d={N(fade)}[{output}bl];[{bh}]afade=t=in:st=0:d={N(Math.Min(.08,duration/8))}[{output}bh];"+
            $"[{output}al][{output}ah][{output}bl][{output}bh]amix=inputs=4:normalize=0:duration=shortest[{output}];";
    }
}

