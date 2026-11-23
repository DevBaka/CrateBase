using System.Text.RegularExpressions;
using Cratebase.Core.Models;

namespace Cratebase.Analysis;

public static class VideoTrackTitles
{
    public static string Clean(string text,IEnumerable<string>? remove=null)
    {
        var value=Regex.Replace(text,@"(?:https?://|www\.)\S+","",RegexOptions.IgnoreCase);
        value=Regex.Replace(value,@"\.(?:mp3|flac|wav|aiff?|m4a|ogg|opus|wma)\b","",RegexOptions.IgnoreCase);
        foreach(var term in remove??[])if(!string.IsNullOrWhiteSpace(term))value=value.Replace(term.Trim(),"",StringComparison.OrdinalIgnoreCase);
        value=Regex.Replace(value,@"\[\s*\]|\(\s*\)|\{\s*\}","");
        return Regex.Replace(value,@"\s+"," ").Trim(' ','-','_','|');
    }
    public static IReadOnlyList<SetVideoTrack> Parse(string chapters)
    {
        var rows=new List<SetVideoTrack>();
        foreach(var line in chapters.Split('\n'))
        {
            var match=Regex.Match(line.Trim(),@"^(?:(\d+):)?(\d{1,3}):(\d{2})\s+(.+)$");if(!match.Success)continue;
            if(!int.TryParse(match.Groups[2].Value,out var minutes)||!int.TryParse(match.Groups[3].Value,out var secs)||secs>59||!int.TryParse(match.Groups[1].Success?match.Groups[1].Value:"0",out var hours)||hours>10000||match.Groups[1].Success&&minutes>59)continue;
            var seconds=hours*3600L+minutes*60L+secs;
            var text=match.Groups[4].Value.Trim();var split=Regex.Split(text,@"\s+[–—-]\s+",RegexOptions.None,TimeSpan.FromSeconds(1));
            rows.Add(new(){Start=seconds,Artist=split.Length>1?split[0]:"",Title=split.Length>1?string.Join(" – ",split.Skip(1)):text,OriginalTitle=split.Length>1?string.Join(" – ",split.Skip(1)):text});
        }
        var sorted=rows.OrderBy(t=>t.Start).ToArray();for(var i=0;i<sorted.Length-1;i++)sorted[i].End=sorted[i+1].Start;return sorted;
    }
}
