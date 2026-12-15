using System.Globalization;
using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private static double DjCost(Track a,Track b,Room? room=null)
    {
        if(PlaybackIdentity.Same(a,b)||a.Bpm is not(>=40 and <=300)||b.Bpm is not(>=40 and <=300)||b.DurationMs<20000||b.Trash||b.MissingSinceUtc!=null&&room?.Source?.NativeSource==null)return double.PositiveInfinity;
        var ratio=a.Bpm.Value/b.Bpm.Value;if(ratio is <.94 or >1.06)return double.PositiveInfinity;
        var assessment=ClubSetPlanner.Assess(a,b,new(MaxBpmStep:50,AllowGenreChanges:true));
        var progress=room==null?0:((DateTime.UtcNow-room.Started).TotalMinutes%room.DjSettings.CycleMinutes)/room.DjSettings.CycleMinutes;
        return assessment.Cost+Math.Abs(ratio-1)*100+(room==null?0:ClubSetPlanner.EnergyCost(b,progress,room.DjSettings.EnergyFlow));
    }
    private async Task<Track?> CompatibleSourceTrackAsync(Room room,CollabGrant target,RoomSource origin,CollabGrant from,TrackQuery request,CancellationToken ct)
    {
        // Natural end has already advanced Index past the queue. The last
        // audible recording is still the musical reference for choosing B.
        var a=room.Index>=0&&room.Index<room.Queue.Count?await tracks.GetByIdAsync(room.Queue[room.Index].TrackId,ct):room.LastAudible;
        if(a?.Bpm is not(>=40 and <=300))return null;
        var filters=(request.Filters??[]).Concat(new[]{new MetadataFilter("bpm",MetadataOperator.GreaterOrEqual,(a.Bpm.Value/1.06).ToString(CultureInfo.InvariantCulture)),new MetadataFilter("bpm",MetadataOperator.LessOrEqual,(a.Bpm.Value/.94).ToString(CultureInfo.InvariantCulture))}).ToArray();
        var excluded=room.Queue.Skip(Math.Max(0,room.Index)).Select(e=>e.TrackId).Concat(origin.Played).ToHashSet();
        var best=new List<(Track Track,double Cost)>();
        foreach(var candidate in await query.DjCandidatesAsync(request with{Filters=filters},a.Bpm.Value,excluded,2048,ct))
        {
                if(excluded.Contains(candidate.Id)||room.RejectedMixTracks.Any(t=>PlaybackIdentity.Same(t,candidate))||!room.Preferences.Matches(candidate)||RecentlyAudible(room,candidate,origin))continue;
                var cost=DjCost(a,candidate,room);if(double.IsFinite(cost))best.Add((candidate,cost));
        }
        best=best.OrderBy(e=>RadioSelectionPolicy.GenrePriority(a,e.Track)).ThenBy(e=>e.Cost).ThenBy(e=>e.Track.Id).Take(128).ToList();
        var localRoots=(await roots.GetAllAsync(ct)).ToDictionary(r=>r.Id);
        StartLiveAdvisor(room,a,best.Select(p=>p.Track).ToArray());
        var recoveries=0;
        foreach(var pick in best)
        {
            var playable=pick.Track;
            if(!localRoots.TryGetValue(playable.LibraryRootId,out var root)||!Cratebase.Analysis.AudioSourceFile.HasData(LibraryServer.ContainedPath(root.Path,playable.RelativePath)))
            {
                if(recoveries++>=8)continue;
                playable=await RecoverNativeSourceTrackAsync(from,origin,pick.Track,request,ct);if(playable==null||RecentlyAudible(room,playable,origin))continue;
            }
            await PrepareWebRoomTrackAsync(from,target,playable.Id,ct);origin.Played.Add(pick.Track.Id);origin.Played.Add(playable.Id);return playable;
        }
        return null;
    }
    private async Task OrderDjQueueAsync(Room room,Track a,CollabGrant grant,PlaylistNode[] scope,CancellationToken ct)
    {
        if(room.Mode!="dj"||room.Index+2>=room.Queue.Count)return;
        var ranked=new List<(int Index,bool Automatic,int Genre,double Cost)>();
        for(var i=room.Index+1;i<room.Queue.Count;i++)
        {
            try{var track=await ListeningTrack(room.Queue[i].TrackId,grant,scope,ct);if(!room.RejectedMixTracks.Any(t=>PlaybackIdentity.Same(t,track)))ranked.Add((i,room.Queue[i].Automatic,RadioSelectionPolicy.GenrePriority(a,track),room.Queue[i].Automatic&&RecentlyAudible(room,track,room.Source)?double.PositiveInfinity:DjCost(a,track,room)));}catch(KeyNotFoundException){}
        }
        var chosen=ranked.Where(p=>double.IsFinite(p.Cost)).OrderBy(p=>p.Automatic).ThenBy(p=>p.Genre).ThenBy(p=>p.Cost).ThenBy(p=>p.Index).FirstOrDefault((-1,false,0,0));
        if(chosen.Index>room.Index+1){var entry=room.Queue[chosen.Index];room.Queue.RemoveAt(chosen.Index);room.Queue.Insert(room.Index+1,entry);room.Revision++;}
    }
}
