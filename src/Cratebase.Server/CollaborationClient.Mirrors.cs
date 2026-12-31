using System.Text.Json;
using Cratebase.Core.Models;
using Cratebase.Import;
namespace Cratebase.Server;
public sealed partial class CollaborationClient
{
    public async Task ConnectSharedAsync(CollabConnection peer,CollabInvitation invitation,CollabHostInfo localHost,string? directory=null,CancellationToken ct=default,CollabInvitation[]? reciprocalAccess=null)
    {
        if(invitation.SharedId is not {} shared||!invitation.Encrypted)throw new ArgumentException("Einladung ist keine gemeinsame Collection.");
        var collection=await store.EnsureSharedAsync(shared,invitation.SharedName??"Gemeinsame Collection",directory,ct);
        if(localHost.Addresses.Length==0)throw new InvalidOperationException("Kein LAN-/VPN-Netzwerk für die Rückverbindung gefunden.");
        var existing=(await store.ReadAsync(ct)).Mirrors.Any(m=>m.CollectionId==shared&&m.PeerId==peer.Id);
        if(!existing)await store.ChangeAsync(s=>{if(!s.Mirrors.Any(m=>m.CollectionId==shared)&&peer.Cached!=null)s.GroupOwners[shared]=peer.Cached.HostId;s.Mirrors.Add(new(shared,peer.Id));},ct);
        var saved=await store.ReadAsync(ct);saved.ReciprocalInvitations.TryGetValue(peer.Id,out var previous);
        var reusable=previous!=null&&saved.Grants.Any(g=>g.RootId==collection.RootId&&g.KeyHash==Collaboration.Hash(previous.Key)&&g.ExpiresUtc>DateTime.UtcNow);
        var key=reusable?previous!.Key:await store.InviteAsync(collection.RootId,store.ParticipantName,new(true,true,true,true),DateTime.UtcNow.AddDays(90),true,ct,true);
        var libraryKey=invitation.GranularAccess?null:previous?.LibraryKey??await store.InviteAsync(0,store.ParticipantName+" · Library",new(true,true,false,false),DateTime.UtcNow.AddDays(90),true,ct,true);
        var reciprocal=new CollabInvitation(localHost.Addresses[0],key,Encrypted:true,Addresses:localHost.Addresses,Name:store.ParticipantName,SharedId:shared,SharedName:collection.Name,LibraryKey:libraryKey,Access:reciprocalAccess??previous?.Access,GranularAccess:invitation.GranularAccess);
        using var response=await Send(peer,"pair",ct,HttpMethod.Post,new CollabPairRequest(shared,reciprocal));
        await store.ChangeAsync(s=>s.ReciprocalInvitations[peer.Id]=reciprocal,ct);
        await ConnectLibraryAsync(peer,invitation,ct);
    }
    public async Task ConnectLibraryAsync(CollabConnection peer,CollabInvitation invitation,CancellationToken ct=default)
    {
        if(invitation.Access?.Length>16)throw new ArgumentException("Zu viele Freigaben in einer Einladung.");
        foreach(var access in invitation.Access??[])await ConnectAsync(access.Name??"Freigegebene Quelle",access,false,ct);
        if(invitation.LibraryKey!=null&&!(await store.ReadAsync(ct)).Connections.Any(p=>p.Key==invitation.LibraryKey))
            await ConnectAsync((invitation.Name??peer.Name)+" · Library (lesen/kopieren)",invitation with{Key=invitation.LibraryKey,SharedId=null,SharedName=null,LibraryKey=null,Access=null},false,ct);
    }
    public async Task SyncMirrorsAsync(CollabConnection peer,CancellationToken ct=default,int maxFiles=int.MaxValue)
    {
        var state=await store.ReadAsync(ct);var bindings=state.Mirrors.Where(m=>m.PeerId==peer.Id).ToArray();if(bindings.Length==0)return;
        var catalog=CachedCatalog(peer)??throw new InvalidOperationException("Gemeinsamer Katalog noch nicht verfügbar.");
        if(!catalog.Rights.Download)throw new UnauthorizedAccessException("Gemeinsame Collection benötigt Kopierrecht.");
        var errors=new List<string>();var copied=0;
        foreach(var binding in bindings)
        {
            var collection=state.Collections.FirstOrDefault(c=>c.Id==binding.CollectionId&&c.Shared)??throw new KeyNotFoundException("Lokale gemeinsame Collection fehlt.");
            var directory=collection.Directory??Collaboration.DefaultCollectionDirectory(collection.Name);Directory.CreateDirectory(directory);var inbox=await store.SharedInboxAsync(collection.RootId,ct);
            for(var offset=0;;offset+=200)
            {
                var page=CachedPage(peer,catalog.RootId,offset);
                state=await store.ReadAsync(ct);
                var localRoots=(await roots.GetAllAsync(ct)).ToDictionary(r=>r.Id);
                var ids=page.Tracks.Select(t=>state.SharedFiles.GetValueOrDefault(collection.Id.ToString("N")+":"+t.ContentHash)).Where(id=>id>0).Distinct().ToArray();
                var known=(await tracks.GetByIdsAsync(ids,ct)).ToDictionary(t=>t.Id);
                var mappings=new Dictionary<string,long>();var members=new HashSet<long>();
                async Task PublishKnown()
                {
                    if(mappings.Count>0)await store.ChangeAsync(s=>{foreach(var item in mappings)s.ImportedTracks[item.Key]=item.Value;},ct);
                    if(members.Count>0)await playlists.AddTracksAsync(inbox,members,ct);
                }
                foreach(var remote in page.Tracks)
                {
                    ct.ThrowIfCancellationRequested();if(remote.ContentHash is not {Length:64} hash||!hash.All(Uri.IsHexDigit)||remote.Missing)continue;
                    var identity=collection.Id.ToString("N")+":"+hash;
                    if(state.SharedFiles.TryGetValue(identity,out var localId)&&known.TryGetValue(localId,out var existing))
                    {
                        localRoots.TryGetValue(existing.LibraryRootId,out var root);
                        if(root!=null&&File.Exists(LibraryServer.ContainedPath(root.Path,existing.RelativePath)))
                        {var key=catalog.HostId+":"+remote.Id;if(state.ImportedTracks.GetValueOrDefault(key)!=localId)mappings[key]=localId;members.Add(localId);continue;}
                    }
                    if(copied>=maxFiles){await PublishKnown();return;}
                    try{var local=await ImportTrackAsync(peer,catalog,remote,directory,ct,sharedCollection:collection);await playlists.AddTracksAsync(inbox,[local.Id],ct);copied++;}
                    catch(Exception ex) when(ex is IOException||ex is HttpRequestException {StatusCode:System.Net.HttpStatusCode.NotFound})
                    {errors.Add(remote.Title+": "+ex.Message);await store.ChangeAsync(s=>s.Audit.Add(new(DateTime.UtcNow,peer.Name,"Gemeinsame Kopie noch nicht möglich: "+remote.Title+" · "+ex.Message,collection.RootId)),ct);}
                }
                await PublishKnown();
                if(offset+page.Tracks.Length>=page.Total||page.Tracks.Length==0)break;
            }
            // Collection trees stay in the database; NML/filesystem layouts belong to explicit export.
        }
        await store.ChangeAsync(s=>{if(errors.Count==0)s.MirrorErrors.Remove(peer.Id);else s.MirrorErrors[peer.Id]=errors.Count+" Kopien ausstehend: "+string.Join("; ",errors.Take(3));},ct);
    }
    public async Task FlushReviewsAsync(CollabConnection peer,CancellationToken ct=default)
    {
        var state=await store.ReadAsync(ct);var prefix=peer.Id.ToString("N")+":";
        foreach(var item in state.PendingReviews.Where(p=>p.Key.StartsWith(prefix,StringComparison.Ordinal)).Take(100))
        {
            var track=long.Parse(item.Key[prefix.Length..]);await PublishReviewAsync(peer,track,item.Value,ct);
            await store.ChangeAsync(s=>{if(s.PendingReviews.TryGetValue(item.Key,out var current)&&JsonSerializer.Serialize(current)==JsonSerializer.Serialize(item.Value))s.PendingReviews.Remove(item.Key);},ct);
            var host=peer.Cached?.HostId??CachedCatalog(peer)?.HostId;if(host is {} id)await ReviewsAsync(peer,id,track,ct);
        }
    }
}
