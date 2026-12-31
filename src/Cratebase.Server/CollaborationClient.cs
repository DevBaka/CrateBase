using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Cratebase.Core.Abstractions;
using Cratebase.Core.Models;
namespace Cratebase.Server;

/// <summary>Direct HTTPS peer connection; redirects cannot forward capability keys.</summary>
public sealed partial class CollaborationClient(Collaboration store,ITrackRepository tracks,ILibraryRootRepository roots,IPlaylistRepository playlists,HttpMessageHandler? transport=null) : IDisposable
{
    private readonly HttpClient http=new(transport??new SocketsHttpHandler {AllowAutoRedirect=false,ConnectTimeout=TimeSpan.FromSeconds(15)}){Timeout=Timeout.InfiniteTimeSpan};
    public static string NormalizeAddress(string address,bool allowHttp)
    {
        if(Uri.TryCreate(address,UriKind.Absolute,out var peer)&&peer.Scheme=="cratebase+peer"&&System.Text.RegularExpressions.Regex.IsMatch(peer.Host,"^cb-[a-f0-9]{32}$")&&peer.UserInfo.Length==0&&peer.Query.Length==0&&peer.Fragment.Length==0&&peer.AbsolutePath=="/")return peer.AbsoluteUri;
        if(!Uri.TryCreate(address,UriKind.Absolute,out var uri)||uri.UserInfo.Length>0||uri.Query.Length>0||uri.Fragment.Length>0||!(uri.Scheme=="https"||uri.Scheme=="http"&&allowHttp))
            throw new ArgumentException("HTTPS-Adresse ohne Zugangsdaten/Parameter erforderlich. HTTP nur nach bewusster Freigabe, z. B. im VPN.");
        return uri.AbsoluteUri.TrimEnd('/')+"/";
    }
    private static void Check(HttpResponseMessage response)
    {
        if(response.StatusCode==HttpStatusCode.Conflict)throw new SharedEditConflictException();
        if(response.StatusCode==HttpStatusCode.Unauthorized)throw new UnauthorizedAccessException("Einladung abgelaufen, widerrufen oder ungültig.");
        if(response.StatusCode==HttpStatusCode.Forbidden)throw new UnauthorizedAccessException("Diese Einladung erlaubt die Aktion nicht.");
        response.EnsureSuccessStatusCode();
    }
    private static async Task<T> Metadata<T>(HttpResponseMessage response,CancellationToken ct)
    {
        const int maximum=16*1024*1024;
        if(response.Content.Headers.ContentLength>maximum)throw new IOException("Peer-Metadaten überschreiten das Größenlimit.");
        await using var input=await response.Content.ReadAsStreamAsync(ct);using var buffer=new MemoryStream();var chunk=new byte[65536];int read;
        while((read=await input.ReadAsync(chunk,ct))>0){if(buffer.Length+read>maximum)throw new IOException("Peer-Metadaten überschreiten das Größenlimit.");buffer.Write(chunk,0,read);}
        buffer.Position=0;return await JsonSerializer.DeserializeAsync<T>(buffer,new JsonSerializerOptions(JsonSerializerDefaults.Web),ct)??throw new IOException("Leere Peer-Antwort.");
    }
    private static void ValidateCatalog(CollabCatalog catalog)
    {
        if(catalog.HostId==Guid.Empty||catalog.Rights==null||catalog.Nodes==null||catalog.Nodes.Length is <1 or >16384||string.IsNullOrWhiteSpace(catalog.Revision)||catalog.Revision.Length>100)throw new IOException("Ungültiger Peer-Katalog.");
        var map=new Dictionary<long,CollabNode>();
        foreach(var node in catalog.Nodes)if(node.Id<0||node.Id==0&&catalog.RootId!=0||string.IsNullOrWhiteSpace(node.Name)||node.Name.Length>1024||!map.TryAdd(node.Id,node))throw new IOException("Ungültige Playlist-Identitäten.");
        if(!map.TryGetValue(catalog.RootId,out var root)||root.ParentId!=null)throw new IOException("Freigabewurzel fehlt.");
        foreach(var node in catalog.Nodes)
        {
            var current=node;var seen=new HashSet<long>();
            while(current.Id!=root.Id)
            {
                if(!seen.Add(current.Id)||seen.Count>256||current.ParentId is not {} parent||!map.TryGetValue(parent,out var next)||!next.Folder)throw new IOException("Ungültige Playlist-Hierarchie.");
                current=next;
            }
        }
    }
    private async Task<HttpResponseMessage> Send(CollabConnection peer,string route,CancellationToken ct,HttpMethod? method=null,object? body=null,string? revision=null,Guid? operation=null,bool allowMissing=false,string? range=null)
    {
        if(backgroundTransfer.Value>0)route+=(route.Contains('?')?"&":"?")+"background=1";
        if(peer.SessionSourceId is {} source)route="session-source/"+source.ToString("N")+"/"+route;
        var addresses=new[]{peer.Address,peer.AlternateAddress}.Concat(peer.Addresses??[]).Where(a=>!string.IsNullOrWhiteSpace(a)).Select(a=>NormalizeAddress(a!,peer.AllowHttp)).Distinct().Take(16).ToArray();
        for(var index=0;index<addresses.Length;index++)
        {
            if(addresses[index].StartsWith("cratebase+peer:",StringComparison.Ordinal)&&!peer.Encrypted)throw new UnauthorizedAccessException("Internet-P2P benötigt eine geschützte Einladung.");
            if(peer.Encrypted)
            {
                try
                {
                    if(addresses[index].StartsWith("cratebase+peer:",StringComparison.Ordinal)&&!(await store.ReadAsync(ct)).InternetEnabled)throw new HttpRequestException("Öffentliche Internet-Vermittlung ist deaktiviert.");
                    var protectedResponse=await SendEncryptedAsync(peer,addresses[index],route,ct,method,body,revision,operation,range);
                    try{if(!allowMissing||protectedResponse.StatusCode!=HttpStatusCode.NotFound)Check(protectedResponse);return await PaceResponse(protectedResponse,ct);}catch{protectedResponse.Dispose();throw;}
                }
                catch(Exception ex) when(index+1<addresses.Length&&(method==null||method==HttpMethod.Get||operation!=null)&&(ex is HttpRequestException||ex is OperationCanceledException&&!ct.IsCancellationRequested)){continue;}
            }
            using var request=new HttpRequestMessage(method??HttpMethod.Get,new Uri(new Uri(addresses[index]),"api/collab/v1/"+route));
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",peer.Key);
            if(revision!=null)request.Headers.TryAddWithoutValidation("If-Match",revision);
            if(operation!=null)request.Headers.TryAddWithoutValidation("X-Cratebase-Operation",operation.Value.ToString("N"));
            if(range!=null)request.Headers.TryAddWithoutValidation("Range",range);
            if(body!=null)request.Content=JsonContent.Create(body);
            try
            {
                var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
                try{if(!allowMissing||response.StatusCode!=HttpStatusCode.NotFound)Check(response);return await PaceResponse(response,ct);}catch{response.Dispose();throw;}
            }
            catch(Exception ex) when(index+1<addresses.Length&&(method==null||method==HttpMethod.Get||operation!=null)&&(ex is HttpRequestException||ex is OperationCanceledException&&!ct.IsCancellationRequested)){}
        }
        throw new HttpRequestException("Kein erreichbarer Verbindungsweg.");
    }
    public async Task<CollabCatalog> CatalogAsync(CollabConnection peer,CancellationToken ct=default)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(30));
        using var response=await Send(peer,"catalog",deadline.Token);var catalog=await Metadata<CollabCatalog>(response,deadline.Token);ValidateCatalog(catalog);return catalog;
    }
    public async Task<CollabConnection> ConnectAsync(string name,CollabInvitation invitation,bool allowHttp,CancellationToken ct=default)
    {
        if(string.IsNullOrWhiteSpace(name))name=invitation.Name??"Freigabe eines Freundes";
        Collaboration.ValidateName(name);if(invitation.Key.Length!=64||!invitation.Key.All(Uri.IsHexDigit))throw new ArgumentException("Ungültiger Einladungsschlüssel.");
        if(invitation.Addresses?.Length>16)throw new ArgumentException("Zu viele Verbindungswege in der Einladung.");
        allowHttp|=invitation.Encrypted;
        var addresses=new[]{invitation.Address,invitation.AlternateAddress}.Concat(invitation.Addresses??[]).Where(a=>!string.IsNullOrWhiteSpace(a)).Select(a=>NormalizeAddress(a!,allowHttp)).Distinct().Take(16).ToArray();
        if(addresses.Length==0)throw new ArgumentException("Einladung enthält keinen Verbindungsweg.");
        var peer=new CollabConnection(Guid.NewGuid(),name,addresses[0],invitation.Key,allowHttp,AlternateAddress:invitation.AlternateAddress==null?null:NormalizeAddress(invitation.AlternateAddress,allowHttp),Encrypted:invitation.Encrypted,Addresses:addresses);
        var found=await ProbeInvitationAsync(peer,addresses,ct);peer=peer with{Address=found.Address,Cached=found.Catalog};
        var existing=(await store.ReadAsync(ct)).Connections.FirstOrDefault(p=>p.Key==peer.Key&&p.Cached?.HostId==peer.Cached?.HostId);
        if(existing!=null)return existing;
        await store.ChangeAsync(s=>s.Connections.Add(peer),ct);return peer;
    }
    public async Task RefreshAsync(CollabConnection peer,CollabCatalog catalog,CancellationToken ct=default)
    {
        if(peer.Cached?.Revision==catalog.Revision&&peer.Cached?.Name==catalog.Name&&peer.Cached?.Rights==catalog.Rights&&peer.Cached.ViewerId==catalog.ViewerId&&peer.Cached.SourceKind==catalog.SourceKind&&peer.Cached.OwnerName==catalog.OwnerName&&peer.Cached.SourcePathLabel==catalog.SourcePathLabel)return;
        await store.ChangeAsync(s=>{var index=s.Connections.FindIndex(p=>p.Id==peer.Id);if(index>=0)s.Connections[index]=s.Connections[index] with{Cached=catalog};},ct);
    }
    public async Task<CollabPage> PageAsync(CollabConnection peer,long nodeId,int offset=0,string? search=null,CancellationToken ct=default,string? revision=null)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(30));
        using var response=await Send(peer,$"tracks?node={nodeId}&offset={offset}&search={Uri.EscapeDataString(search??"")}",deadline.Token,revision:revision);
        var page=await Metadata<CollabPage>(response,deadline.Token);
        if(page.Tracks==null||page.Tracks.Length>200||page.Total<0||page.Tracks.Any(t=>t.Id<=0||t.Title==null||t.Artist==null||t.Title.Length>4000||t.Artist.Length>4000||t.Format==null||t.Format.Length>32))throw new IOException("Ungültige Peer-Trackliste.");
        return page;
    }
    public async Task<long?> EditAsync(CollabConnection peer,CollabCatalog catalog,CollabEdit edit,CancellationToken ct=default,Guid? operation=null)
    {using var response=await Send(peer,"playlists",ct,HttpMethod.Post,edit,catalog.Revision,operation);return (await Metadata<CollabEditReceipt>(response,ct)).NodeId;}
    private sealed record CollabEditReceipt(long? NodeId);
    public Task<HttpResponseMessage> StreamAsync(CollabConnection peer,long id,int bitrate,CancellationToken ct=default)=>Send(peer,$"stream/{id}?bitrate={bitrate}",ct);
    public Task<HttpResponseMessage> StreamRangeAsync(CollabConnection peer,long id,int bitrate,long offset,CancellationToken ct=default)=>Send(peer,$"stream/{id}?bitrate={bitrate}",ct,range:$"bytes={offset}-");
    public async Task<Track> ImportTrackAsync(CollabConnection peer,CollabCatalog catalog,CollabTrack remote,string directory,CancellationToken ct=default,bool applySelectedTags=false,CollabCollection? sharedCollection=null,bool forPlayback=false)
    {
        using var backgroundCopy=forPlayback?null:BackgroundTransfers();
        if(sharedCollection!=null&&remote.ContentHash==null)
        {using var hashResponse=await Send(peer,"hash/"+remote.Id,ct);remote=remote with{ContentHash=(await Metadata<CollabTrack>(hashResponse,ct)).ContentHash};}
        var identity=catalog.HostId+":"+remote.Id;
        var saved=await store.ReadAsync(ct);
        using(var checkLease=await store.EnterFileSynchronizationAsync(ct))
        {
        if(saved.ImportedTracks.TryGetValue(identity,out var id)&&await tracks.GetByIdAsync(id,ct) is {} existing)
        {
            var root=(await roots.GetAllAsync(ct)).FirstOrDefault(r=>r.Id==existing.LibraryRootId);
            if(root!=null&&(sharedCollection==null||Path.GetFullPath(root.Path).Equals(Path.GetFullPath(directory),StringComparison.OrdinalIgnoreCase))&&(remote.ContentHash==null||saved.FileHashes.GetValueOrDefault(existing.Id)==remote.ContentHash)&&File.Exists(LibraryServer.ContainedPath(root.Path,existing.RelativePath)))
            {if(applySelectedTags)await ApplyImportedTags(existing,remote,ct);return existing;}
        }
        if(sharedCollection!=null&&remote.ContentHash is {Length:64} sharedHash)
        {
            var knownRoots=(await roots.GetAllAsync(ct)).ToDictionary(r=>r.Id);
            foreach(var pair in saved.FileHashes.Where(p=>p.Value.Equals(sharedHash,StringComparison.OrdinalIgnoreCase)))
            {
                var known=await tracks.GetByIdAsync(pair.Key,ct);if(known==null||!knownRoots.TryGetValue(known.LibraryRootId,out var knownRoot)||!Path.GetFullPath(knownRoot.Path).Equals(Path.GetFullPath(directory),StringComparison.OrdinalIgnoreCase))continue;
                var knownPath=LibraryServer.ContainedPath(knownRoot.Path,known.RelativePath);if(!File.Exists(knownPath))continue;
                await using var verify=File.OpenRead(knownPath);if(!Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(verify,ct)).Equals(sharedHash,StringComparison.OrdinalIgnoreCase))continue;
                if(applySelectedTags)await ApplyImportedTags(known,remote,ct);
                await store.ChangeAsync(s=>{s.ImportedTracks[identity]=known.Id;s.SharedFiles[sharedCollection.Id.ToString("N")+":"+sharedHash]=known.Id;},ct);return known;
            }
        }
        }
        if(!Directory.Exists(directory))throw new DirectoryNotFoundException("Zielordner fehlt.");
        var format=remote.Format.ToLowerInvariant().Trim('.');
        if(!new[]{"mp3","flac","wav","aif","aiff","m4a","ogg","opus","aac","wma"}.Contains(format))throw new ArgumentException("Nicht unterstütztes Audioformat: "+format);
        if(remote.Bytes<0||remote.Bytes>20L*1024*1024*1024)throw new ArgumentException("Dateigröße außerhalb des unterstützten Bereichs.");
        var title=string.Concat((remote.Artist+" - "+remote.Title).Select(c=>char.IsControl(c)||Path.GetInvalidFileNameChars().Contains(c)||c is '/' or '\\' or ':'?'_':c));
        title=title[..Math.Min(title.Length,120)].TrimEnd(' ','.');
        var filename=$"track-{title}-{catalog.HostId.ToString("N")[..6]}-{remote.Id}.{format}";
        var targetDirectory=directory;
        if(sharedCollection!=null)
        {
            if(remote.ContentHash==null||remote.ContentHash.Length!=64||!remote.ContentHash.All(Uri.IsHexDigit))throw new IOException("Gemeinsame Datei ist noch nicht für die Synchronisierung vorbereitet.");
            targetDirectory=directory;Directory.CreateDirectory(targetDirectory);
            filename=Collaboration.SafeName(remote.Artist+" - "+remote.Title)+" ["+remote.ContentHash[..12]+"]."+format;
        }
        var destination=LibraryServer.ContainedPath(targetDirectory,filename);
        if(File.Exists(destination))destination=LibraryServer.ContainedPath(targetDirectory,$"track-{Guid.NewGuid():N}.{format}");
        var temporary=LibraryServer.ContainedPath(targetDirectory,$".cratebase-{Guid.NewGuid():N}.part");
        try
        {
            using var response=await Send(peer,"file/"+remote.Id+(forPlayback?"?interactive=1":""),ct);
            var expected=response.Headers.TryGetValues("X-Cratebase-Sha256",out var hashes)?hashes.Single():throw new IOException("Integritätsnachweis fehlt.");
            if(remote.ContentHash!=null&&!remote.ContentHash.Equals(expected,StringComparison.OrdinalIgnoreCase))throw new IOException("Freigegebene Datei wurde seit der Vorbereitung verändert. Besitzer muss sie erneut prüfen.");
            var length=response.Content.Headers.ContentLength;
            if(length is null or <0||length>20L*1024*1024*1024)throw new IOException("Ungültige Dateigröße.");
            await using(var input=await response.Content.ReadAsStreamAsync(ct))
            await using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
            using(var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer=new byte[65536];long copied=0;int count;
                while((count=await input.ReadAsync(buffer,ct))>0)
                {copied+=count;if(copied>length)throw new IOException("Dateigröße überschritten.");hash.AppendData(buffer,0,count);await output.WriteAsync(buffer.AsMemory(0,count),ct);}
                await output.FlushAsync(ct);
                if(copied!=length||!Convert.ToHexString(hash.GetHashAndReset()).Equals(expected,StringComparison.OrdinalIgnoreCase))throw new IOException("Dateiübertragung unvollständig oder Prüfsumme falsch.");
            }
            ct.ThrowIfCancellationRequested();
            using var publishLease=await store.EnterFileSynchronizationAsync(ct);
            if(sharedCollection!=null)directory=(await store.ReadAsync(ct)).Collections.Single(c=>c.Id==sharedCollection.Id).Directory??directory;
            var actualExtension=CollectionFileLayout.Extension(temporary,format);format=actualExtension.TrimStart('.');
            var collision=1;destination=LibraryServer.ContainedPath(directory,CollectionFileLayout.Relative(directory,remote.ToLocal(),actualExtension,collision));
            while(File.Exists(destination))
            {
                await using var check=File.OpenRead(destination);
                if(Convert.ToHexString(await SHA256.HashDataAsync(check,ct)).Equals(expected,StringComparison.OrdinalIgnoreCase))break;
                destination=LibraryServer.ContainedPath(directory,CollectionFileLayout.Relative(directory,remote.ToLocal(),actualExtension,++collision));
            }
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            if(!File.Exists(destination))
            {
                var staged=destination+"."+Guid.NewGuid().ToString("N")+".part";
                try{File.Copy(temporary,staged,false);File.Move(staged,destination,false);}finally{if(File.Exists(staged))File.Delete(staged);}
            }

            var info=new FileInfo(destination);var local=remote.ToLocal();local.Format=format;var libraryRoot=await roots.AddOrGetAsync(directory,"Collab-Import",ct);
            local.LibraryRootId=libraryRoot.Id;local.RelativePath=Path.GetRelativePath(directory,destination).Replace('\\','/');local.FileSizeBytes=info.Length;local.FileModifiedAtUtc=info.LastWriteTimeUtc;
            local.Id=await tracks.UpsertAsync(local,ct);await store.InitializeImportedFlagsAsync(local,ct);await store.ChangeAsync(s=>{s.ImportedTracks[identity]=local.Id;s.FileHashes[local.Id]=expected;if(sharedCollection!=null)s.SharedFiles[sharedCollection.Id.ToString("N")+":"+expected]=local.Id;},ct);await tracks.SetContentHashAsync([local.Id],expected,ct);await store.ApplyKnownOwnProfileFlagsAsync(local.Id,expected,ct);return local;
        }
        finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
    public async Task<CollabCollection> ImportTreeAsync(CollabConnection peer,CollabCatalog catalog,long selectedNode,string directory,IProgress<string>? progress=null,CancellationToken ct=default,Func<CollabTrack,Task<CollabTrack>>? selectTags=null,Func<CollabTrack,Task>? onImported=null)
    {
        if(!catalog.Rights.Download)throw new UnauthorizedAccessException("Diese Einladung erlaubt keine Dateiübernahme.");
        if(!Directory.Exists(directory))throw new DirectoryNotFoundException("Zielordner fehlt.");
        var included=new HashSet<long>{selectedNode};bool added;
        do{added=false;foreach(var node in catalog.Nodes)if(node.ParentId is {} parent&&included.Contains(parent))added|=included.Add(node.Id);}while(added);
        var selection=catalog.Nodes.Where(n=>included.Contains(n.Id)).ToArray();var top=selection.FirstOrDefault(n=>n.Id==selectedNode)??throw new ArgumentException("Quelle fehlt.");
        var collection=await store.CreateAsync(top.Name+" · "+peer.Name,ct);
        // Completed tracks/playlists remain useful on cancellation; never erase an
        // existing local collection or propagate a peer's file deletion locally.
        var map=new Dictionary<long,long>();var seen=new HashSet<long>();
        var inbox=(await playlists.GetAllNodesAsync(ct)).First(n=>n.ParentId==collection.RootId&&n.Name=="Eingang"&&n.NodeType==PlaylistNodeType.Playlist);
        foreach(var node in selection.OrderBy(n=>Depth(n,catalog.Nodes)))
        {
            ct.ThrowIfCancellationRequested();var parent=node.ParentId is {} p&&map.TryGetValue(p,out var localParent)?localParent:collection.RootId;
            if(node.Id==top.Id&&node.Folder){map[node.Id]=collection.RootId;continue;}
            var local=!node.Folder&&parent==collection.RootId&&node.Name=="Eingang"?inbox:await playlists.CreateAsync(node.Name,node.Folder?PlaylistNodeType.Folder:PlaylistNodeType.Playlist,parent,ct);map[node.Id]=local.Id;
            if(node.Folder)continue;
            for(var offset=0;;)
            {
                var page=await PageAsync(peer,node.Id,offset,ct:ct,revision:catalog.Revision);
                foreach(var remote in page.Tracks){progress?.Report(node.Name+" · "+remote.Artist+" – "+remote.Title);var chosen=selectTags==null?remote:await selectTags(remote);var track=await ImportTrackAsync(peer,catalog,chosen,directory,ct,selectTags!=null);await playlists.AddTracksAsync(local.Id,[track.Id],ct);if(seen.Add(remote.Id)&&onImported!=null)await onImported(remote);}
                offset+=page.Tracks.Length;if(page.Tracks.Length==0||offset>=page.Total)break;
            }
        }
        // Dynamic collections such as Club include marked, unassigned tracks.
        if(top.Folder)for(var offset=0;;)
        {
            var page=await PageAsync(peer,top.Id,offset,ct:ct,revision:catalog.Revision);
            foreach(var remote in page.Tracks.Where(t=>!seen.Contains(t.Id)))
            {progress?.Report("Eingang · "+remote.Title);var chosen=selectTags==null?remote:await selectTags(remote);var track=await ImportTrackAsync(peer,catalog,chosen,directory,ct,selectTags!=null);await playlists.AddTracksAsync(inbox.Id,[track.Id],ct);seen.Add(remote.Id);if(onImported!=null)await onImported(remote);}
            offset+=page.Tracks.Length;if(page.Tracks.Length==0||offset>=page.Total)break;
        }
        return collection;
    }
    private static int Depth(CollabNode node,CollabNode[] nodes)
    {var seen=new HashSet<long>();var depth=0;while(node.ParentId is {} p&&seen.Add(p)&&nodes.FirstOrDefault(n=>n.Id==p) is {} parent){node=parent;depth++;}return depth;}
    private async Task ApplyImportedTags(Track existing,CollabTrack selected,CancellationToken ct)
    {
        var tags=selected.ToLocal();tags.Id=existing.Id;
        await tracks.UpdateMetadataAsync(tags,["genre","subgenre","comment","comment2","color","rating"],ct);
        foreach(var (field,value) in new[]{("club",selected.Club),("extended",selected.Extended),("intro",selected.Intro),("trash",selected.Trash),("banger",selected.Banger),("chill",selected.Chill),("ok",selected.Ok),("melodic",selected.Melodic),("abriss",selected.Abriss),("kinky",selected.Kinky),("goodvibes",selected.GoodVibes),("depressed",selected.Depressed),("remixbootleg",selected.RemixBootleg),("party",selected.Party),("classic",selected.Classic),("dark",selected.Dark),("uplifting",selected.Uplifting),("oldschool",selected.Oldschool),("love",selected.Love),("sadlove",selected.Sadlove),("funny",selected.Funny),("custom1",selected.Custom1),("custom2",selected.Custom2),("custom3",selected.Custom3),("custom4",selected.Custom4),("custom5",selected.Custom5),("custom6",selected.Custom6),("happylove",selected.Happylove),("remixrap",selected.Remixrap),("remixmetal",selected.Remixmetal),("remixpop",selected.Remixpop),("remixothers",selected.Remixothers),("remixschlager",selected.Remixschlager)})await store.QueryFlagAsync(existing.Id,field,value,ct);
        existing.GenreRaw=tags.GenreRaw;existing.SubGenre=tags.SubGenre;existing.Comment=tags.Comment;existing.Rating=tags.Rating;existing.ClubReady=selected.Club;existing.Extended=selected.Extended;existing.Intro=selected.Intro;existing.Trash=selected.Trash;existing.Banger=selected.Banger;existing.Chill=selected.Chill;existing.Ok=selected.Ok;existing.Melodic=selected.Melodic;existing.Abriss=selected.Abriss;existing.Kinky=selected.Kinky;existing.GoodVibes=selected.GoodVibes;existing.Depressed=selected.Depressed;existing.RemixBootleg=selected.RemixBootleg;existing.Party=selected.Party;existing.Classic=selected.Classic;existing.Dark=selected.Dark;existing.Uplifting=selected.Uplifting;existing.Oldschool=selected.Oldschool; existing.Love=selected.Love; existing.Sadlove=selected.Sadlove; existing.Funny=selected.Funny; existing.Custom1=selected.Custom1; existing.Custom2=selected.Custom2; existing.Custom3=selected.Custom3; existing.Custom4=selected.Custom4; existing.Custom5=selected.Custom5; existing.Custom6=selected.Custom6; existing.Happylove=selected.Happylove; existing.Remixrap=selected.Remixrap; existing.Remixmetal=selected.Remixmetal; existing.Remixpop=selected.Remixpop; existing.Remixothers=selected.Remixothers; existing.Remixschlager=selected.Remixschlager;
    }
    public void Dispose()=>http.Dispose();
}
