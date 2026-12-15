using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private static bool RecentlyAudible(Room room,Track candidate,RoomSource? source)
        =>room.Mode is "dj" or "shuffle"&&RadioSelectionPolicy.RecentlyPlayed(room.RecentAudible,candidate,source?.RecentLimit??100);

    private static void RememberAudible(Room room,Track track)
    {
        room.RecentAudible.RemoveAll(t=>PlaybackIdentity.Same(t,track));
        room.RecentAudible.Add(new(){Id=track.Id,LibraryRootId=track.LibraryRootId,RelativePath=track.RelativePath,
            ContentHash=track.ContentHash,Artist=track.Artist,Title=track.Title,DurationMs=track.DurationMs});
        if(room.RecentAudible.Count>100)room.RecentAudible.RemoveRange(0,room.RecentAudible.Count-100);
    }
}
