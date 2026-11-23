using System.Collections.Concurrent;
using Cratebase.Core.Models;

namespace Cratebase.Server;

public sealed partial class Collaboration
{
    // Temporary listening capabilities, never collection membership or download permission.
    private readonly ConcurrentDictionary<(long Room,long Track),Guid> roomSources=new();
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
        if(roomSources.Count>=2048&&!roomSources.ContainsKey((to.RootId,trackId)))throw new ArgumentException("Zu viele temporäre Hörraum-Tracks. Server neu starten.");
        roomSources[(to.RootId,trackId)]=from.Id;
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
