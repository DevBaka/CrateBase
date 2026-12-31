using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using Cratebase.Core.Models;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Scanning;
using Cratebase.Server;
using Cratebase.Tagging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

internal static class CollabSyncChecks
{
    private static int Port(){var socket=new TcpListener(IPAddress.Loopback,0);socket.Start();var port=((IPEndPoint)socket.LocalEndpoint).Port;socket.Stop();return port;}
    private static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS: "+message);}
    public static async Task RunAsync()
    {
        var work=Path.Combine(Path.GetTempPath(),"Cratebase-collab-sync-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(work);
        var factory=new SqliteConnectionFactory(Path.Combine(work,"owner.db"));DatabaseInitializer.EnsureCreated(factory);
        var tracks=new TrackRepository(factory);var roots=new LibraryRootRepository(factory);var lists=new PlaylistRepository(factory);var query=new LibraryQuery(factory);var state=new WorkspaceStateStore(factory);
        var root=await roots.AddOrGetAsync(work,"Fixture");var collection=await lists.CreateAsync("Shared",PlaylistNodeType.Folder,null);var playlist=await lists.CreateAsync("Original",PlaylistNodeType.Playlist,collection.Id);
        var id=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="fixture.wav",Title="Offline Techno",Artist="Artist",GenreRaw="Techno",Bpm=140,Format="wav"});await lists.AddTracksAsync(playlist.Id,[id]);
        await using(var snapshot=query.ReadSharedSnapshotAsync(new(LibraryTargetKind.PlaylistFolder,"Shared",collection.Id)).GetAsyncEnumerator())
        {
            Check(await snapshot.MoveNextAsync(),"Snapshot opens a consistent read transaction");
            await lists.RenameAsync(playlist.Id,"Concurrent write").WaitAsync(TimeSpan.FromSeconds(3));
            Check(snapshot.Current.Nodes!.Single(n=>n.Id==playlist.Id).Name=="Original","Owner edits continue while the snapshot retains the earlier hierarchy");
        }
        await lists.RenameAsync(playlist.Id,"Original");
        var port=Port();var settings=new ServerSettings{Port=port};
        await using var server=new LibraryServer(tracks,roots,lists,query,new TargetActions(tracks,roots,lists,new TagLibTagReader(),query),new JsonFavoriteProfileStore(Path.Combine(work,"favorites.json")),Path.Combine(work,"stream-cache"),new LibraryRevision(factory),collaborationState:state);
        await server.Collaboration!.ChangeAsync(s=>s.InternetEnabled=false);
        await server.StartAsync(settings);
        var friendFactory=new SqliteConnectionFactory(Path.Combine(work,"friend.db"));DatabaseInitializer.EnsureCreated(friendFactory);
        var friendTracks=new TrackRepository(friendFactory);var friendRoots=new LibraryRootRepository(friendFactory);var friendLists=new PlaylistRepository(friendFactory);
        var friendStore=new Collaboration(new WorkspaceStateStore(friendFactory),friendTracks,friendRoots,friendLists,new LibraryQuery(friendFactory),Path.Combine(work,"offline-cache"));
        using var client=new CollaborationClient(friendStore,friendTracks,friendRoots,friendLists);
        var key=await server.Collaboration!.InviteAsync(collection.Id,"Offline editor",new(true,true,true),DateTime.UtcNow.AddDays(1),true);
        var peer=await client.ConnectAsync("Owner",new($"http://127.0.0.1:{port}/",key),true);
        await client.SynchronizeAsync(peer);await server.StopAsync();
        Check(client.CachedPage(peer,collection.Id).Tracks.Single().Title=="Offline Techno","Full offline metadata snapshot is browsable with the owner disconnected");
        Check(client.CachedPage(peer,collection.Id,search:"140").Total==1,"Offline search includes BPM metadata");
        using(await friendStore.Offline.BeginAsync(peer.Id,client.CachedCatalog(peer)!,CancellationToken.None)){}
        Check(client.CachedPage(peer,collection.Id).Total==1,"Interrupted snapshot publishing retains the previous complete offline catalog");
        await client.QueueAsync(peer,new("rename",Id:playlist.Id,Name:"Offline renamed"));
        var group=await client.QueueAsync(peer,new("create",ParentId:collection.Id,Name:"Offline group",Folder:true));
        var child=await client.QueueAsync(peer,new("create",ParentId:group.TemporaryId,Name:"Offline child"));
        await client.QueueAsync(peer,new("add",Id:child.TemporaryId,TrackIds:[id]));
        Check(client.CachedCatalog(peer)!.Nodes.Any(n=>n.Name=="Offline renamed")&&client.CachedPage(peer,child.TemporaryId!.Value).Total==1,"Offline edits and new dependent playlists are projected locally");
        await server.StartAsync(settings);await client.ReconcileAsync(peer);
        var online=await client.CatalogAsync(peer);var created=online.Nodes.Single(n=>n.Name=="Offline child");
        Check(online.Nodes.Any(n=>n.Name=="Offline renamed")&&(await client.PageAsync(peer,created.Id)).Total==1,"Reconnection replays dependent offline edits and remaps temporary IDs");
        Check(client.Pending(peer).All(p=>p.Status=="applied"),"Completed offline operations are persistently acknowledged");
        await client.QueueAsync(peer,new("rename",Id:playlist.Id,Name:"Unreviewed overwrite"));await lists.RenameAsync(playlist.Id,"Owner renamed concurrently");
        await client.ReconcileAsync(peer);
        Check(client.Pending(peer).Last().Status=="conflict"&&(await lists.GetAllNodesAsync()).Single(n=>n.Id==playlist.Id).Name=="Owner renamed concurrently","Conflicting offline rename never overwrites a newer owner edit");
        await client.RebaseAsync(peer,client.Pending(peer).Last(),"Reviewed rename");await client.ReconcileAsync(peer);
        Check((await lists.GetAllNodesAsync()).Single(n=>n.Id==playlist.Id).Name=="Reviewed rename","Explicitly reviewed conflicts can be rebased and synchronized");
        var op=Guid.NewGuid();online=await client.CatalogAsync(peer);var edit=new CollabEdit("create",ParentId:collection.Id,Name:"Exactly once");
        var first=await client.EditAsync(peer,online,edit,operation:op);online=await client.CatalogAsync(peer);var again=await client.EditAsync(peer,online,edit,operation:op);
        Check(first==again&&(await lists.GetAllNodesAsync()).Count(n=>n.Name=="Exactly once")==1,"Repeated operation IDs return the original result without duplicate playlists");
        var device=Guid.NewGuid();var deviceKey=Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));var relayPort=Port();
        var builder=WebApplication.CreateSlimBuilder();builder.Logging.ClearProviders();builder.WebHost.UseUrls($"http://127.0.0.1:{relayPort}");
        await using var relay=builder.Build();new CollabRelayHub(new Dictionary<Guid,string>{{device,deviceKey}}).Map(relay);await relay.StartAsync();
        var relaySettings=new CollabRelaySettings(true,$"http://127.0.0.1:{relayPort}/",device,deviceKey,true,2);await server.ConfigureRelayAsync(relaySettings);
        await server.Collaboration!.ChangeAsync(s=>{s.InternetEnabled=false;s.DirectSharingPort=Port();});
        var advertised=await server.PrepareSharingAsync();
        Check(advertised.Addresses.Contains(CollabRelayAgent.ShareAddress(relaySettings)),"Session offers include the participant's outbound relay route without requiring direct inbound access");
        await server.StopSharingAsync();
        var relayed=peer with{Id=Guid.NewGuid(),Address=CollabRelayAgent.ShareAddress(relaySettings)};CollabCatalog? tunneled=null;
        for(var i=0;i<50;i++){try{tunneled=await client.CatalogAsync(relayed);break;}catch(HttpRequestException){await Task.Delay(100);}}
        Check(tunneled?.HostId==online.HostId,"Outbound relay tunnels a real authenticated catalog without contacting the owner listener");
        Check((await client.PageAsync(relayed,collection.Id)).Tracks.Any(t=>t.Id==id),"Remote track browsing works through the relay");
        var fallback=peer with{Address=$"http://127.0.0.1:{Port()}/",AlternateAddress=relayed.Address};
        Check((await client.CatalogAsync(fallback)).HostId==online.HostId,"Unavailable direct connections fall back to the configured relay");
        tunneled=await client.CatalogAsync(relayed);await client.EditAsync(relayed,tunneled,new("create",ParentId:collection.Id,Name:"Relay playlist"));
        Check((await lists.GetAllNodesAsync()).Any(n=>n.Name=="Relay playlist"),"Authenticated JSON edits traverse the outbound relay");
        using var raw=new HttpClient();Check((await raw.PostAsync($"http://127.0.0.1:{relayPort}/relay/v1/{device}/poll",null)).StatusCode==HttpStatusCode.Unauthorized,"Relay device endpoints require a separate owner key");
        var bytes=System.Security.Cryptography.RandomNumberGenerator.GetBytes(400_000);await File.WriteAllBytesAsync(Path.Combine(work,"fixture.wav"),bytes);
        using(var request=new HttpRequestMessage(HttpMethod.Get,new Uri(new Uri(relayed.Address),$"api/collab/v1/file/{id}")))
        {
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
            using var response=await raw.SendAsync(request);response.EnsureSuccessStatusCode();
            Check((await response.Content.ReadAsByteArrayAsync()).SequenceEqual(bytes),"Relay transfers original audio bytes without corruption");
        }
        Check((await raw.GetAsync($"http://127.0.0.1:{relayPort}/share/{device}/api/player")).StatusCode==HttpStatusCode.NotFound,"Relay never exposes the owner's mobile or player API");
        WriteTone(Path.Combine(work,"fixture.wav"));var song=(await tracks.GetByIdAsync(id))!;song.DurationMs=6000;await tracks.UpdateAsync(song);
        var secureKey=await server.Collaboration.InviteAsync(collection.Id,"Alice",new(true,true,true,true),DateTime.UtcNow.AddDays(1),true,encrypted:true);
        var securePeer=new CollabConnection(Guid.NewGuid(),"Secure owner",relayed.Address,secureKey,true,Encrypted:true);
        using var recorder=new RecordingHandler();using var secureClient=new CollaborationClient(friendStore,friendTracks,friendRoots,friendLists,recorder);
        var secureCatalog=await secureClient.CatalogAsync(securePeer);
        Check(secureCatalog.HostId==online.HostId&&!recorder.Body!.Contains(secureKey)&&!recorder.HasBearer,"Encrypted relay requests expose neither invitation bearer key nor metadata");
        using(var downgrade=new HttpRequestMessage(HttpMethod.Get,new Uri(new Uri(relayed.Address),"api/collab/v1/catalog")))
        {downgrade.Headers.Authorization=new AuthenticationHeaderValue("Bearer",secureKey);Check((await raw.SendAsync(downgrade)).StatusCode==HttpStatusCode.Forbidden,"Protected invitations reject a plaintext downgrade");}
        using(var replay=new HttpRequestMessage(HttpMethod.Post,recorder.Url))
        {replay.Headers.Add("X-Cratebase-Request",recorder.RequestId);replay.Content=new ByteArrayContent(recorder.Bytes!);Check((await raw.SendAsync(replay)).StatusCode==HttpStatusCode.Conflict,"Replayed encrypted requests are rejected");}
        await secureClient.SynchronizeAsync(securePeer);Check(secureClient.CachedPage(securePeer,collection.Id).Total==1,"Full offline snapshots traverse end-to-end encrypted relay streams");
        var privateTags=new CollabPersonalTags(Club:false,Extended:true,Rating:4,Review:"Private opinion",Lists:["Hard Techno picks"]);
        await friendStore.SavePersonalAsync(secureCatalog.HostId,id,privateTags);
        Check((await secureClient.ReviewsAsync(securePeer,secureCatalog.HostId,id)).Length==0,"Personal tags, lists and reviews stay private until explicitly published");
        await secureClient.PublishReviewAsync(securePeer,id,privateTags);
        var reviews=await secureClient.ReviewsAsync(securePeer,secureCatalog.HostId,id);
        Check(reviews.Single().Author=="Alice"&&reviews.Single().Tags.Rating==4&&reviews.Single().Tags.Lists==null,"Published reviews preserve author/rating without leaking private sorting lists");
        var source=(await secureClient.PageAsync(securePeer,collection.Id)).Tracks.Single();
        Check(!Collaboration.ApplyTags(source with{Club=true},privateTags,true).Club&&Collaboration.ApplyTags(source,privateTags,false).Rating==4,"Selected tag views preserve explicit false overrides and ratings");
        await secureClient.PublishCollectionActivityAsync(securePeer,id,"Club Collection");
        var feed=await secureClient.FeedAsync(securePeer);
        Check(feed.Length==2&&feed.Any(a=>a.Kind=="review")&&feed.Any(a=>a.Kind=="collection"),"Scoped feed includes explicit reviews, ratings and collection additions");
        var secureKey2=await server.Collaboration.InviteAsync(collection.Id,"Bob",new(true,false,false,true),DateTime.UtcNow.AddDays(1),true,encrypted:true);
        var bob=securePeer with{Id=Guid.NewGuid(),Key=secureKey2};var room=await secureClient.RoomAsync(securePeer);
        var play=new CollabRoomCommand("play",room.Revision,Guid.NewGuid(),id,ActorName:"Alice");room=await secureClient.RoomCommandAsync(securePeer,play);
        var repeated=await secureClient.RoomCommandAsync(securePeer,play);
        Check(repeated.Queue.Length==1&&room.Playing&&(await secureClient.RoomAsync(bob)).Queue.Single().AddedBy=="Alice","Shared room playback is visible to another participant and retries never duplicate queue items");
        room=await secureClient.RoomCommandAsync(bob,new("pause",room.Revision,Guid.NewGuid(),ActorName:"Bob"));
        Check(!room.Playing&&room.ChangedBy=="Bob"&&!(await secureClient.RoomAsync(securePeer)).Playing,"Another participant can control the same listening room");
        room=await secureClient.RoomCommandAsync(bob,new("seek",room.Revision,Guid.NewGuid(),PositionMs:2000));
        Check(Math.Abs((await secureClient.RoomAsync(securePeer)).PositionMs-2000)<1,"A participant's paused seek is shared precisely with the room");
        try{await secureClient.RoomAsync(peer);throw new Exception("Expected room permission denial");}catch(UnauthorizedAccessException){}
        Check(true,"Streaming alone does not grant control or access to shared listening rooms");
        try{await secureClient.RoomCommandAsync(securePeer,new("clear",1,Guid.NewGuid()));throw new Exception("Expected stale room conflict");}catch(InvalidOperationException){}
        Check((await secureClient.RoomAsync(securePeer)).Queue.Length==1,"Stale room commands do not overwrite newer actions");
        WriteTone(Path.Combine(work,"fixture.wav"));
        using(var encryptedAudio=await secureClient.StreamAsync(securePeer,id,160))Check((await encryptedAudio.Content.ReadAsByteArrayAsync()).Length>1000,"Real MP3 audio streams through the end-to-end encrypted relay");
        using(var seekable=await CollabRangeStream.OpenAsync(secureClient,securePeer,id,160,CancellationToken.None))
        {var buffer=new byte[1000];Check(seekable.Read(buffer,0,buffer.Length)>0,"Seekable encrypted stream reads audio without a local file copy");seekable.Seek(1000,SeekOrigin.Begin);Check(seekable.Position==1000&&seekable.Read(buffer,0,100)>0,"Needle/room position changes use authenticated encrypted byte ranges");}
        LibVLCSharp.Shared.Core.Initialize();
        using(var nativeStream=await CollabRangeStream.OpenAsync(secureClient,securePeer,id,160,CancellationToken.None))
        using(var native=new Cratebase.Audio.LibVlcAudioPlayer())
        {
            native.LoadStream(nativeStream);native.Volume=0;native.Play();var until=DateTime.UtcNow.AddSeconds(10);
            while(native.Duration.TotalMilliseconds<1000&&DateTime.UtcNow<until)await Task.Delay(50);
            Check(native.Duration.TotalMilliseconds>=1000,"Native VLC recognizes duration on an encrypted seekable stream");
            native.Seek(TimeSpan.FromMilliseconds(2500));until=DateTime.UtcNow.AddSeconds(5);
            while(native.Position.TotalMilliseconds<2000&&DateTime.UtcNow<until)await Task.Delay(50);
            Check(native.Position.TotalMilliseconds>=2000,"Native VLC seeks into encrypted remote audio for room synchronization");native.Stop();
        }
        var dest=Path.Combine(work,"downloads");Directory.CreateDirectory(dest);source=source with{Format="wav",Rating=4,Club=true};
        var imported=await secureClient.ImportTrackAsync(securePeer,secureCatalog,source,dest,applySelectedTags:true);
        await secureClient.ImportTrackAsync(securePeer,secureCatalog,source with{Rating=2,Club=false},dest,applySelectedTags:true);
        Check((await friendTracks.GetByIdAsync(imported.Id)) is {Rating:2,ClubReady:false},"Explicit tag-source selection applies to downloaded tracks, including an existing local copy");
        Check(Directory.GetFiles(dest,"*",SearchOption.AllDirectories).Length==1,"Only an explicit download writes one audio file into the chosen folder");
        await secureClient.SavePersonalAsync(secureCatalog.HostId,source,new(Rating:3,Trash:true,Review:"Local follow-up"));
        Check((await friendTracks.GetByIdAsync(imported.Id)) is {Rating:3,Trash:true},"Personal reviews update only the corresponding imported local track's selected fields");
        secureCatalog=await secureClient.CatalogAsync(securePeer); // Personal enrollment can change the library revision; start a new import from a current snapshot.
        var copiedTree=await secureClient.ImportTreeAsync(securePeer,secureCatalog,collection.Id,dest,selectTags:t=>Task.FromResult(t with{Rating=5,Comment="Selected reviewer"}));
        var nml=Path.Combine(dest,"collab.nml");await new Cratebase.Import.TraktorNmlWriter(friendTracks,friendRoots,friendLists).ExportCollectionAsync(nml,copiedTree.RootId);
        var xml=System.Xml.Linq.XDocument.Load(nml);var exported=xml.Root!.Element("COLLECTION")!.Elements("ENTRY").ToArray();
        Check(exported.Length==1&&(string?)exported[0].Element("INFO")?.Attribute("RANKING")=="255"&&(string?)exported[0].Element("INFO")?.Attribute("COMMENT")=="Selected reviewer","Scoped Collab NML export includes the chosen rating/comment without exporting the entire library");
        Check(new Cratebase.Import.TraktorNmlReader().ReadCollection(nml).Single().Path.FileName==Path.GetFileName(Directory.GetFiles(dest,"*.wav",SearchOption.AllDirectories).Single()),"Collab NML references the actual downloaded audio file");
        var otherGroup=await lists.CreateAsync("Unrelated",PlaylistNodeType.Folder,null);var otherKey=await server.Collaboration.InviteAsync(otherGroup.Id,"Unrelated reader",new(),DateTime.UtcNow.AddDays(1),true,encrypted:true);
        Check((await secureClient.FeedAsync(securePeer with{Key=otherKey})).Length==0,"Activity feeds cannot escape the invitation's collection scope");
        var corruptFolder=Path.Combine(work,"corrupt-download");Directory.CreateDirectory(corruptFolder);
        using(var corruptClient=new CollaborationClient(friendStore,friendTracks,friendRoots,friendLists,new CorruptResponseHandler()))
        {
            // A distinct remote identity prevents a legitimate previously imported copy from bypassing the download.
            var remoteId=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="second.wav",Title="Corrupt encrypted transfer",Format="wav"});File.Copy(Path.Combine(work,"fixture.wav"),Path.Combine(work,"second.wav"));await lists.AddTracksAsync(playlist.Id,[remoteId]);
            try{await corruptClient.ImportTrackAsync(securePeer,secureCatalog,source with{Id=remoteId},corruptFolder);throw new Exception("Expected encrypted integrity error");}catch(IOException){}
            Check(Directory.GetFiles(corruptFolder).Length==0,"Tampered encrypted transfer never leaves a completed file or an unfinished download");
        }
        var cryptoKey=CollabEncryption.Key(secureKey);var packet=CollabEncryption.Seal(cryptoKey,"secret"u8,Guid.Empty,0);packet[^1]^=1;
        try{CollabEncryption.Open(cryptoKey,packet,Guid.Empty,0);throw new Exception("Expected authentication failure");}catch(IOException){}
        Check(true,"Modified encrypted payloads are rejected before plaintext is released");
        var directPort=Port();await server.Collaboration.ChangeAsync(s=>s.DirectSharingPort=directPort);var direct=await server.PrepareSharingAsync();
        Check(direct.Port==directPort&&(await server.Collaboration.ReadAsync()).DirectSharingEnabled,"Direct sharing starts independently and persists its enabled state");
        var address=$"http://127.0.0.1:{directPort}/";
        var code=CollabPairing.Encode(new($"http://127.0.0.1:{Port()}/",secureKey,Encrypted:true,Addresses:[address],Name:"Automatic friend"));
        var automatic=await secureClient.ConnectAsync("",CollabPairing.Decode(code),false);
        Check(automatic.Address==address&&automatic.Name=="Automatic friend"&&automatic.Encrypted,"Invitation acceptance discovers the reachable candidate without a domain, IP entry or HTTP checkbox");
        Check((await raw.GetAsync(address+"api/player")).StatusCode==HttpStatusCode.NotFound&&(await raw.GetAsync(address+"api/collab/v1/catalog")).StatusCode==HttpStatusCode.NotFound,"Automatic sharing listener exposes neither player controls nor plaintext Collab endpoints");
        await server.StopSharingAsync();Check(server.IsRunning&&!(await server.Collaboration.ReadAsync()).DirectSharingEnabled,"Stopping direct sharing leaves the separate mobile server running");
        var hetzers=await server.Collaboration.CreateAsync("Hetzers");hetzers=await server.Collaboration.EnableSharedAsync(hetzers.RootId,Path.Combine(work,"owner-Hetzers"));
        song=(await tracks.GetByIdAsync(id))!;song.GenreRaw="Hard Techno";await tracks.UpdateMetadataAsync(song,["genre"]);await query.SetFlagAsync([id],"banger",true);song=(await tracks.GetByIdAsync(id))!;
        var originalHash=Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(File.OpenRead(Path.Combine(work,"fixture.wav"))));
        await server.Collaboration.AddToSharedAsync(hetzers.Id,song);
        var ownerHost=await server.PrepareSharingAsync();ownerHost=ownerHost with{Addresses=[$"http://127.0.0.1:{ownerHost.Port}/"]};
        await using var friendServer=new LibraryServer(friendTracks,friendRoots,friendLists,new LibraryQuery(friendFactory),new TargetActions(friendTracks,friendRoots,friendLists,new TagLibTagReader(),new LibraryQuery(friendFactory)),new JsonFavoriteProfileStore(Path.Combine(work,"friend-favorites.json")),Path.Combine(work,"friend-server","streams"),new LibraryRevision(friendFactory),collaborationState:new WorkspaceStateStore(friendFactory));
        await friendServer.Collaboration!.ChangeAsync(s=>{s.DirectSharingPort=Port();s.InternetEnabled=false;});var friendHost=await friendServer.PrepareSharingAsync();friendHost=friendHost with{Addresses=[$"http://127.0.0.1:{friendHost.Port}/"]};
        var groupKey=await server.Collaboration.InviteAsync(hetzers.RootId,"Friend PC",new(true,true,true,true),DateTime.UtcNow.AddDays(1),true,encrypted:true);
        var libraryKey=await server.Collaboration.InviteAsync(0,"Friend library",new(true,true,false),DateTime.UtcNow.AddDays(1),true,encrypted:true);
        var groupInvite=new CollabInvitation(ownerHost.Addresses[0],groupKey,Encrypted:true,Addresses:ownerHost.Addresses,SharedId:hetzers.Id,SharedName:"Hetzers",LibraryKey:libraryKey);
        using var mirrorClient=new CollaborationClient(friendServer.Collaboration,friendTracks,friendRoots,friendLists);
        var groupPeer=await mirrorClient.ConnectAsync("Owner shared",groupInvite,false);
        await mirrorClient.ConnectSharedAsync(groupPeer,groupInvite,friendHost,Path.Combine(work,"friend-Hetzers"));
        var ownerState=await server.Collaboration.ReadAsync();var friendState=await friendServer.Collaboration.ReadAsync();
        Check(ownerState.Mirrors.Any(m=>m.CollectionId==hetzers.Id)&&friendState.Mirrors.Any(m=>m.CollectionId==hetzers.Id)&&ownerState.Connections.Any(p=>p.Cached is {RootId:0,Rights.EditPlaylists:false})&&friendState.Connections.Any(p=>p.Cached is {RootId:0,Rights.EditPlaylists:false}),"One shared invitation pairs both collections and creates separate read/copy-only library connections");
        var friendFolder=await friendLists.CreateAsync("Friend Traktor playlists",PlaylistNodeType.Folder,null);
        var friendPlaylist=await friendLists.CreateAsync("Only selected folder",PlaylistNodeType.Playlist,friendFolder.Id);
        var sourceKey=await friendServer.Collaboration.InviteSourceAsync(new(LibraryTargetKind.PlaylistFolder,friendFolder.Name,friendFolder.Id),"Explicit return offer",new(true,false),DateTime.UtcNow.AddDays(1),true);
        var returnOffers=new[]{new CollabInvitation(friendHost.Addresses[0],sourceKey,Encrypted:true,Addresses:friendHost.Addresses,Name:friendFolder.Name,GranularAccess:true)};
        var beforeOffers=ownerState.Connections.Count;
        await mirrorClient.ConnectSharedAsync(groupPeer,groupInvite,friendHost,reciprocalAccess:returnOffers);
        var returned=(await server.Collaboration.ReadAsync()).Connections.Single(p=>p.Key==sourceKey);
        Check(returned.Cached!.Nodes.Any(n=>n.Id==friendPlaylist.Id)&&!returned.Cached.Rights.EditPlaylists&&!returned.Cached.Rights.Download,"Existing pairing accepts selected return playlist hierarchy with scoped read/stream rights");
        await mirrorClient.ConnectSharedAsync(groupPeer,groupInvite,friendHost);
        Check((await server.Collaboration.ReadAsync()).Connections.Count==beforeOffers+1,"Reconnecting preserves return offers and reuses reciprocal credentials without duplicate connections");
        await mirrorClient.ReconcileAsync(groupPeer);await mirrorClient.SyncMirrorsAsync(groupPeer);
        var friendHetzers=(await friendServer.Collaboration.ReadAsync()).Collections.Single(c=>c.Id==hetzers.Id);
        Check(Path.GetRelativePath(friendHetzers.Directory!,Directory.GetFiles(friendHetzers.Directory!,"*.wav",SearchOption.AllDirectories).Single()).Replace('\\','/').Split('/').Length==3,"Only the selected shared track is copied into the Genre/Artist collection store");
        var friendMusic=Path.Combine(work,"friend-source");Directory.CreateDirectory(friendMusic);WriteTone(Path.Combine(friendMusic,"new.wav"),660);var friendRoot=await friendRoots.AddOrGetAsync(friendMusic,"Friend originals");
        var friendId=await friendTracks.UpsertAsync(new(){LibraryRootId=friendRoot.Id,RelativePath="new.wav",Title="Second contribution",Artist="Friend",GenreRaw="Hardstyle",Format="wav",DurationMs=6000});await friendServer.Collaboration.AddToSharedAsync(friendHetzers.Id,(await friendTracks.GetByIdAsync(friendId))!);
        var reciprocal=(await server.Collaboration.ReadAsync()).Mirrors.Single(m=>m.CollectionId==hetzers.Id);var friendPeer=(await server.Collaboration.ReadAsync()).Connections.Single(p=>p.Id==reciprocal.PeerId);
        using var ownerMirrorClient=new CollaborationClient(server.Collaboration,tracks,roots,lists);
        for(var cycle=0;cycle<3;cycle++){await ownerMirrorClient.ReconcileAsync(friendPeer);await ownerMirrorClient.SyncMirrorsAsync(friendPeer);await mirrorClient.ReconcileAsync(groupPeer);await mirrorClient.SyncMirrorsAsync(groupPeer);}
        Check(Directory.GetFiles(hetzers.Directory!,"*.wav",SearchOption.AllDirectories).Length==2&&Directory.GetFiles(friendHetzers.Directory!,"*.wav",SearchOption.AllDirectories).Length==2,"Contributions from either PC converge into exactly two local files on both sides without copy loops");
        Check(!File.Exists(Path.Combine(hetzers.Directory!,"Cratebase-Hetzers.nml"))&&!File.Exists(Path.Combine(friendHetzers.Directory!,"Cratebase-Hetzers.nml")),"Shared synchronization keeps collections in the database and does not create automatic per-collection NML files");
        WriteTone(Path.Combine(work,"unselected-library.wav"),880);var librarySong=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="unselected-library.wav",Title="Library-only choice",Artist="Owner",GenreRaw="House",Format="wav",DurationMs=6000});
        var libraryPeer=(await friendServer.Collaboration.ReadAsync()).Connections.Single(p=>p.Key==libraryKey);var libraryCatalog=await mirrorClient.CatalogAsync(libraryPeer);var remoteChoice=await mirrorClient.TrackAsync(libraryPeer,librarySong);
        var selectedCopy=await mirrorClient.ImportTrackAsync(libraryPeer,libraryCatalog,remoteChoice,friendHetzers.Directory!,sharedCollection:friendHetzers);await friendLists.AddTracksAsync(await friendServer.Collaboration.SharedInboxAsync(friendHetzers.RootId),[selectedCopy.Id]);
        await ownerMirrorClient.ReconcileAsync(friendPeer);await ownerMirrorClient.SyncMirrorsAsync(friendPeer);
        Check(Directory.GetFiles(hetzers.Directory!,"*.wav",SearchOption.AllDirectories).Length==3&&Directory.GetFiles(friendHetzers.Directory!,"*.wav",SearchOption.AllDirectories).Length==3&&File.Exists(Path.Combine(work,"unselected-library.wav")),"Selecting a track from the friend's read-only normal library into Hetzers creates verified copies on both PCs without moving the original");
        await mirrorClient.ReconcileAsync(groupPeer);var groupSong=mirrorClient.CachedPage(groupPeer,groupPeer.Cached!.RootId).Tracks.First();
        var canonical=await mirrorClient.RoomAsync(groupPeer);canonical=await mirrorClient.RoomCommandAsync(groupPeer,new("play",canonical.Revision,Guid.NewGuid(),groupSong.Id));
        var forwarded=await ownerMirrorClient.RoomAsync(friendPeer);
        Check(forwarded.Queue.Single().Id==canonical.Queue.Single().Id&&forwarded.Track?.ContentHash==canonical.Track?.ContentHash,"Both directions of a paired shared collection use one listening room while translating local track IDs");
        forwarded=await ownerMirrorClient.RoomCommandAsync(friendPeer,new("pause",forwarded.Revision,Guid.NewGuid()));
        Check(!(await mirrorClient.RoomAsync(groupPeer)).Playing,"Room commands from the other mirrored collection reach the shared room authority");
        Check(!friendServer.IsRunning,"Participant has no manually enabled local web server");
        var nativeStates=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>friendServer.ReadListeningRoomAsync(friendHetzers.RootId)));
        Check(friendServer.IsRunning&&new Uri(friendServer.Address).Host=="127.0.0.1"&&nativeStates.All(r=>r.Queue.Single().Id==canonical.Queue.Single().Id),"Concurrent native room actions automatically start one private loopback runtime and reach the existing shared room");
        var otherSong=mirrorClient.CachedPage(groupPeer,groupPeer.Cached!.RootId).Tracks.First(t=>t.Id!=groupSong.Id);
        var beforeNext=await mirrorClient.RoomAsync(groupPeer);await mirrorClient.RoomCommandAsync(groupPeer,new("enqueue",beforeNext.Revision,Guid.NewGuid(),otherSong.Id));
        var afterNext=await friendServer.ReadListeningRoomAsync(friendHetzers.RootId,new("next",0,Guid.NewGuid()));
        Check(afterNext.Track?.Title==otherSong.Title&&(await mirrorClient.RoomAsync(groupPeer)).Track?.Title==otherSong.Title,"Participant's native Next changes the host room without requiring Server starten");
        await mirrorClient.RefreshSharedReviewsAsync(groupPeer);
        Check((await new LibraryQuery(factory).TotalsAsync(new(new(LibraryTargetKind.Collection,"all"),Filters:[new("banger",MetadataOperator.Equals,"true")]))).Count>=1,"Banger is persisted and can be queried as an independent metadata flag");
        var newDestination=Path.Combine(work,"owner-Hetzers-new");await server.Collaboration.EnableSharedAsync(hetzers.RootId,newDestination);await server.Collaboration.NormalizeSharedAsync();
        Check(Directory.GetFiles(newDestination,"*.wav",SearchOption.AllDirectories).Length==3&&Directory.GetFiles(hetzers.Directory!,"*.wav",SearchOption.AllDirectories).Length==3,"Changing the collection folder creates verified new copies and preserves the previous folder");
        var missingId=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="gone.wav",Title="Missing shared choice",Format="wav"});WriteTone(Path.Combine(work,"late.wav"),1100);var lateId=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="late.wav",Title="Healthy shared choice",Format="wav",GenreRaw="Hard Techno"});
        await lists.AddTracksAsync(await server.Collaboration.SharedInboxAsync(hetzers.RootId),[missingId,lateId]);await server.Collaboration.NormalizeSharedAsync();
        Check((await tracks.GetByIdAsync(missingId))!.MissingSinceUtc.HasValue&&Directory.GetFiles(newDestination,"*.wav",SearchOption.AllDirectories).Length==4,"An unreachable selected file is marked and reported without blocking other shared copies");
        await server.ConfigureRelayAsync(relaySettings with{Enabled=false});await relay.StopAsync();await server.StopAsync();
        Console.WriteLine("Collab offline/relay checks passed. Fixture: "+work);
    }
    private static void WriteTone(string path,double frequency=440)
    {
        using var writer=new BinaryWriter(File.Create(path));const int samples=44100*6;
        writer.Write("RIFF"u8);writer.Write(36+samples*2);writer.Write("WAVEfmt "u8);writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(44100);writer.Write(88200);writer.Write((short)2);writer.Write((short)16);writer.Write("data"u8);writer.Write(samples*2);
        for(var i=0;i<samples;i++)writer.Write((short)(Math.Sin(i*2*Math.PI*frequency/44100)*8000));
    }
    private sealed class RecordingHandler:DelegatingHandler
    {
        public string? Body,Url,RequestId;public byte[]? Bytes;public bool HasBearer;
        public RecordingHandler(){InnerHandler=new SocketsHttpHandler{AllowAutoRedirect=false};}
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {Url=request.RequestUri!.ToString();Bytes=request.Content==null?[]:await request.Content.ReadAsByteArrayAsync(ct);Body=System.Text.Encoding.UTF8.GetString(Bytes);HasBearer=request.Headers.Authorization!=null;RequestId=request.Headers.TryGetValues("X-Cratebase-Request",out var ids)?ids.Single():null;return await base.SendAsync(request,ct);}
    }
    private sealed class CorruptResponseHandler:DelegatingHandler
    {
        public CorruptResponseHandler(){InnerHandler=new SocketsHttpHandler{AllowAutoRedirect=false};}
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var response=await base.SendAsync(request,ct);var bytes=await response.Content.ReadAsByteArrayAsync(ct);bytes[^1]^=1;response.Content.Dispose();response.Content=new ByteArrayContent(bytes);return response;
        }
    }
}
