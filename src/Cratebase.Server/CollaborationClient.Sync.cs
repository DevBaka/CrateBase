using System.Net;
using System.Text.Json;
namespace Cratebase.Server;

public sealed partial class CollaborationClient
{
    public CollabCatalog? CachedCatalog(CollabConnection peer)=>store.Offline.Catalog(peer.Id);
    public CollabPage CachedPage(CollabConnection peer,long node,int offset=0,string? search=null,IReadOnlyCollection<long>? onlyIds=null)=>store.Offline.Page(peer.Id,node,offset,search,onlyIds);
    public CollabPending[] Pending(CollabConnection peer)=>store.Offline.Pending(peer.Id);
    public Task<CollabPending> QueueAsync(CollabConnection peer,CollabEdit edit,CancellationToken ct=default)=>store.Offline.QueueAsync(peer.Id,edit,ct);
    public async Task<CollabCatalog> SynchronizeAsync(CollabConnection peer,IProgress<string>? progress=null,CancellationToken ct=default,bool force=false)
    {
        var catalog=await CatalogAsync(peer,ct);var old=store.Offline.Catalog(peer.Id);
        if(!force&&old?.HostId==catalog.HostId&&old.Revision==catalog.Revision&&old.Nodes.SequenceEqual(catalog.Nodes)&&old.Rights==catalog.Rights)return catalog;
        if(!force&&backgroundTransfer.Value>0&&old?.HostId==catalog.HostId&&old.Nodes.SequenceEqual(catalog.Nodes)&&old.Rights==catalog.Rights&&Pending(peer).All(p=>p.Status!="pending")&&DateTime.UtcNow-(await store.ReadAsync(ct)).PeerSnapshotAt.GetValueOrDefault(peer.Id)<TimeSpan.FromMinutes(10))return old;
        if(catalog.SnapshotVersion>=1)return await ReadSnapshotAsync(peer,progress,ct);
        using(var snapshot=await store.Offline.BeginAsync(peer.Id,catalog,ct))
        {
            foreach(var node in catalog.Nodes.Where(n=>!n.Folder||n.Id==catalog.RootId))
                for(var offset=0;;)
                {
                    var page=await PageAsync(peer,node.Id,offset,ct:ct,revision:catalog.Revision);progress?.Report($"{node.Name} · {Math.Min(offset+page.Tracks.Length,page.Total):N0}/{page.Total:N0}");
                    snapshot.Add(node.Id,offset,page.Tracks,!node.Folder||catalog.DynamicRoot,ct);
                    offset+=page.Tracks.Length;if(page.Tracks.Length==0||offset>=page.Total)break;
                }
            if((await CatalogAsync(peer,ct)).Revision!=catalog.Revision)throw new InvalidOperationException("Collection während der Synchronisierung geändert. Alter Offline-Katalog bleibt erhalten.");
            ct.ThrowIfCancellationRequested();snapshot.Commit();
        }
        await RefreshAsync(peer,catalog,ct);await store.Offline.ReapplyAsync(peer.Id,ct);await store.ChangeAsync(s=>s.PeerSnapshotAt[peer.Id]=DateTime.UtcNow,ct);return catalog;
    }
    private async Task<CollabCatalog> ReadSnapshotAsync(CollabConnection peer,IProgress<string>? progress,CancellationToken ct)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(30));
        using var response=await Send(peer,"snapshot",deadline.Token);deadline.CancelAfter(Timeout.InfiniteTimeSpan);
        await using var stream=await response.Content.ReadAsStreamAsync(ct);
        var first=await CollabSnapshotProtocol.ReadAsync(stream,ct);
        if(first.Kind!="catalog"||first.Catalog==null)throw new IOException("Snapshot-Katalog fehlt.");
        var catalog=first.Catalog;ValidateCatalog(catalog);
        using(var snapshot=await store.Offline.BeginAsync(peer.Id,catalog,ct))
        {
            long tracks=0,members=0;
            while(true)
            {
                var packet=await CollabSnapshotProtocol.ReadAsync(stream,ct);
                if(packet.Kind=="tracks"&&packet.Tracks is {Length:<=2000} batch)
                {
                    if(batch.Any(t=>t.Id<=0||t.Title==null||t.Artist==null||t.Title.Length>4000||t.Artist.Length>4000||t.Format==null||t.Format.Length>32))throw new IOException("Ungültige Snapshot-Tracks.");
                    snapshot.Add(catalog.RootId,0,batch,false,ct);tracks+=batch.Length;progress?.Report($"{tracks:N0} Tracks im Offline-Katalog");
                }
                else if(packet.Kind=="members"&&packet.Members is {Length:<=2000} assignments)
                {snapshot.AddMembers(assignments,ct);members+=assignments.Length;}
                else if(packet.Kind=="complete")
                {
                    if(tracks!=packet.TrackCount||members!=packet.MemberCount)throw new IOException("Snapshot-Prüfsummenanzahl stimmt nicht.");
                    snapshot.CheckCounts(tracks,members);ct.ThrowIfCancellationRequested();snapshot.Commit();break;
                }
                else throw new IOException("Ungültiger Snapshot-Block.");
                if(tracks>2_000_000||members>10_000_000)throw new IOException("Snapshot überschreitet das Sicherheitslimit.");
            }
        }
        await RefreshAsync(peer,catalog,ct);await store.Offline.ReapplyAsync(peer.Id,ct);await store.ChangeAsync(s=>s.PeerSnapshotAt[peer.Id]=DateTime.UtcNow,ct);return catalog;
    }
    public async Task<int> ReplayAsync(CollabConnection peer,CancellationToken ct=default)
    {
        var count=0;
        var waiting=Pending(peer).Where(p=>p.Status=="pending").ToArray();
        int Depth(CollabPending p,HashSet<Guid> seen)
        {
            if(!seen.Add(p.Id))return 1001;var dependencies=new[]{p.Edit.Id,p.Edit.ParentId}.Where(id=>id is <0).Select(id=>waiting.FirstOrDefault(w=>w.TemporaryId==id&&w.Id!=p.Id)).Where(w=>w!=null).ToArray();
            return dependencies.Length==0?0:1+dependencies.Max(d=>Depth(d!,new(seen)));
        }
        foreach(var pending in waiting.OrderBy(p=>Depth(p,[])).ThenBy(p=>p.CreatedUtc))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                // A reply lost after commit is resolved before conflict checking.
                using(var receipt=await Send(peer,"operations/"+pending.Id.ToString("N"),ct,allowMissing:true))
                    if(receipt.StatusCode!=HttpStatusCode.NotFound)
                    {await store.Offline.SetStatusAsync(peer.Id,pending,"applied",remoteId:(await Metadata<CollabEditReceipt>(receipt,ct)).NodeId,ct:ct);count++;continue;}
                var catalog=await CatalogAsync(peer,ct);
                if(!catalog.Rights.EditPlaylists)throw new UnauthorizedAccessException("Bearbeitungsrecht ist nicht mehr vorhanden.");
                var map=store.Offline.Mapping(peer.Id);
                long? Resolve(long? id)=>id is <0?map.TryGetValue(id.Value,out var mapped)?mapped:throw new InvalidOperationException("Vorherige Offline-Erstellung ist noch nicht übernommen."):id;
                CollabNode? ResolveNode(CollabNode? n)=>n==null?null:n with{Id=Resolve(n.Id)!.Value,ParentId=Resolve(n.ParentId)};
                var edit=pending.Edit with{Id=Resolve(pending.Edit.Id),ParentId=Resolve(pending.Edit.ParentId)};
                var baseline=JsonSerializer.Deserialize<CollabBaseline>(pending.Baseline,new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
                var node=ResolveNode(baseline.Node);var parent=ResolveNode(baseline.Parent);
                bool Same(CollabNode? n)=>n!=null&&catalog.Nodes.Any(current=>current==n);
                if(edit.Action=="create")
                {if(!Same(parent)||catalog.Nodes.Any(n=>n.ParentId==edit.ParentId&&n.Name.Equals(edit.Name,StringComparison.OrdinalIgnoreCase)))throw new InvalidOperationException("Zielgruppe oder gleichnamige Playlist wurde inzwischen geändert.");}
                else if(edit.Action=="delete"&&!catalog.Nodes.Any(n=>n.Id==edit.Id))
                {await store.Offline.SetStatusAsync(peer.Id,pending,"applied",ct:ct);count++;continue;}
                else if(!Same(node)||edit.Action=="move"&&!Same(parent))throw new InvalidOperationException("Playlist wurde inzwischen umbenannt, verschoben oder gelöscht.");
                if(edit.Action=="delete"&&baseline.Descendants!=null)
                {
                    var expected=baseline.Descendants.Select(n=>ResolveNode(n)!).OrderBy(n=>n.Id).ToArray();var ids=new HashSet<long>{edit.Id!.Value};bool added;
                    do{added=false;foreach(var n in catalog.Nodes)if(n.ParentId is {} p&&ids.Contains(p))added|=ids.Add(n.Id);}while(added);
                    if(!expected.SequenceEqual(catalog.Nodes.Where(n=>ids.Contains(n.Id)).OrderBy(n=>n.Id)))throw new InvalidOperationException("Untergruppen wurden inzwischen geändert.");
                    foreach(var pair in baseline.Members??[])
                    {
                        var members=new List<long>();var target=Resolve(pair.Key)!.Value;
                        for(var offset=0;;){var page=await PageAsync(peer,target,offset,ct:ct,revision:catalog.Revision);members.AddRange(page.Tracks.Select(t=>t.Id));offset+=page.Tracks.Length;if(page.Tracks.Length==0||offset>=page.Total)break;}
                        if(!members.SequenceEqual(pair.Value))throw new InvalidOperationException("Playlist-Inhalt wurde inzwischen geändert; Löschung erfordert eine neue Entscheidung.");
                    }
                }
                var result=await EditAsync(peer,catalog,edit,ct,pending.Id);await store.Offline.SetStatusAsync(peer.Id,pending,"applied",remoteId:result,ct:ct);count++;
            }
            catch(Exception ex) when(ex is InvalidOperationException or UnauthorizedAccessException or KeyNotFoundException)
            {await store.Offline.SetStatusAsync(peer.Id,pending,"conflict",ex.Message,ct:ct);}
        }
        return count;
    }
    public async Task DiscardAsync(CollabConnection peer,CollabPending pending,CancellationToken ct=default)
    {await store.Offline.SetStatusAsync(peer.Id,pending,"discarded",ct:ct);await store.Offline.ReapplyAsync(peer.Id,ct);}
    public async Task RebaseAsync(CollabConnection peer,CollabPending pending,string? name=null,CancellationToken ct=default)
    {
        if(pending.Status!="conflict")throw new InvalidOperationException("Nur geprüfte Konflikte erneut vormerken.");
        var map=store.Offline.Mapping(peer.Id);long? Resolve(long? id)=>id is <0&&map.TryGetValue(id.Value,out var actual)?actual:id;
        var edit=pending.Edit with{Id=Resolve(pending.Edit.Id),ParentId=Resolve(pending.Edit.ParentId)};
        if(!string.IsNullOrWhiteSpace(name)&&edit.Action is "create" or "rename")edit=edit with{Name=name.Trim()};
        await store.Offline.QueueAsync(peer.Id,edit,ct,pending.TemporaryId);await DiscardAsync(peer,pending,ct);
    }
    public async Task<CollabCatalog> ReconcileAsync(CollabConnection peer,IProgress<string>? progress=null,CancellationToken ct=default)
    {
        using var lease=await store.Offline.EnterSynchronizationAsync(peer.Id,ct);
        var catalog=await SynchronizeAsync(peer,progress,ct);
        if(await ReplayAsync(peer,ct)>0)catalog=await SynchronizeAsync(peer,progress,ct,true);
        await store.Offline.ReapplyAsync(peer.Id,ct);return store.Offline.Catalog(peer.Id)??catalog;
    }
}
