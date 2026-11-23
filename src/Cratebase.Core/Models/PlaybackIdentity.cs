using System.Text;
using System.Text.RegularExpressions;
namespace Cratebase.Core.Models;
/// <summary>Conservative adjacent-playback identity, not a destructive duplicate detector.</summary>
public static partial class PlaybackIdentity
{
    public static bool Same(Track? a,Track? b)
    {
        if(a==null||b==null)return false;
        if(a.Id>0&&a.Id==b.Id)return true;
        if(!string.IsNullOrWhiteSpace(a.ContentHash)&&string.Equals(a.ContentHash,b.ContentHash,StringComparison.OrdinalIgnoreCase))return true;
        if(a.LibraryRootId==b.LibraryRootId&&!string.IsNullOrWhiteSpace(a.RelativePath)&&string.Equals(a.RelativePath.Replace('\\','/'),b.RelativePath.Replace('\\','/'),StringComparison.OrdinalIgnoreCase))return true;
        var artist=Normalize(a.Artist);var title=Normalize(a.Title);
        return artist.Length>0&&artist is not("unbekannt" or "unknown" or "unknown artist")&&title.Length>0&&artist==Normalize(b.Artist)&&title==Normalize(b.Title)
            &&a.DurationMs>0&&b.DurationMs>0&&Math.Abs((long)a.DurationMs-b.DurationMs)<=2000;
    }
    private static string Normalize(string? text)=>Spaces().Replace(Extension().Replace((text??"").Normalize(NormalizationForm.FormKC).Trim(),"")," ").ToLowerInvariant();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"\.(mp3|flac|wav|aiff?|m4a|aac|ogg|opus)$",RegexOptions.IgnoreCase)] private static partial Regex Extension();
}
