namespace Cratebase.Analysis;

public sealed record StemSection(double StartMs,double EndMs,string Label,double? VocalRatio,double Confidence,string Source="stems");
/// <summary>Measured local stem sections, never guessed verse/chorus labels. Gaps outside the window remain unknown.</summary>
public static class StemSectionMap
{
    public static StemSection[] Analyze(StemEnergyWindow window,double bpm,double grid,double trackDuration)
    {
        if(bpm is <40 or >300||!double.IsFinite(bpm)||window.Energy.Length<8||window.StepMs<=0)return [];
        var bar=240000/bpm;var end=Math.Min(trackDuration,window.StartMs+window.Energy.Length*window.StepMs);
        var drumReference=Math.Max(1e-8,window.Energy.Select(e=>e[0]*e[0]).Order().ElementAt((int)((window.Energy.Length-1)*.7)));
        var breakEdges=new List<double>();int? quietStart=null;
        for(var i=0;i<=window.Energy.Length;i++){
            if(i<window.Energy.Length&&window.Energy[i][0]*window.Energy[i][0]<drumReference*.08){quietStart??=i;continue;}
            if(quietStart is {} first&&(i-first)*window.StepMs>=bar*.5){breakEdges.Add(window.StartMs+first*window.StepMs);breakEdges.Add(Math.Min(end,window.StartMs+i*window.StepMs));}quietStart=null;
        }
        if(end<=window.StartMs)return [];
        var vocalEdges=window.Regions().SelectMany(v=>new[]{v.StartMs,v.EndMs}).ToArray();
        var measuredEdges=breakEdges.Concat(vocalEdges).Distinct().ToArray();
        var boundaries=StemPhraseMap.Analyze(window,bpm,grid).Select(p=>p.TimeMs).Where(t=>measuredEdges.All(e=>Math.Abs(t-e)>window.StepMs*2)).Concat(measuredEdges).Where(t=>t>window.StartMs&&t<end).Prepend(window.StartMs).Append(end).Distinct().Order().ToArray();
        var result=new List<StemSection>();
        for(var n=0;n+1<boundaries.Length;n++){
            var from=boundaries[n];var to=boundaries[n+1];var lo=Math.Max(0,(int)Math.Floor((from-window.StartMs)/window.StepMs));var hi=Math.Min(window.Energy.Length,(int)Math.Ceiling((to-window.StartMs)/window.StepMs));if(hi<=lo)continue;
            double drums=0,tonal=0,rhythm=0;var vocals=0;
            for(var i=lo;i<hi;i++){var e=window.Energy[i];drums+=e[0]*e[0];rhythm+=e[0]*e[0]+e[1]*e[1];tonal+=e[2]*e[2]+e[3]*e[3];if(window.VocalAt(window.StartMs+(i+.5)*window.StepMs))vocals++;}
            var ratio=vocals/(double)(hi-lo);var quietDrums=drums/(hi-lo)<drumReference*.08;
            var label=quietDrums?(ratio>.15?"Break · Vocals":"Break"):ratio>.15?"Vocal-Phrase":tonal<rhythm*.18?(to<=trackDuration*.3?"Intro · Rhythmus":from>=trackDuration*.6?"Outro · Rhythmus":"Rhythmus"):"Instrumental";
            var confidence=quietDrums?.8:ratio>.15?.7:.65;
            if(result.Count>0&&result[^1].Label==label&&Math.Abs(result[^1].EndMs-from)<1){var old=result[^1];result[^1]=old with{EndMs=to,VocalRatio=((old.VocalRatio??0)*(old.EndMs-old.StartMs)+ratio*(to-from))/(to-old.StartMs)};}
            else result.Add(new(from,to,label,ratio,confidence));
        }
        return result.ToArray();
    }
}
