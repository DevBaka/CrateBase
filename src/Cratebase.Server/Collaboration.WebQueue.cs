using System.Collections.Concurrent;
using Cratebase.Core.Models;

namespace Cratebase.Server;

public sealed partial class Collaboration
{
    // Temporary listening capabilities, never collection membership or download permission.
    private readonly ConcurrentDictionary<(long Room,long Track),Guid> roomSources=new();
    private readonly ConcurrentDictionary<(long Room,long Track),DateTime> pendingRoomSources=new();
    // Called with the room gate held. Retain the current/queued/Previous
    // window plus a short grace period for authorized in-flight commands.
    private void PruneRoomSources(long root,Room room){
        var retained=room.Queue.Select(e=>e.TrackId).ToHashSet();var now=DateTime.UtcNow;
        foreach(var id in retained)pendingRoomSources.TryRemove((root,id),out _);
        foreach(var entry in roomSources.Where(p=>p.Key.Room==root&&!retained.Contains(p.Key.Track))){
            if(pendingRoomSources.TryGetValue(entry.Key,out var expires)&&expires>now)continue;
            roomSources.TryRemove(entry.Key,out _);pendingRoomSources.TryRemove(entry.Key,out _);
        }
    }
    internal async Task<long> PrepareWebRoomTrackAsync(CollabGrant sourceGrant,CollabGrant roomGrant,long trackId,CancellationToken ct)
    {
        var state=await ReadAsync(ct);
        var from=RoomGrant(state,sourceGrant.Id)??throw new UnauthorizedAccessException();
        var to=RoomGrant(state,roomGrant.Id)??throw new UnauthorizedAccessException();
        if(!from.Rights.Stream||!to.Rights.Stream||!to.Rights.ListenTogether)throw new UnauthorizedAccessException();
        await SharedTrack(trackId,from,await AccessScopeAsync(from,ct),ct);
        try{await SharedTrack(trackId,to,await AccessScopeAsync(to,ct),ct);return trackId;}catch(KeyNotFoundException){}
        // Mirrored rooms on a different owner need a local track synchronized first.
        var group=state.Collections.FirstOrDefault(c=>c.RootId==to.RootId&&c.Shared);
        if(group!=null&&state.GroupOwners.TryGetValue(group.Id,out var owner)&&owner!=state.HostId)
            throw new ArgumentException("Diesen Track bitte am Besitzer des gemeinsamen Hörraums starten.");
        if(roomSources.Count>=2048&&!roomSources.ContainsKey((to.RootId,trackId)))throw new ArgumentException("Zu viele gleichzeitig vorgemerkte Hörraum-Tracks. Offene Anfragen oder Warteschlangen reduzieren.");
        pendingRoomSources[(to.RootId,trackId)]=DateTime.UtcNow.AddMinutes(5);roomSources[(to.RootId,trackId)]=from.Id;
        return trackId;
    }
    private async Task<Track> ListeningTrack(long id,CollabGrant grant,PlaylistNode[] scope,CancellationToken ct)
    {
        try{return await SharedTrack(id,grant,scope,ct);}catch(KeyNotFoundException){}
        if(!grant.Rights.Stream||!grant.Rights.ListenTogether||!roomSources.TryGetValue((grant.RootId,id),out var source))throw new KeyNotFoundException("Track nicht im Hörraum freigegeben.");
        var state=await ReadAsync(ct);
        var origin=RoomGrant(state,source)??throw new KeyNotFoundException("Quellfreigabe abgelaufen oder widerrufen.");
        return await SharedTrack(id,origin,await AccessScopeAsync(origin,ct),ct);
    }
}
