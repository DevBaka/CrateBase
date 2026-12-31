using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http;
using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed record SessionSource(Guid Id,string Participant,string Name,Guid HostId,CollabInvitation Invitation,string Kind="collection");
public sealed record SessionSourcePost(Guid HostId,string Participant,SessionSource[] Sources);
public sealed partial class Collaboration
{
    private readonly ConcurrentDictionary<long,CollabGrant> sessionTrackGrants=new();
    private sealed record SessionAnnouncement(Guid Grant,long Root,DateTime Seen,SessionSource Source,CollabConnection Peer);
    private readonly ConcurrentDictionary<Guid,SessionAnnouncement> sessionSources=new();
    private readonly ConcurrentDictionary<long,List<SessionSource>> localSessionSources=new();
    private readonly SemaphoreSlim sessionPublicationGate=new(1,1);
    internal readonly ConcurrentDictionary<Guid,CollabConnection> SessionPeers=new();
    public readonly ConcurrentDictionary<Guid,string> SessionSourceErrors=new();
    public CollabConnection[] AvailableSessionPeers=>SessionPeers.Values.Concat(sessionSources.Values.Where(s=>s.Seen>=DateTime.UtcNow.AddSeconds(-90)).Select(s=>s.Peer with{Id=s.Source.Id,Name=s.Source.Participant+" · "+s.Source.Name})).DistinctBy(p=>p.Id).OrderBy(p=>p.Name).ToArray();
    public async Task<long> LocalSessionRootAsync(CollabConnection peer,CancellationToken ct=default)
    {
        var current=await ReadAsync(ct);return current.Mirrors.Select(m=>current.Collections.FirstOrDefault(c=>c.Id==m.CollectionId&&m.PeerId==peer.Id)).FirstOrDefault(c=>c!=null)?.RootId??SourceId("session:"+peer.Cached?.HostId+":"+peer.Cached?.RootId);
    }
    public async Task PublishLocalSessionSourcesAsync(long root,CollabHostInfo host,string? folder=null,CancellationToken ct=default,IProgress<Cratebase.Core.Abstractions.ScanProgress>? progress=null)
    {
        var current=await ReadAsync(ct);var wanted=current.SessionShareSelections.TryGetValue(root,out var saved)?saved.ToList():new List<LibraryTarget>{new(LibraryTargetKind.PersonalCollection,"Persönliche Collection")};
        if(folder!=null)
        {
            folder=Path.GetFullPath(folder);if(!Directory.Exists(folder))throw new DirectoryNotFoundException("Musikordner nicht erreichbar.");
            var rootFolder=(await roots.GetAllAsync(ct)).Where(r=>folder.Equals(Path.GetFullPath(r.Path).TrimEnd('\\','/'),StringComparison.OrdinalIgnoreCase)||folder.StartsWith(Path.GetFullPath(r.Path).TrimEnd('\\','/')+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)).OrderByDescending(r=>r.Path.Length).FirstOrDefault()??await roots.AddOrGetAsync(folder,Path.GetFileName(folder),ct);
            await Task.Run(()=>new Cratebase.Scanning.LibraryScanner(tracks,roots,new Cratebase.Tagging.TagLibTagReader()).ScanFolderAsync(rootFolder,folder,progress,ct),ct);
            wanted.Add(new(LibraryTargetKind.Directory,Path.GetFileName(folder.TrimEnd('\\','/')),Path:folder));
        }
        var selected=wanted.Distinct().ToArray();
        await sessionPublicationGate.WaitAsync(ct);
        try
        {
            await ChangeAsync(s=>s.SessionShareSelections[root]=selected,ct);
            await PublishSessionChoicesCoreAsync(root,host,selected,ct);
        }
        finally{sessionPublicationGate.Release();}
    }
    public async Task PublishSessionChoicesAsync(long root,CollabHostInfo host,LibraryTarget[] selected,CancellationToken ct=default)
    {
        await sessionPublicationGate.WaitAsync(ct);
        try{await PublishSessionChoicesCoreAsync(root,host,selected,ct);}
        finally{sessionPublicationGate.Release();}
    }
    private async Task PublishSessionChoicesCoreAsync(long root,CollabHostInfo host,LibraryTarget[] selected,CancellationToken ct)
    {
        if(selected.Length>12||host.Addresses.Length==0)throw new ArgumentException("1–12 Freigabequellen und eine erreichbare Route benötigt.");
        var current=await ReadAsync(ct);var clubRoot=await playlists.EnsureClubRootAsync(ct);
        bool Matches(CollabGrant grant,LibraryTarget target)=>grant.Source==target||grant.Source==null&&(target.Kind==LibraryTargetKind.ClubCollection&&grant.RootId==clubRoot||target.Kind==LibraryTargetKind.PlaylistFolder&&grant.RootId==target.PlaylistId||target.Kind==LibraryTargetKind.Collection&&grant.RootId==0);
        var old=LocalSessionSources(root).Where(s=>!current.Grants.Any(g=>g.KeyHash==Hash(s.Invitation.Key)&&selected.Any(t=>Matches(g,t)))).ToArray();
        if(old.Length>0){var ids=old.Select(s=>s.Id).ToHashSet();var keys=old.Select(s=>Hash(s.Invitation.Key)).ToHashSet();localSessionSources[root]=LocalSessionSources(root).Where(s=>!ids.Contains(s.Id)).ToList();await ChangeAsync(s=>s.Grants.RemoveAll(g=>keys.Contains(g.KeyHash)),ct);}
        foreach(var target in selected)
        {
            if(LocalSessionSources(root).Any(s=>current.Grants.Any(g=>g.KeyHash==Hash(s.Invitation.Key)&&Matches(g,target))))continue;
            var key=await InviteSourceAsync(target,"Session · "+target.Name,new(true,true),DateTime.UtcNow.AddMinutes(3),true,ct);
            AddLocalSessionSource(root,new(Guid.NewGuid(),ParticipantName,target.Name,current.HostId,new(host.Addresses[0],key,Encrypted:true,Addresses:host.Addresses,Name:target.Name),target.Kind==LibraryTargetKind.Directory?"folder":"collection"));
        }
    }
    internal async Task RestoreSelectedSessionSources(CollabConnection peer,CancellationToken ct)
    {
        var root=await LocalSessionRootAsync(peer,ct);
        await RestoreSelectedSessionSourcesForRoot(root,ct);
    }
    internal async Task RestoreSelectedSessionSourcesForRoot(long root,CancellationToken ct)
    {
        await sessionPublicationGate.WaitAsync(ct);
        try
        {
            var current=await ReadAsync(ct);
            if(!current.SessionShareSelections.TryGetValue(root,out var selected)||selected.Length==0)return;
            var addresses=!string.IsNullOrWhiteSpace(current.PublicHostAddress)?new[]{current.PublicHostAddress}:current.Relay.Enabled?new[]{CollabRelayAgent.ShareAddress(current.Relay)}:[];
            if(addresses.Length>0)await PublishSessionChoicesCoreAsync(root,new(current.DirectSharingPort,addresses),selected,ct);
        }
        finally{sessionPublicationGate.Release();}
    }

    internal SessionSource[] LocalSessionSources(long root)=>localSessionSources.TryGetValue(root,out var sources)?sources.ToArray():[];
    internal async Task RenewSessionSourcesAsync(long root,CancellationToken ct)
    {
        var hashes=LocalSessionSources(root).Select(s=>Hash(s.Invitation.Key)).ToHashSet();if(hashes.Count==0)return;
        var current=await ReadAsync(ct);if(!current.Grants.Any(g=>hashes.Contains(g.KeyHash)&&g.ExpiresUtc<DateTime.UtcNow.AddMinutes(2)))return;
        await ChangeAsync(s=>{for(var i=0;i<s.Grants.Count;i++)if(hashes.Contains(s.Grants[i].KeyHash))s.Grants[i]=s.Grants[i] with{ExpiresUtc=DateTime.UtcNow.AddMinutes(3)};},ct);
    }
    internal void AddLocalSessionSource(long root,SessionSource source)=>localSessionSources.AddOrUpdate(root,_=>[source],(_,list)=>list.Where(s=>s.Id!=source.Id).Append(source).ToList());
    public async Task RemoveLocalSessionSourcesAsync(long root,CancellationToken ct=default,bool forgetSelection=true)
    {
        await sessionPublicationGate.WaitAsync(ct);
        try
        {
            if(!localSessionSources.TryRemove(root,out var sources))sources=[];
            var keys=sources.Select(s=>Hash(s.Invitation.Key)).ToHashSet();await ChangeAsync(s=>{s.Grants.RemoveAll(g=>keys.Contains(g.KeyHash));if(forgetSelection)s.SessionShareSelections.Remove(root);},ct);
            foreach(var source in sources)sessionSources.TryRemove(source.Id,out _);
        }
        finally{sessionPublicationGate.Release();}
    }

    internal SessionSource[] SessionSources(long root)
    {
        var active=DateTime.UtcNow.AddSeconds(-90);
        foreach(var pair in sessionSources.Where(p=>p.Value.Seen<active))sessionSources.TryRemove(pair.Key,out _);
        return sessionSources.Values.Where(s=>s.Root==root).Select(s=>s.Source).Concat(LocalSessionSources(root)).DistinctBy(s=>s.Id).ToArray();
    }
    internal SessionSource? FindSessionSource(long root,Guid id)=>SessionSources(root).FirstOrDefault(s=>s.Id==id);
    internal async Task HandleSessionSourcesAsync(HttpContext context,CollabGrant grant)
    {
        if(!grant.Rights.Stream||!grant.Rights.ListenTogether)throw new UnauthorizedAccessException();
        var ct=context.RequestAborted;
        if(HttpMethods.IsPost(context.Request.Method))
        {
            var request=await context.Request.ReadFromJsonAsync<SessionSourcePost>(ct)??throw new ArgumentException("Freigaben fehlen.");
            if(request.HostId==Guid.Empty||string.IsNullOrWhiteSpace(request.Participant)||request.Participant.Length>80||request.Sources.Length>12)throw new ArgumentException("Ungültige Session-Freigaben.");
            using var client=new CollaborationClient(this,tracks,roots,playlists);var prepared=new List<SessionAnnouncement>();
            foreach(var source in request.Sources)
            {
                if(source.Id==Guid.Empty||source.HostId!=request.HostId||source.Name.Length>200||!source.Invitation.Encrypted||source.Kind is not("folder" or "collection"))throw new ArgumentException("Geschützte Session-Freigabe fehlt.");
                CollabConnection peer;
                if(sessionSources.TryGetValue(source.Id,out var existing)&&existing.Grant==grant.Id&&existing.Source.Invitation.Key==source.Invitation.Key&&existing.Source.Invitation.Address==source.Invitation.Address)peer=existing.Peer;
                else peer=await client.OpenSessionSourceAsync(source.Invitation,ct);
                if(peer.Cached?.HostId!=request.HostId||!peer.Cached.Rights.Stream||peer.Cached.Rights.EditPlaylists)throw new UnauthorizedAccessException();
                prepared.Add(new(grant.Id,grant.RootId,DateTime.UtcNow,source with{Participant=request.Participant},peer));
            }
            var retained=prepared.Select(p=>p.Source.Id).ToHashSet();
            foreach(var old in sessionSources.Where(p=>p.Value.Grant==grant.Id&&!retained.Contains(p.Key)))sessionSources.TryRemove(old.Key,out _);
            foreach(var item in prepared)
            {
                if(sessionSources.TryGetValue(item.Source.Id,out var collision)&&collision.Grant!=grant.Id)
                {
                    // Reconnecting the same participant can leave two valid room
                    // invitations. Only an identical source capability in the same
                    // room may be renewed through either invitation.
                    if(collision.Root!=grant.RootId||collision.Source.HostId!=item.Source.HostId||collision.Source.Invitation.Key!=item.Source.Invitation.Key||collision.Source.Invitation.Address!=item.Source.Invitation.Address)throw new UnauthorizedAccessException();
                    sessionSources[item.Source.Id]=item with{Grant=collision.Grant};continue;
                }
                if(sessionSources.Count>=128&&!sessionSources.ContainsKey(item.Source.Id))throw new ArgumentException("Zu viele Session-Freigaben.");sessionSources[item.Source.Id]=item;
            }
        }
        else if(!HttpMethods.IsGet(context.Request.Method)){context.Response.StatusCode=405;return;}
        await RenewSessionSourcesAsync(grant.RootId,ct);await context.Response.WriteAsJsonAsync(SessionSources(grant.RootId),ct);
    }
    internal async Task<CollabConnection> SessionSourcePeerAsync(long roomRoot,Guid source,CancellationToken ct)
    {
        var descriptor=FindSessionSource(roomRoot,source)??throw new KeyNotFoundException("Session-Freigabe nicht mehr verfügbar.");
        if(sessionSources.TryGetValue(source,out var announced))return announced.Peer;
        using var client=new CollaborationClient(this,tracks,roots,playlists);return await client.OpenSessionSourceAsync(descriptor.Invitation,ct);
    }
    internal async Task<long> PrepareSessionRoomTrackAsync(long root,Guid source,long remoteId,CancellationToken ct)
    {
        var saved=await ReadAsync(ct);var own=LocalSessionSources(root).FirstOrDefault(s=>s.Id==source&&s.HostId==saved.HostId);
        if(own!=null)
        {
            var ownGrant=saved.Grants.FirstOrDefault(g=>g.KeyHash==Hash(own.Invitation.Key)&&g.ExpiresUtc>DateTime.UtcNow&&g.Rights.Stream)??throw new UnauthorizedAccessException();
            var ownTarget=await NativeGrant(ct,root);await PrepareWebRoomTrackAsync(ownGrant,ownTarget,remoteId,ct);sessionAliases[(source,remoteId)]=remoteId;return remoteId;
        }
        var peer=await SessionSourcePeerAsync(root,source,ct);using var client=new CollaborationClient(this,tracks,roots,playlists);
        var catalog=await client.CatalogAsync(peer,ct);if(!catalog.Rights.Download)throw new UnauthorizedAccessException("Freigabe erlaubt keine Übernahme in den Raumcache.");
        var remote=await client.TrackAsync(peer,remoteId,ct);var clean=remote.ToLocal();
        foreach(var field in taggedFields)field.Property.SetValue(clean,false);
        var directory=Path.Combine(WebStateDirectory,"session-media",source.ToString("N"));Directory.CreateDirectory(directory);await roots.MarkSessionCacheAsync((await roots.AddOrGetAsync(directory,"Session-Zwischenspeicher",ct)).Id,ct);
        var local=await client.ImportTrackAsync(peer,catalog,CollabTrack.From(clean) with{Id=remote.Id,ContentHash=remote.ContentHash},directory,ct,forPlayback:true);
        sessionAliases[(source,remoteId)]=local.Id;
        var current=await ReadAsync(ct);if(current.FileHashes.TryGetValue(local.Id,out var hash))await tracks.SetContentHashAsync([local.Id],hash,ct);
        var localRoot=(await roots.GetAllAsync(ct)).First(r=>r.Id==local.LibraryRootId);var path=Path.GetDirectoryName(Path.Combine(localRoot.Path,local.RelativePath))!;
        var sourceGrant=sessionTrackGrants.GetOrAdd(local.Id,_=>new(Guid.NewGuid(),"Session-Stream",SourceId("session-cache:"+path),"",new(true),DateTime.MaxValue,Source:new(LibraryTargetKind.Directory,"Session-Stream",Path:path)));
        var target=await NativeGrant(ct,root);await PrepareWebRoomTrackAsync(sourceGrant,target,local.Id,ct);return local.Id;
    }
    private async Task<Track?> ContinueSessionSourceAsync(Room room,CollabGrant target,RoomSource origin,CancellationToken ct)
    {
        if(origin.SessionSourceId is not {} source||FindSessionSource(target.RootId,source)==null){origin.Exhausted=true;return null;}
        try
        {
            var peer=await SessionSourcePeerAsync(target.RootId,source,ct);using var client=new CollaborationClient(this,tracks,roots,playlists);
            var catalog=await client.CatalogAsync(peer,ct);var node=origin.Node==0?catalog.RootId:origin.Node;
            async Task<CollabPage> Page(int offset){using var response=await client.ForwardSessionAsync(peer,$"tracks?node={node}&offset={offset}&search={Uri.EscapeDataString(origin.Search)}&options={Uri.EscapeDataString(origin.Options??"")}",HttpMethod.Get,null,null,ct);return System.Text.Json.JsonSerializer.Deserialize<CollabPage>(await response.Content.ReadAsStringAsync(ct),new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))??throw new IOException("Quellenliste fehlt.");}
            var first=await Page(0);var total=first.Total;if(total==0){origin.Exhausted=true;return null;}
            if(origin.Offset<0){origin.Offset=total;for(var offset=0;offset<total;offset+=200){var page=offset==0?first:await Page(offset);var index=Array.FindIndex(page.Tracks,t=>t.Id==origin.Start);if(index>=0){origin.Offset=offset+index+1;break;}}}
            var previous=room.Index>=0&&room.Index<room.Queue.Count?await tracks.GetByIdAsync(room.Queue[room.Index].TrackId,ct):room.LastAudible;
            for(var remaining=total;remaining>0;remaining--)
            {
                var offset=room.Mode=="shuffle"?Random.Shared.Next(total):origin.Offset++;if(offset>=total){origin.Exhausted=true;return null;}
                var candidate=(await Page(offset)).Tracks.FirstOrDefault();if(candidate==null||!origin.Played.Add(candidate.Id))continue;
                var comparable=candidate.ToLocal();comparable.Id=0;if(PlaybackIdentity.Same(previous,comparable)||!room.Preferences.Matches(comparable)||RecentlyAudible(room,comparable,origin))continue;
                return await tracks.GetByIdAsync(await PrepareSessionRoomTrackAsync(target.RootId,source,candidate.Id,ct),ct);
            }
        }
        catch(Exception ex) when(ex is IOException or HttpRequestException or UnauthorizedAccessException){room.MixError="Session-Quelle nicht erreichbar: "+ex.Message;}
        origin.Exhausted=true;return null;
    }
}
