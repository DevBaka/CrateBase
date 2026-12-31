using System.Text.Json;
namespace Cratebase.Server;
public sealed partial class CollaborationClient
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(Guid Owner,Guid Peer),DateTime> lastSourcePublish=new();
    public async Task<CollabConnection> OpenSessionSourceAsync(CollabInvitation invitation,CancellationToken ct=default)
    {
        if(!invitation.Encrypted||invitation.Key.Length!=64||!invitation.Key.All(Uri.IsHexDigit)||invitation.Addresses?.Length>16)throw new ArgumentException("Ungültige geschützte Freigabe.");
        var addresses=new[]{invitation.Address,invitation.AlternateAddress}.Concat(invitation.Addresses??[]).Where(a=>!string.IsNullOrWhiteSpace(a)).Select(a=>NormalizeAddress(a!,true)).Distinct().Take(16).ToArray();
        var peer=new CollabConnection(Guid.NewGuid(),invitation.Name??"Session-Freigabe",addresses.First(),invitation.Key,true,Encrypted:true,Addresses:addresses);
        var found=await ProbeInvitationAsync(peer,addresses,ct);return peer with{Address=found.Address,Cached=found.Catalog};
    }
    internal Task<HttpResponseMessage> ForwardSessionAsync(CollabConnection peer,string route,HttpMethod method,JsonElement? body,string? range,CancellationToken ct)=>Send(peer,route,ct,method,body,range:range);
    public async Task<CollabRoomState> SessionQueueAsync(CollabConnection room,SessionQueueRequest request,CancellationToken ct=default)
    {using var response=await Send(room,"session-add",ct,HttpMethod.Post,request,operation:request.Operation);return await Metadata<CollabRoomState>(response,ct);}
    internal async Task<CollabConnection> ResolveRoomSourceAsync(CollabConnection authority,CollabConnection library,CancellationToken ct)
    {
        // Resolve against this room's live offers. A library tree can have an older,
        // read-only invitation or a source cached through another room/connection.
        using var response=await Send(authority,"session-sources",ct);
        var offers=await Metadata<SessionSource[]>(response,ct);
        if(offers.Length>128)throw new IOException("Zu viele Session-Freigaben.");
        foreach(var offer in offers.Where(s=>s.HostId==library.Cached?.HostId))
        {
            var source=authority with{Id=offer.Id,Name=offer.Participant+" · "+offer.Name,SessionSourceId=offer.Id};
            var catalog=await CatalogAsync(source,ct);
            if(catalog.HostId==library.Cached?.HostId&&catalog.RootId==library.Cached?.RootId)
            {source=source with{Cached=catalog};store.SessionPeers[offer.Id]=source;return source;}
        }
        throw new IOException("Diese Quelle ist noch nicht für den gemeinsamen Raum freigegeben. Am Host den Musikordner für diese Session freigeben.");
    }
    public async Task RefreshSessionSourcesNowAsync(CollabConnection peer,CancellationToken ct=default){lastSourcePublish.TryRemove(((await store.ReadAsync(ct)).HostId,peer.Id),out _);await RefreshSessionSourcesAsync(peer,ct);}
    internal async Task RefreshSessionSourcesAsync(CollabConnection peer,CancellationToken ct)
    {
        var state=await store.ReadAsync(ct);if(peer.Cached?.Rights.ListenTogether!=true)return;
        await store.RestoreSelectedSessionSources(peer,ct);
        var ownRoot=await store.LocalSessionRootAsync(peer,ct);
        var identity=(state.HostId,peer.Id);if(lastSourcePublish.TryGetValue(identity,out var sent)&&DateTime.UtcNow-sent<TimeSpan.FromSeconds(20))return;
        lastSourcePublish[identity]=DateTime.UtcNow;
        var local=store.LocalSessionSources(ownRoot);
        await store.RenewSessionSourcesAsync(ownRoot,ct);
        using var response=await Send(peer,"session-sources",ct,HttpMethod.Post,new SessionSourcePost(state.HostId,store.ParticipantName,local));
        var offers=await Metadata<SessionSource[]>(response,ct);if(offers.Length>128)throw new IOException("Zu viele Session-Freigaben.");
        var active=offers.Where(s=>s.HostId!=state.HostId).Select(s=>s.Id).ToHashSet();
        foreach(var old in store.SessionPeers.Where(p=>p.Value.Key==peer.Key&&!active.Contains(p.Key)).Select(p=>p.Key))store.SessionPeers.TryRemove(old,out _);
        foreach(var offer in offers.Where(s=>s.HostId!=state.HostId))
        {
            var source=peer with{Id=offer.Id,Name=offer.Participant+" · "+offer.Name,SessionSourceId=offer.Id};
            if(store.SessionPeers.TryGetValue(offer.Id,out var existing)&&existing.Key==peer.Key&&existing.Address==peer.Address)continue;
            store.SessionPeers[offer.Id]=source with{Cached=await CatalogAsync(source,ct)};
        }
    }
}
