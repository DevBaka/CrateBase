using System.Text;
using System.Text.RegularExpressions;
using Cratebase.Core.Models;

namespace Cratebase.Analysis;

public sealed record SetReferenceMatch(long TrackId,string Url,int Line,string Text);
public static class SetReferenceMatcher
{
    private static string Normalize(string text)=>" "+Regex.Replace(text.Normalize(NormalizationForm.FormD).ToLowerInvariant(),@"[^\p{L}\p{N}]+"," ").Trim()+" ";
    public static IReadOnlyList<SetReferenceMatch> Match(IReadOnlyList<Track> tracks,IReadOnlyList<SetReference> references)
    {
        var lines=references.SelectMany(r=>r.Tracklist.Split('\n').Select((text,index)=>(r.Url,Line:index+1,Text:text,Normalized:Normalize(text)))).ToArray();
        var matches=new List<SetReferenceMatch>();
        foreach(var track in tracks)
        {
            var title=Normalize(track.Title??"");var artist=Normalize(track.Artist??"");
            if(title.Trim().Length<4||artist.Trim().Length<2)continue;
            foreach(var line in lines)
                if(line.Normalized.Contains(title,StringComparison.Ordinal)&&line.Normalized.Contains(artist,StringComparison.Ordinal))
                    matches.Add(new(track.Id,line.Url,line.Line,line.Text.Length>250?line.Text[..250]:line.Text));
        }
        return matches;
    }
    public static string Evidence(long id,IReadOnlyList<SetReferenceMatch> matches)
    {
        var found=matches.Where(m=>m.TrackId==id).ToArray();
        return found.Length==0?"Keine belegte Referenz-Trackliste; Metadatenvorschlag":string.Join(" · ",found.Select(m=>$"Referenz: {m.Url} (Zeile {m.Line})").Distinct());
    }
}
