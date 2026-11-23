namespace Cratebase.Core.Models;
public sealed record ShufflePreferences(string Include="",string Exclude="",bool ClubOnly=false,bool ExcludeTrash=true)
{
    public void Validate(){if(Include is null||Exclude is null||Include.Length>512||Exclude.Length>512)throw new ArgumentException("Shuffle-Wünsche dürfen jeweils höchstens 512 Zeichen enthalten.");}
    public bool Matches(Track track)
    {
        if(track.MissingSinceUtc!=null||track.DurationMs<=0||ExcludeTrash&&track.Trash||ClubOnly&&!track.ClubReady)return false;
        var text=string.Join(" ",track.Title,track.Artist,track.GenreRaw,track.SubGenre,track.Comment,track.Comment2,track.RelativePath);
        var include=Terms(Include);return (include.Length==0||include.Any(t=>text.Contains(t,StringComparison.OrdinalIgnoreCase)))&&!Terms(Exclude).Any(t=>text.Contains(t,StringComparison.OrdinalIgnoreCase));
    }
    private static string[] Terms(string text)=>text.Split([',',';','\n'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
}
public sealed record ListeningEntry(Guid OccurrenceId,long TrackId,string Artist,string Title,DateTime StartedUtc);
public sealed record ListeningSession(Guid Id,string Name,string Source,long? RoomRoot,DateTime StartedUtc,int Count=0);
public sealed record ListeningSessionData(ListeningSession Session,List<ListeningEntry> Entries);
