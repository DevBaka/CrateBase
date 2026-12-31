using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cratebase.Core.Abstractions;
using Cratebase.Core.Models;
using Microsoft.AspNetCore.Http;
namespace Cratebase.Server;

/// <summary>Collection-scoped capabilities, separate from the owner's mobile API key.</summary>
public sealed partial class Collaboration(IWorkspaceStateStore state,ITrackRepository tracks,ILibraryRootRepository roots,IPlaylistRepository playlists,ILibraryQuery query,string? cacheDirectory=null)
{
    public CollabOfflineStore Offline {get;}=new(cacheDirectory??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","collab-cache"));
    public const string StateKey="collaboration-v1";
    public const string RightsNotice="Teile nur Musik, für die du die nötigen Rechte oder eine ausdrückliche Erlaubnis hast. Free Releases, Bootlegs und DJ-Pool-Mitgliedschaften erlauben die Weitergabe nicht automatisch. Beachte die Lizenzbedingungen und das Recht deines Landes.";
    private readonly SemaphoreSlim gate=new(1,1);
    public async Task<CollabState> ReadAsync(CancellationToken ct=default)=>JsonSerializer.Deserialize<CollabState>(await state.ReadAsync(StateKey,ct)??"{}")??new();
    public async Task ChangeAsync(Action<CollabState> edit,CancellationToken ct=default)
    {
        await gate.WaitAsync(ct);try {var current=await ReadAsync(ct);edit(current);if(current.Audit.Count>1000)current.Audit.RemoveRange(0,current.Audit.Count-1000);await state.WriteAsync(StateKey,JsonSerializer.Serialize(current),ct);ReverseRegistryChanged?.Invoke(current);}finally{gate.Release();}
    }
    public async Task<CollabCollection> CreateAsync(string name,CancellationToken ct=default)
    {
        ValidateName(name);var node=await playlists.CreateAsync(name.Trim(),PlaylistNodeType.Folder,null,ct);
        try {await playlists.CreateAsync("Eingang",PlaylistNodeType.Playlist,node.Id,ct);var collection=new CollabCollection(Guid.NewGuid(),name.Trim(),node.Id);await ChangeAsync(s=>s.Collections.Add(collection),ct);return collection;}
        catch {await playlists.DeleteAsync(node.Id,CancellationToken.None);throw;}
    }
    public async Task<string> InviteAsync(long rootId,string label,CollabRights rights,DateTime expires,bool rightsConfirmed,CancellationToken ct=default,bool encrypted=false)
    {
        if(!rightsConfirmed)throw new ArgumentException("Freigabe der Rechte muss bestätigt werden.");
        ValidateName(label);if(expires<=DateTime.UtcNow||expires>DateTime.UtcNow.AddYears(1))throw new ArgumentException("Einladung muss 1 Minute bis 1 Jahr gültig sein.");
        if(rootId==0&&rights.EditPlaylists)throw new ArgumentException("Die gesamte Collection kann angesehen, gestreamt und übernommen werden. Für gemeinsame Playlist-Bearbeitung bitte eine konkrete Collection oder Gruppe freigeben.");
        if(rootId!=0&&!(await playlists.GetAllNodesAsync(ct)).Any(n=>n.Id==rootId))throw new KeyNotFoundException("Freigabequelle fehlt.");
        var secret=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        if(rights.ListenTogether&&!rights.Stream)throw new ArgumentException("Gemeinsames Hören benötigt Streaming-Recht.");
        await ChangeAsync(s=>s.Grants.Add(new(Guid.NewGuid(),label.Trim(),rootId,Hash(secret),rights,expires,encrypted?Convert.ToBase64String(CollabEncryption.Key(secret)):null)),ct);return secret;
    }
    public Task RevokeAsync(Guid id,CancellationToken ct=default)=>ChangeAsync(s=>s.Grants.RemoveAll(g=>g.Id==id),ct);
    public Task UpdateRightsAsync(Guid id,CollabRights rights,CancellationToken ct=default,string? label=null)=>ChangeAsync(s=>
    {
        if(label!=null)ValidateName(label);var index=s.Grants.FindIndex(g=>g.Id==id);if(index<0)throw new KeyNotFoundException("Einladung fehlt.");var grant=s.Grants[index];
        if(rights.EditPlaylists&&(grant.Source!=null||!s.Collections.Any(c=>c.RootId==grant.RootId&&c.Shared)))throw new ArgumentException("Nur gemeinsame Collections können zum Bearbeiten freigegeben werden.");
        if(rights.ListenTogether&&!rights.Stream)throw new ArgumentException("Gemeinsam hören benötigt Streaming.");s.Grants[index]=grant with{Rights=rights,Label=label?.Trim()??grant.Label};
    },ct);
    public async Task InitializeImportedFlagsAsync(Track track,CancellationToken ct=default)
    {
        foreach(var flag in new[]{("club",track.ClubReady),("extended",track.Extended),("intro",track.Intro),("trash",track.Trash),("banger",track.Banger),("chill",track.Chill),("ok",track.Ok),("melodic",track.Melodic),("abriss",track.Abriss),("kinky",track.Kinky),("goodvibes",track.GoodVibes),("depressed",track.Depressed),("remixbootleg",track.RemixBootleg),("party",track.Party),("classic",track.Classic),("dark",track.Dark),("uplifting",track.Uplifting),("oldschool",track.Oldschool),("love",track.Love),("sadlove",track.Sadlove),("funny",track.Funny),("custom1",track.Custom1),("custom2",track.Custom2),("custom3",track.Custom3),("custom4",track.Custom4),("custom5",track.Custom5),("custom6",track.Custom6),("happylove",track.Happylove),("remixrap",track.Remixrap),("remixmetal",track.Remixmetal),("remixpop",track.Remixpop),("remixothers",track.Remixothers),("remixschlager",track.Remixschlager)})
            if(flag.Item2)await query.SetFlagAsync([track.Id],flag.Item1,true,ct);
    }
    public async Task QueryFlagAsync(long id,string field,bool value,CancellationToken ct=default){await query.SetFlagAsync([id],field,value,ct);await EnsureTaggedMembershipAsync(id,field,value,ct);}
    private static CollabTrack SharedDto(Track track,CollabState state)=>CollabTrack.From(track) with{ContentHash=state.FileHashes.GetValueOrDefault(track.Id)};
    internal static string Hash(string text)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    public static void ValidateName(string? name){if(string.IsNullOrWhiteSpace(name)||name.Length>200)throw new ArgumentException("Name muss 1–200 Zeichen enthalten.");}
    private async Task<PlaylistNode[]> Scope(long rootId,CancellationToken ct)
    {
        var nodes=await playlists.GetAllNodesAsync(ct);
        if(rootId==0)return new[]{new PlaylistNode{Id=0,Name="Gesamte Collection",NodeType=PlaylistNodeType.Folder}}.Concat(nodes.Select(n=>new PlaylistNode{Id=n.Id,ParentId=n.ParentId??0,Name=n.Name,NodeType=n.NodeType})).ToArray();
        if(!nodes.Any(n=>n.Id==rootId))throw new KeyNotFoundException("Freigabequelle existiert nicht mehr.");
        var selected=new HashSet<long>{rootId};bool changed;
        do{changed=false;foreach(var node in nodes)if(node.ParentId is {} parent&&selected.Contains(parent))changed|=selected.Add(node.Id);}while(changed);
        return nodes.Where(n=>selected.Contains(n.Id)).ToArray();
    }
    private async Task<LibraryTarget> Source(long id,PlaylistNode[] scope,CancellationToken ct)
    {
        var node=scope.FirstOrDefault(n=>n.Id==id)??throw new UnauthorizedAccessException();
        if(id>=VirtualSourceMinimum&&virtualSources.TryGetValue(id,out var external))return external;
        if(id==0)return new(LibraryTargetKind.Collection,node.Name);
        var kind=node.NodeType==PlaylistNodeType.Playlist?LibraryTargetKind.Playlist:LibraryTargetKind.PlaylistFolder;
        if(node.Id==await playlists.EnsureClubRootAsync(ct))kind=LibraryTargetKind.ClubCollection;
        var traktor=scope.Any(n=>n.Id>=VirtualSourceMinimum&&virtualSources.TryGetValue(n.Id,out var target)&&target.Kind==LibraryTargetKind.TraktorCollection);
        return new(kind,node.Name,id,TraktorOnly:traktor);
    }
    private async Task<Track> SharedTrack(long id,CollabGrant grant,PlaylistNode[] scope,CancellationToken ct)
    {
        // Match ID through the scoped DB query rather than trusting a global track ID.
        var source=await Source(grant.RootId,scope,ct);
        if(!await query.ContainsAsync(source,id,ct))throw new KeyNotFoundException("Track nicht in der Freigabe.");
        var track=(source.Kind==LibraryTargetKind.PersonalCollection?(await query.QueryAsync(new(source,TrackId:id),ct)).FirstOrDefault():await tracks.GetByIdAsync(id,ct))??throw new KeyNotFoundException("Track fehlt.");
        if(source.Kind==LibraryTargetKind.Directory)
        {
            var root=(await roots.GetAllAsync(ct)).First(r=>r.Id==track.LibraryRootId);var actual=LibraryServer.ContainedPath(root.Path,track.RelativePath);
            _=LibraryServer.ContainedPath(source.Path!,Path.GetRelativePath(source.Path!,actual));
        }
        return track;
    }
    public async Task HandleAsync(HttpContext context,StreamCache cache,ServerSettings settings,Func<CancellationToken,Task<string>> revision,Action changed)
    {
        if(context.Request.Path.StartsWithSegments("/api/collab/v1/sealed")){await HandleEncryptedAsync(context,cache,settings,revision,changed);return;}
        var ct=context.RequestAborted;var authorization=context.Request.Headers.Authorization.ToString();
        var current=await ReadAsync(ct);
        var secret=authorization.StartsWith("Bearer ",StringComparison.Ordinal)?authorization[7..]:"";
        var digest=Encoding.ASCII.GetBytes(Hash(secret));
        var grant=current.Grants.FirstOrDefault(g=>g.ExpiresUtc>DateTime.UtcNow&&CryptographicOperations.FixedTimeEquals(digest,Encoding.ASCII.GetBytes(g.KeyHash)));
        if(secret.Length!=64||grant==null){context.Response.StatusCode=401;return;}
        if(context.Request.Query["background"]=="1")context.Response.Body=new PacedStream(context.Response.Body,UploadBudget,writing:true);
        if(grant.TransportKey!=null&&!context.Items.ContainsKey("collab-sealed")){context.Response.StatusCode=403;return;}
        var route=context.Request.Path.Value??"";
        if(route.StartsWith("/api/collab/v1/file/",StringComparison.Ordinal)&&context.Request.Query["interactive"]!="1"&&context.Request.Query["background"]!="1")context.Response.Body=new PacedStream(context.Response.Body,UploadBudget,writing:true);
        if(route is "/api/collab/v1/own-profile/pair" or "/api/collab/v1/own-profile/sync" or "/api/collab/v1/own-profile/labels" or "/api/collab/v1/own-profile/disconnect" or "/api/collab/v1/own-profile/resolve"){await HandleOwnProfileAsync(context,grant,changed);return;}
        if(current.OwnProfileGrants.ContainsKey(grant.Id))throw new UnauthorizedAccessException();
        var scope=await AccessScopeAsync(grant,ct);
        if(route=="/api/collab/v1/find-track"&&HttpMethods.IsGet(context.Request.Method)){await FindTrackByHash(context,grant,scope,ct);return;}
        if(HttpMethods.IsGet(context.Request.Method)&&route=="/api/collab/v1/automix-wave"){await HandleMixWaveAsync(context,grant,scope);return;}
        if(HttpMethods.IsGet(context.Request.Method)&&route=="/api/collab/v1/room-radio-clock"){await HandleRadioClockAsync(context,grant);return;}
        if(HttpMethods.IsGet(context.Request.Method)&&route.StartsWith("/api/collab/v1/room-radio/",StringComparison.Ordinal)){await HandleRadioAsync(context,grant,cache,settings,route["/api/collab/v1/room-radio/".Length..]);return;}
        if(route.StartsWith("/api/collab/v1/session-source/",StringComparison.Ordinal)){var tail=route["/api/collab/v1/session-source/".Length..];var split=tail.IndexOf('/');if(split<=0||!Guid.TryParse(tail[..split],out var sourceId))throw new ArgumentException("Session-Quelle fehlt.");await HandleSessionProxyAsync(context,grant,sourceId,tail[(split+1)..],settings,changed);return;}
        if(route=="/api/collab/v1/pair"){await HandlePairAsync(context,grant);return;}
        if(route=="/api/collab/v1/session-sources"){await HandleSessionSourcesAsync(context,grant);return;}
        if(route=="/api/collab/v1/reverse-share"){await HandleReverseShareAsync(context,grant);return;}
        if(route=="/api/collab/v1/session-add"){await HandleSessionQueueAsync(context,grant,cache,settings);return;}
        if(route=="/api/collab/v1/track-tools"){await HandleTrackToolsAsync(context,grant,scope,settings,changed);return;}
        if(route is "/api/collab/v1/collection-export" or "/api/collab/v1/collection-export/file"){await HandleArchiveAsync(context,grant);return;}
        if(route=="/api/collab/v1/listening-history"){await HandleListeningHistoryAsync(context,grant,scope,changed);return;}
        if(route=="/api/collab/v1/presence"){await HandlePresenceAsync(context,grant);return;}
        if(route=="/api/collab/v1/room-link"){await HandleLinkAsync(context,grant,settings,cache,changed);return;}
        if(route=="/api/collab/v1/discovery"){await HandleDiscoveryAsync(context,grant,settings,cache,changed);return;}
        if(HttpMethods.IsGet(context.Request.Method)&&(route=="/api/collab/v1/automix"||route.StartsWith("/api/collab/v1/room-mix/",StringComparison.Ordinal)||route.StartsWith("/api/collab/v1/mix-preview/",StringComparison.Ordinal))){await HandleAutomixAsync(context,grant,scope,cache,settings);return;}
        if(route=="/api/collab/v1/room"){await HandleRoomAsync(context,grant,scope,cache,settings);return;}
        if(route=="/api/collab/v1/reviews"||route=="/api/collab/v1/feed"){await HandleReviewsAsync(context,grant,scope,changed);return;}
        if(route=="/api/collab/v1/review-snapshot"&&HttpMethods.IsGet(context.Request.Method))
        {
            var offset=int.TryParse(context.Request.Query["offset"],out var value)&&value>=0?value:0;var all=current.SharedReviews.Where(r=>r.RootId==grant.RootId).OrderBy(r=>r.AuthorId).ThenBy(r=>r.TrackId).ToArray();
            var reviewVersion=all.Length+":"+(all.Select(r=>r.UpdatedUtc.Ticks).DefaultIfEmpty().Max());
            if(offset==0&&context.Request.Query["revision"]==reviewVersion){await context.Response.WriteAsJsonAsync(new CollabReviewPage([],all.Length,reviewVersion,true),ct);return;}
            var page=new List<CollabReview>();foreach(var review in all.Skip(offset).Take(200)){try{await SharedTrack(review.TrackId,grant,scope,ct);page.Add(review);}catch(KeyNotFoundException){}}
            await context.Response.WriteAsJsonAsync(new CollabReviewPage(page.ToArray(),all.Length,reviewVersion),ct);return;
        }
        if(route.StartsWith("/api/collab/v1/track/",StringComparison.Ordinal)&&HttpMethods.IsGet(context.Request.Method)&&long.TryParse(route.Split('/')[^1],out var singleId))
        {await context.Response.WriteAsJsonAsync(SharedDto(await SharedTrack(singleId,grant,scope,ct),current),ct);return;}
        if(route.StartsWith("/api/collab/v1/hash/",StringComparison.Ordinal)&&HttpMethods.IsGet(context.Request.Method)&&long.TryParse(route.Split('/')[^1],out var hashId))
        {
            if(!grant.Rights.Download)throw new UnauthorizedAccessException();var source=await SharedTrack(hashId,grant,scope,ct);var root=(await roots.GetAllAsync(ct)).First(r=>r.Id==source.LibraryRootId);
            await using var input=File.OpenRead(LibraryServer.ContainedPath(root.Path,source.RelativePath));var hash=Convert.ToHexString(await SHA256.HashDataAsync(input,ct));
            await ChangeAsync(s=>s.FileHashes[hashId]=hash,ct);await context.Response.WriteAsJsonAsync(CollabTrack.From(source) with{ContentHash=hash},ct);return;
        }
        if(route.StartsWith("/api/collab/v1/operations/",StringComparison.Ordinal)&&HttpMethods.IsGet(context.Request.Method)&&Guid.TryParse(route.Split('/')[^1],out var operationId))
        {
            var result=await playlists.SharedOperationAsync(grant.RootId,grant.Id,operationId,ct);
            if(result==null)context.Response.StatusCode=404;else await context.Response.WriteAsJsonAsync(new{nodeId=result},ct);return;
        }
        if(route=="/api/collab/v1/catalog"&&HttpMethods.IsGet(context.Request.Method))
        {
            var before=await revision(ct);scope=await AccessScopeAsync(grant,ct);
            var after=await revision(ct);
            if(before!=after&&grant.Source?.Kind!=LibraryTargetKind.Directory){context.Response.StatusCode=409;return;}
            if(grant.Source?.Kind==LibraryTargetKind.Directory)before=after;
            var root=scope.First(n=>n.Id==grant.RootId);
            var dynamicRoot=grant.Source!=null||grant.RootId==0||grant.RootId==await playlists.EnsureClubRootAsync(ct);
            await context.Response.WriteAsJsonAsync(new CollabCatalog(current.HostId,root.Name,before,grant.RootId,grant.Rights,scope.Select(n=>new CollabNode(n.Id,n.Id==grant.RootId?null:n.ParentId,n.Name,n.NodeType==PlaylistNodeType.Folder)).ToArray(),dynamicRoot,1,grant.Id,grant.Source?.Kind==LibraryTargetKind.Directory?"folder":"collection",ParticipantName,grant.Source?.Kind==LibraryTargetKind.Directory?grant.Source.Path:null),ct);return;
        }
        if(route=="/api/collab/v1/snapshot"&&HttpMethods.IsGet(context.Request.Method))
        {
            context.Response.ContentType="application/x-cratebase-snapshot";
            var source=await Source(grant.RootId,scope,ct);var dynamicRoot=grant.Source!=null||source.Kind is LibraryTargetKind.Collection or LibraryTargetKind.ClubCollection;
            var permitted=scope.Select(n=>n.Id).ToHashSet();var rootMap=grant.Source?.Kind==LibraryTargetKind.Directory?(await roots.GetAllAsync(ct)).ToDictionary(r=>r.Id):null;
            long trackCount=0,memberCount=0;
            await foreach(var batch in query.ReadSharedSnapshotAsync(source,ct))
            {
                if(batch.Nodes is {} nodes)
                {
                    var catalogNodes=(grant.Source!=null?scope:nodes).Select(n=>new CollabNode(n.Id,n.Id==grant.RootId?null:grant.RootId==0?n.ParentId??0:n.ParentId,n.Name,n.NodeType==PlaylistNodeType.Folder)).ToArray();
                    if(grant.RootId==0)catalogNodes=[new(0,null,"Gesamte Collection",true),..catalogNodes];
                    var catalog=new CollabCatalog(current.HostId,source.Name,batch.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture),grant.RootId,grant.Rights,catalogNodes,dynamicRoot,1,grant.Id,source.Kind==LibraryTargetKind.Directory?"folder":"collection",ParticipantName,source.Kind==LibraryTargetKind.Directory?source.Path:null);
                    await CollabSnapshotProtocol.WriteAsync(context.Response.Body,new("catalog",Catalog:catalog),ct);
                }
                if(batch.Tracks is {} tracksBatch)
                {
                    await CollabSnapshotProtocol.WriteAsync(context.Response.Body,new("tracks",Tracks:tracksBatch.Select(t=>SharedDto(t,current)).ToArray()),ct);
                    if(dynamicRoot)
                    {var membership=tracksBatch.Select((t,i)=>new SharedLibraryMember(grant.RootId,t.Id,checked((int)trackCount+i))).ToArray();await CollabSnapshotProtocol.WriteAsync(context.Response.Body,new("members",Members:membership),ct);memberCount+=membership.Length;}
                    if(rootMap!=null)
                    {
                        var locations=new List<SharedLibraryMember>();
                        foreach(var track in tracksBatch)
                        {
                            if(!rootMap.TryGetValue(track.LibraryRootId,out var trackRoot))continue;var path=Path.GetDirectoryName(Path.GetFullPath(Path.Combine(trackRoot.Path,track.RelativePath)));
                            var node=scope.FirstOrDefault(n=>n.Id!=grant.RootId&&virtualSources.TryGetValue(n.Id,out var folder)&&string.Equals(folder.Path,path,StringComparison.OrdinalIgnoreCase));
                            if(node!=null)locations.Add(new(node.Id,track.Id,checked((int)trackCount)));
                        }
                        if(locations.Count>0){await CollabSnapshotProtocol.WriteAsync(context.Response.Body,new("members",Members:locations.ToArray()),ct);memberCount+=locations.Count;}
                    }
                    trackCount+=tracksBatch.Length;
                }
                if(batch.Members is {} members){members=members.Where(m=>permitted.Contains(m.NodeId)).ToArray();if(members.Length>0){await CollabSnapshotProtocol.WriteAsync(context.Response.Body,new("members",Members:members),ct);memberCount+=members.Length;}}
            }
            await CollabSnapshotProtocol.WriteAsync(context.Response.Body,new("complete",TrackCount:trackCount,MemberCount:memberCount),ct);return;
        }
        if(route=="/api/collab/v1/metadata"&&HttpMethods.IsGet(context.Request.Method))
        {await context.Response.WriteAsJsonAsync(TrackMetadata.Fields.Select(f=>new{f.Key,f.Label,f.Kind,Operators=TrackMetadata.Operators(f.Kind).Select(op=>new{Value=op,Label=TrackMetadata.Label(op)})}),ct);return;}
        if(route=="/api/collab/v1/tracks"&&HttpMethods.IsGet(context.Request.Method))
        {
            var node=long.TryParse(context.Request.Query["node"],out var n)?n:grant.RootId;
            var offset=int.TryParse(context.Request.Query["offset"],out var o)&&o>=0?o:0;
            var source=await Source(node,scope,ct);var search=context.Request.Query["search"].ToString();if(search.Length>256)throw new ArgumentException("Suchtext zu lang.");
            var request=BrowserQuery(new TrackQuery(source,search,Limit:200,Offset:offset),context.Request.Query["options"]);
            var expected=context.Request.Headers.IfMatch.ToString();
            if(expected.Length>0&&expected!=await revision(ct)){context.Response.StatusCode=409;return;}
            var page=new CollabPage((await query.QueryAsync(request,ct)).Select(t=>SharedDto(t,current)).ToArray(),(await query.TotalsAsync(request,ct)).Count);
            if(expected.Length>0&&expected!=await revision(ct)){context.Response.StatusCode=409;return;}
            await context.Response.WriteAsJsonAsync(page,ct);return;
        }
        var stream=route.StartsWith("/api/collab/v1/stream/",StringComparison.Ordinal);var file=route.StartsWith("/api/collab/v1/file/",StringComparison.Ordinal);
        if((stream||file)&&HttpMethods.IsGet(context.Request.Method)&&long.TryParse(route.Split('/')[^1],out var trackId))
        {
            if(file?!grant.Rights.Download:!grant.Rights.Stream)throw new UnauthorizedAccessException();
            var track=stream?await ListeningTrack(trackId,grant,scope,ct):await SharedTrack(trackId,grant,scope,ct);var root=(await roots.GetAllAsync(ct)).First(r=>r.Id==track.LibraryRootId);
            var path=LibraryServer.ContainedPath(root.Path,track.RelativePath);
            if(!File.Exists(path)){await tracks.SetFileAvailabilityAsync(track.Id,false,ct);throw new FileNotFoundException("Datei nicht erreichbar.");}
            if(stream){var bitrate=int.TryParse(context.Request.Query["bitrate"],out var b)?b:160;path=await cache.PrepareAsync(path,bitrate,settings,ct);}
            var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
            try
            {
                if(file){context.Response.Headers["X-Cratebase-Sha256"]=Convert.ToHexString(await SHA256.HashDataAsync(input,ct));input.Position=0;}
                await Results.File(input,stream?"audio/mpeg":"application/octet-stream",enableRangeProcessing:true).ExecuteAsync(context);
            }
            catch {await input.DisposeAsync();throw;}
            return;
        }
        if(route=="/api/collab/v1/playlists"&&HttpMethods.IsPost(context.Request.Method))
        {
            if(!grant.Rights.EditPlaylists||grant.RootId==0)throw new UnauthorizedAccessException();
            var edit=await context.Request.ReadFromJsonAsync<CollabEdit>(ct)??throw new ArgumentException("Aktion fehlt.");
            await gate.WaitAsync(ct);
            try
            {
                if(!long.TryParse(context.Request.Headers.IfMatch.ToString(),System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out var expected)||expected<1){context.Response.StatusCode=409;return;}
                // Revocation and hierarchy may change while waiting for another writer.
                current=await ReadAsync(ct);if(!current.Grants.Any(g=>g.Id==grant.Id&&g.ExpiresUtc>DateTime.UtcNow)){context.Response.StatusCode=401;return;}
                Guid? operation=null;var operationHeader=context.Request.Headers["X-Cratebase-Operation"].ToString();
                if(operationHeader.Length>0){if(!Guid.TryParse(operationHeader,out var parsed))throw new ArgumentException("Ungültige Operations-ID.");operation=parsed;}
                var payloadHash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(edit))));
                var changedId=await playlists.ApplySharedEditAsync(grant.RootId,expected,new(edit.Action,edit.Id,edit.ParentId,edit.Name,edit.Folder,edit.TrackIds,grant.Label,operation,grant.Id,payloadHash),ct);
                changed();await context.Response.WriteAsJsonAsync(new{ok=true,nodeId=changedId},ct);
            }
            finally{gate.Release();}
            return;
        }
        context.Response.StatusCode=404;
    }
}
