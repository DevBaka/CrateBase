using Cratebase.Core.Models;
namespace Cratebase.Analysis;
/// <summary>Full-track recurrent acoustic sections. Functional labels are estimates; vocal evidence is supplied separately by stems.</summary>
public static class SongStructureMap
{
    public static StemSection[] Analyze(WaveformData wave,ElectronicStructure rhythm)
    {
        var duration=wave.DurationMs;var columns=wave.Columns;if(duration<=0||columns.Count<64||rhythm.Bpm is <40 or >300)return [];
        var bar=240000/rhythm.Bpm;var reference=Math.Max(.001,columns.Select(c=>Math.Max(c.Low,Math.Max(c.Mid,c.High))).Order().ElementAt((int)((columns.Count-1)*.8)));
        double[] Feature(double from,double to){var first=Math.Clamp((int)(from/duration*columns.Count),0,columns.Count-1);var last=Math.Clamp((int)Math.Ceiling(to/duration*columns.Count),first+1,columns.Count);double low=0,mid=0,high=0,flux=0;for(var i=first;i<last;i++){var c=columns[i];low+=c.Low;mid+=c.Mid;high+=c.High;if(i>first)flux+=Math.Max(0,c.Low-columns[i-1].Low);}var n=last-first;return [low/n/reference,mid/n/reference,high/n/reference,flux/n/reference];}
        var candidates=new List<double>{0,duration};candidates.AddRange(rhythm.Phrases.Where(p=>p.AudioEvidence&&p.Strength>=.25).Select(p=>(double)p.PositionMs));
        for(var at=Math.Max(bar*4,rhythm.GridMs);at+bar*4<duration;at+=bar){var a=Feature(at-bar*4,at);var b=Feature(at,at+bar*4);var difference=Enumerable.Range(0,3).Sum(i=>Math.Abs(a[i]-b[i]));if(difference>.45)candidates.Add(at);}
        var selected=new List<double>{0};foreach(var at in candidates.Where(t=>t>bar*2&&t<duration-bar*2).Distinct().Order())if(at-selected[^1]>=bar*4)selected.Add(at);selected.Add(duration);
        var features=selected.Zip(selected.Skip(1),(a,b)=>Feature(a,b)).ToArray();var energy=features.Select(f=>f.Take(3).Max()).ToArray();var result=new List<StemSection>();var groups=new List<double[]>();
        double Distance(double[] a,double[] b){var sa=Math.Max(.001,a.Take(3).Sum());var sb=Math.Max(.001,b.Take(3).Sum());return Enumerable.Range(0,3).Sum(i=>Math.Abs(a[i]/sa-b[i]/sb))+Math.Abs(a[3]-b[3]);}
        for(var i=0;i<features.Length;i++){
            var from=selected[i];var to=selected[i+1];var f=features[i];string label;double confidence;
            if(energy[i]<.04){label="Stille";confidence=.8;}
            else if(f[0]<.16&&i>0&&i+1<features.Length){label="Break (geschätzt)";confidence=.6;}
            else if(i==0){label="Intro (geschätzt)";confidence=.55;}
            else if(i==features.Length-1&&energy[i]<=energy.Max()*.8){label="Outro (geschätzt)";confidence=.55;}
            else{
                var before=Feature(from,Math.Min(to,from+2*bar));var after=Feature(Math.Max(from,to-2*bar),to);
                var rise=after.Take(3).Sum()>before.Take(3).Sum()*1.7;
                var repeated=Enumerable.Range(0,features.Length).Any(j=>j!=i&&Math.Abs(selected[j]-from)>=8*bar&&Distance(f,features[j])<.15&&Math.Abs(energy[i]-energy[j])<.25);
                if(rise){label="Aufbau (geschätzt)";confidence=.55;}
                else if(repeated&&energy[i]>=energy.Max()*.7){var group=groups.FindIndex(g=>Distance(g,f)<.15);if(group<0){group=groups.Count;groups.Add(f);}label="Hauptteil / Drop "+(char)('A'+Math.Min(25,group))+" (geschätzt)";confidence=.55;}
                else{label="Zwischenteil (geschätzt)";confidence=.4;}
            }
            if(result.Count>0&&result[^1].Label==label)result[^1]=result[^1] with{EndMs=to};else result.Add(new(from,to,label,null,confidence,"acoustic-recurrence"));
        }
        return result.ToArray();
    }
    public static StemSection[] Overlay(StemSection[] coarse,StemSection[] measured)
    {
        if(measured.Length==0)return coarse;var from=measured.Min(s=>s.StartMs);var to=measured.Max(s=>s.EndMs);var pieces=new List<StemSection>();
        foreach(var section in coarse){if(section.StartMs<from)pieces.Add(section with{EndMs=Math.Min(from,section.EndMs)});if(section.EndMs>to)pieces.Add(section with{StartMs=Math.Max(to,section.StartMs)});}
        return pieces.Where(s=>s.EndMs>s.StartMs).Concat(measured).OrderBy(s=>s.StartMs).ToArray();
    }
}
