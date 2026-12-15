namespace Cratebase.Core.Models;

/// <summary>Recording identity and musical continuity, independent of file IDs.</summary>
public static class RadioSelectionPolicy
{
    public static bool RecentlyPlayed(IEnumerable<Track> recent,Track candidate,int limit=100)
        =>recent.TakeLast(Math.Max(1,limit)).Any(t=>PlaybackIdentity.Same(t,candidate));

    public static int GenrePriority(Track current,Track candidate)
    {
        var a=ClubSetPlanner.GenreFamily(current);var b=ClubSetPlanner.GenreFamily(candidate);
        if(a.Length==0||b.Length==0)return 1;
        return a==b?0:2;
    }
}
