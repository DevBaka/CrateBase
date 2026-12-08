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
    public static string Blend(string al,string ah,string bl,string bh,double duration,double trade,double bassFade,string output)
    {
        var fade=Math.Clamp(bassFade,.005,Math.Max(.005,duration));var start=Math.Max(0,trade-fade);
        var outStart=Math.Clamp(trade,0,Math.Max(0,duration-.02));var outLength=Math.Max(.02,duration-outStart);
        return $"[{al}]afade=t=out:st={N(start)}:d={N(fade)}[{output}al];[{ah}]afade=t=out:st={N(outStart)}:d={N(outLength)}[{output}ah];"+
            $"[{bl}]afade=t=in:st={N(start)}:d={N(fade)}[{output}bl];[{bh}]afade=t=in:st=0:d={N(Math.Min(.08,duration/8))}[{output}bh];"+
            $"[{output}al][{output}ah][{output}bl][{output}bh]amix=inputs=4:normalize=0:duration=shortest[{output}];";
    }
}

