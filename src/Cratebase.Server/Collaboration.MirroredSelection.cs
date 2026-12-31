using System.Globalization;
using System.Text.Json;
using Cratebase.Core.Models;

namespace Cratebase.Server;

public sealed partial class Collaboration
{
    private async Task<bool> PlayMirroredSelectionAsync(NativeListeningPlay input,CollabGrant grant,CancellationToken ct)
    {
        var owner=await SharedRoomOwnerAsync(grant.RootId,ct);
        if(owner==null)return false;
        using var client=new CollaborationClient(this,tracks,roots,playlists);
        // Validate the active control capability before examining library mappings.
        var room=await client.RoomAsync(owner,ct);
        await client.RefreshSessionSourcesNowAsync(owner,ct);
        var current=await ReadAsync(ct);
        var options=JsonSerializer.Serialize(new{sort=input.Query.Sort,descending=input.Query.Descending,searchField=input.Query.SearchField,filters=input.Query.Filters});
        // Prefer the selected local source when it is already shared, preserving
        // its search, sort and filters for automatic continuation on the host.
        if(await PlayOwnSource(true))return true;
        var origins=current.ImportedTracks.Where(p=>p.Value==input.TrackId).Select(p=>p.Key.Split(':',2))
            .Where(p=>p.Length==2&&Guid.TryParse(p[0],out _)&&long.TryParse(p[1],out _)).ToArray();
        var candidates=origins.Select(p=>(Host:Guid.Parse(p[0]),Id:long.Parse(p[1],CultureInfo.InvariantCulture))).ToList();
        foreach(var cached in peerAudioTracks.Where(p=>p.Value==input.TrackId))
        {
            var peer=current.Connections.FirstOrDefault(p=>p.Id==cached.Key.Peer);
            if(peer?.Cached is {} catalog)candidates.Add((catalog.HostId,cached.Key.Track));
        }
        // A synchronized copy retains its source identity. Reuse that exact
        // authorized original instead of uploading the copy back to its owner.
        foreach(var candidate in candidates.Distinct())
        {
            foreach(var peer in current.Connections.Where(p=>p.SessionSourceId==null&&p.Cached?.HostId==candidate.Host&&p.Cached.Rights.Stream).OrderByDescending(p=>p.Id==owner.Id))
            {
                try
                {
                    var remote=await client.TrackAsync(peer,candidate.Id,ct);
                    if(current.FileHashes.TryGetValue(input.TrackId,out var expected)&&remote.ContentHash is {} actual&&!string.Equals(expected,actual,StringComparison.OrdinalIgnoreCase))continue;
                }
                catch(HttpRequestException ex) when(ex.StatusCode==System.Net.HttpStatusCode.NotFound){continue;}
                if(peer.Id==owner.Id)
                {
                    await Play(null,candidate.Id,owner.Cached!.RootId);return true;
                }
                CollabConnection source;
                try{source=await client.ResolveRoomSourceAsync(owner,peer,ct);}
                catch(IOException){continue;}
                await Play(source.SessionSourceId,candidate.Id,source.Cached!.RootId);return true;
            }
        }
        // A genuinely local track may also be started through one of this PC's
        // explicitly selected session shares. Never publish its parent drive or
        // broaden a folder invitation merely because somebody pressed Play.
        if(await PlayOwnSource(false))return true;
        throw new ArgumentException("Die Quelle dieses Songs ist für den gemeinsamen Hörraum noch nicht freigegeben. Unter PCs verbinden den Musikordner oder die Collection dieses PCs freigeben.");

        async Task<bool> PlayOwnSource(bool exact)
        {
            foreach(var offer in LocalSessionSources(grant.RootId))
            {
                var source=current.Grants.FirstOrDefault(g=>g.KeyHash==Hash(offer.Invitation.Key)&&g.ExpiresUtc>DateTime.UtcNow&&g.Rights.Stream&&g.Rights.Download);
                if(source==null)continue;
                var scope=await AccessScopeAsync(source,ct);
                var selected=input.Query.Source;
                var node=selected.Kind switch
                {
                    LibraryTargetKind.Directory when selected.Path!=null=>SourceId("folder:"+Path.GetFullPath(selected.Path).TrimEnd('\\','/').ToUpperInvariant()),
                    LibraryTargetKind.Playlist or LibraryTargetKind.PlaylistFolder when selected.PlaylistId.HasValue=>selected.PlaylistId.Value,
                    _=>source.RootId
                };
                var target=await Source(source.RootId,scope,ct);
                if(exact&&!(scope.Any(n=>n.Id==node)&&((selected.Kind==LibraryTargetKind.Directory&&target.Kind==LibraryTargetKind.Directory)||selected.PlaylistId.HasValue||selected.Kind==target.Kind)))continue;
                try{await SharedTrack(input.TrackId,source,scope,ct);}
                catch(KeyNotFoundException){continue;}
                await Play(offer.Id,input.TrackId,exact?node:source.RootId,exact?input.Query.Search:null,exact?options:null);return true;
            }
            return false;
        }

        async Task Play(Guid? source,long remoteId,long node,string? search=null,string? queryOptions=null)
        {
            for(var retry=0;;retry++)
            {
                try
                {
                    if(source is {} id)await client.SessionQueueAsync(owner,new(id,remoteId,"play",room.Revision,Guid.NewGuid(),node,search,queryOptions,ActorName:ParticipantName,PlaybackMode:input.Mode,MixStyle:input.MixStyle),ct);
                    else await client.RoomCommandAsync(owner,new("play",room.Revision,Guid.NewGuid(),remoteId,PlaybackMode:input.Mode,MixStyle:input.MixStyle),ct);
                    return;
                }
                catch(SharedEditConflictException) when(retry<3){room=await client.RoomAsync(owner,ct);}
            }
        }
    }
}
