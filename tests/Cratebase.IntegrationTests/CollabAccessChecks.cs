using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Cratebase.Core.Models;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Import;
using Cratebase.Scanning;
using Cratebase.Server;
using Cratebase.Tagging;
internal static class CollabAccessChecks
{
    public static async Task RunAsync()
    {
        var work=Path.Combine(Path.GetTempPath(),"Cratebase-access-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(work);var music=Path.Combine(work,"Music_root");var techno=Path.Combine(music,"Techno");var hard=Path.Combine(techno,"Hard Techno");var pop=Path.Combine(music,"Pop");Directory.CreateDirectory(hard);Directory.CreateDirectory(pop);
        var factory=new SqliteConnectionFactory(Path.Combine(work,"owner.db"));DatabaseInitializer.EnsureCreated(factory);var tracks=new TrackRepository(factory);var roots=new LibraryRootRepository(factory);var lists=new PlaylistRepository(factory);var query=new LibraryQuery(factory);var state=new WorkspaceStateStore(factory);
        var root=await roots.AddOrGetAsync(music,"Music root");File.WriteAllBytes(Path.Combine(hard,"a.wav"),[1,2,3]);File.WriteAllBytes(Path.Combine(techno,"c.wav"),[4,5,6]);File.WriteAllBytes(Path.Combine(pop,"b.wav"),[7,8,9]);
        var a=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="Techno/Hard Techno/a.wav",Title="Imported techno",Format="wav"});var b=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="Pop/b.wav",Title="PRIVATE POP",Format="wav"});var c=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="Techno/c.wav",Title="Not imported",Format="wav"});await query.SetFlagAsync([a],"club",true);
        await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="Techno/../Pop/b.wav",Title="PRIVATE malformed relative path",Format="wav"});
        var imported=await lists.CreateAsync("Imported hierarchy",PlaylistNodeType.Folder,null);var playlist=await lists.CreateAsync("Traktor playlist",PlaylistNodeType.Playlist,imported.Id);await lists.AddTracksAsync(playlist.Id,[a,c]);
        await state.WriteAsync("traktor-collection-track-ids",JsonSerializer.Serialize(new[]{a}));await state.WriteAsync("traktor-sync-v1",JsonSerializer.Serialize(new SyncState{Entities=new(){["folder"] =new(){Kind="folder",LocalId=imported.Id},["playlist"]=new(){Kind="playlist",LocalId=playlist.Id}}}));
        var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();var port=((IPEndPoint)listener.LocalEndpoint).Port;listener.Stop();
        await using var server=new LibraryServer(tracks,roots,lists,query,new TargetActions(tracks,roots,lists,new TagLibTagReader(),query),new JsonFavoriteProfileStore(Path.Combine(work,"favorites.json")),Path.Combine(work,"streams"),new LibraryRevision(factory),collaborationState:state);await server.StartAsync(new(){Port=port});
        var friendFactory=new SqliteConnectionFactory(Path.Combine(work,"friend.db"));DatabaseInitializer.EnsureCreated(friendFactory);var friendTracks=new TrackRepository(friendFactory);var friendRoots=new LibraryRootRepository(friendFactory);var friendLists=new PlaylistRepository(friendFactory);var store=new Collaboration(new WorkspaceStateStore(friendFactory),friendTracks,friendRoots,friendLists,new LibraryQuery(friendFactory),Path.Combine(work,"offline"));
        using var client=new CollaborationClient(store,friendTracks,friendRoots,friendLists);var address=$"http://127.0.0.1:{port}/";
        var directoryKey=await server.Collaboration!.InviteSourceAsync(new(LibraryTargetKind.Directory,"Techno",Path:techno),"Friend / folder",new(false,true),DateTime.UtcNow.AddDays(1),true);
        var traktorKey=await server.Collaboration.InviteSourceAsync(new(LibraryTargetKind.TraktorCollection,"Traktor Collection"),"Friend / Traktor",new(),DateTime.UtcNow.AddDays(1),true);
        var clubKey=await server.Collaboration.InviteSourceAsync(new(LibraryTargetKind.ClubCollection,"Cratebase Club Collection"),"Friend / Club",new(true,false),DateTime.UtcNow.AddDays(1),true);
        var bundle=new CollabInvitation(address,directoryKey,Encrypted:true,Name:"Techno",Access:[new(address,traktorKey,Encrypted:true,Name:"Traktor"),new(address,clubKey,Encrypted:true,Name:"Club")],GranularAccess:true);
        var decoded=CollabPairing.Decode(CollabPairing.Encode(bundle));var folderPeer=await client.ConnectAsync("",decoded,false);await client.ConnectLibraryAsync(folderPeer,decoded);
        var peers=(await store.ReadAsync()).Connections;Check(peers.Count==3&&peers.All(p=>p.Cached?.RootId!=0),"One invitation connects only the three explicitly selected sources, never the entire library");
        var folderCatalog=await client.CatalogAsync(folderPeer);var folderPage=await client.PageAsync(folderPeer,folderCatalog.RootId);
        Check(folderPage.Tracks.Select(t=>t.Id).ToHashSet().SetEquals([a,c])&&folderCatalog.Nodes.Any(n=>n.Name=="Hard Techno"),"A disk-folder grant preserves its subfolders and excludes sibling music folders");
        Check(!JsonSerializer.Serialize(folderCatalog).Contains(music,StringComparison.OrdinalIgnoreCase),"Folder grants do not expose physical drive paths in the peer catalog");
        await client.SynchronizeAsync(folderPeer);var child=client.CachedCatalog(folderPeer)!.Nodes.Single(n=>n.Name=="Hard Techno");Check(client.CachedPage(folderPeer,child.Id).Tracks.Single().Id==a,"Offline snapshots retain track membership within physical subfolders");
        try{using var forbidden=await client.StreamAsync(folderPeer,b,160);throw new Exception("Expected folder stream denial");}catch(UnauthorizedAccessException){}
        var destination=Path.Combine(work,"copy");Directory.CreateDirectory(destination);
        try{await client.ImportTrackAsync(folderPeer,folderCatalog,CollabTrack.From((await tracks.GetByIdAsync(b))!),destination);throw new Exception("Expected guessed ID denial");}catch(HttpRequestException ex) when(ex.StatusCode==HttpStatusCode.NotFound){}
        Check(Directory.GetFiles(destination,"*",SearchOption.AllDirectories).Length==0,"A guessed out-of-folder track ID cannot be copied");
        var traktorPeer=peers.Single(p=>p.Key==traktorKey);var traktorCatalog=await client.CatalogAsync(traktorPeer);
        Check((await client.PageAsync(traktorPeer,traktorCatalog.RootId)).Tracks.Single().Id==a&&(await client.PageAsync(traktorPeer,playlist.Id)).Tracks.Single().Id==a,"Traktor collection and its playlists exclude manually added non-Traktor tracks");
        await client.SynchronizeAsync(traktorPeer);Check(client.CachedPage(traktorPeer,playlist.Id).Tracks.Single().Id==a,"Traktor-only filtering survives offline hierarchy synchronization");
        var clubPeer=peers.Single(p=>p.Key==clubKey);Check((await client.PageAsync(clubPeer,clubPeer.Cached!.RootId)).Tracks.Single().Id==a,"Cratebase Club Collection means only club-marked tracks");
        var grant=(await server.Collaboration.ReadAsync()).Grants.Single(g=>g.Source?.Kind==LibraryTargetKind.Directory);await server.Collaboration.UpdateRightsAsync(grant.Id,new(false,false));
        try{await client.ImportTrackAsync(folderPeer,folderCatalog,folderPage.Tracks[0],destination);throw new Exception("Expected revoked copy permission");}catch(UnauthorizedAccessException){}
        await client.ReconcileAsync(folderPeer);Check(client.CachedCatalog(folderPeer)!.Rights.Download==false,"Changing one source's copy rights is enforced immediately and refreshes the cached permission display");
        Check((await client.CatalogAsync(clubPeer)).Rights.Stream,"Changing folder rights does not alter a separate collection's streaming rights");
        Console.WriteLine("Granular access checks passed. Fixture: "+work);
    }
    private static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS: "+message);}
}
