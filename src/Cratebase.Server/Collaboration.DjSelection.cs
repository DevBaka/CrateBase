using System.Globalization;
using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private static double DjCost(Track a,Track b)
    {
        if(PlaybackIdentity.Same(a,b)||a.Bpm is not >40||b.Bpm is not >40||b.DurationMs<20000||b.Trash||b.MissingSinceUtc!=null)return double.PositiveInfinity;
        var ratio=a.Bpm.Value/b.Bpm.Value;if(ratio is <.94 or >1.06)return double.PositiveInfinity;
        var assessment=ClubSetPlanner.Assess(a,b,new(MaxBpmStep:50,AllowGenreChanges:true));
        return assessment.Cost+Math.Abs(ratio-1)*100;
    }
    private async Task<Track?> CompatibleSourceTrackAsync(Room room,CollabGrant target,RoomSource origin,CollabGrant from,TrackQuery request,CancellationToken ct)
    {
        if(room.Index<0||room.Index>=room.Queue.Count)return null;
        var a=await tracks.GetByIdAsync(room.Queue[room.Index].TrackId,ct);if(a?.Bpm is not >40)return null;
        var filters=(request.Filters??[]).Concat(new[]{new MetadataFilter("bpm",MetadataOperator.GreaterOrEqual,(a.Bpm.Value/1.06).ToString(CultureInfo.InvariantCulture)),new MetadataFilter("bpm",MetadataOperator.LessOrEqual,(a.Bpm.Value/.94).ToString(CultureInfo.InvariantCulture))}).ToArray();
        var excluded=room.Queue.Skip(Math.Max(0,room.Index)).Select(e=>e.TrackId).Concat(origin.Played).ToHashSet();
        var best=new List<(Track Track,double Cost)>();
        for(var offset=0;;offset+=500)
        {
            var page=await query.QueryAsync(request with{Filters=filters,Sort="bpm",Offset=offset,Limit=500},ct);
            foreach(var candidate in page)
            {
                if(excluded.Contains(candidate.Id)||!room.Preferences.Matches(candidate))continue;
                var cost=DjCost(a,candidate);if(double.IsFinite(cost))best.Add((candidate,cost));
            }
            best=best.OrderBy(e=>e.Cost).ThenBy(e=>e.Track.Id).Take(128).ToList();
            if(page.Count<500)break;
        }
        var localRoots=(await roots.GetAllAsync(ct)).ToDictionary(r=>r.Id);
        foreach(var pick in best)
        {
            if(!localRoots.TryGetValue(pick.Track.LibraryRootId,out var root)||!File.Exists(LibraryServer.ContainedPath(root.Path,pick.Track.RelativePath)))continue;
            await PrepareWebRoomTrackAsync(from,target,pick.Track.Id,ct);origin.Played.Add(pick.Track.Id);return pick.Track;
        }
        return null;
    }
    private async Task OrderDjQueueAsync(Room room,Track a,CollabGrant grant,PlaylistNode[] scope,CancellationToken ct)
    {
        if(room.Mode!="dj"||room.Index+2>=room.Queue.Count)return;
        var ranked=new List<(int Index,double Cost)>();
        for(var i=room.Index+1;i<room.Queue.Count;i++)
        {
            try{ranked.Add((i,DjCost(a,await ListeningTrack(room.Queue[i].TrackId,grant,scope,ct))));}catch(KeyNotFoundException){}
        }
        var chosen=ranked.Where(p=>double.IsFinite(p.Cost)).OrderBy(p=>p.Cost).ThenBy(p=>p.Index).FirstOrDefault((-1,0));
        if(chosen.Index>room.Index+1){var entry=room.Queue[chosen.Index];room.Queue.RemoveAt(chosen.Index);room.Queue.Insert(room.Index+1,entry);room.Revision++;}
    }
}
