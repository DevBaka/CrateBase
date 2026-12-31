using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using Cratebase.Core.Models;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Scanning;
using Cratebase.Server;
using Cratebase.Tagging;

internal static class CollaborationChecks
{
    private static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS: "+message);}
    private sealed class Fixture
    {
        public SqliteConnectionFactory Factory {get;}
        public TrackRepository Tracks {get;}
        public LibraryRootRepository Roots {get;}
        public PlaylistRepository Playlists {get;}
        public LibraryQuery Query {get;}
        public WorkspaceStateStore State {get;}
        public Collaboration Collab {get;}
        public string Directory {get;}
        public Fixture(string directory)
        {
            Directory=directory;System.IO.Directory.CreateDirectory(directory);Factory=new(Path.Combine(directory,"library.db"));DatabaseInitializer.EnsureCreated(Factory);
            Tracks=new(Factory);Roots=new(Factory);Playlists=new(Factory);Query=new(Factory);State=new(Factory);Collab=new(State,Tracks,Roots,Playlists,Query,Path.Combine(directory,"offline"));
        }
    }
    public static async Task RunAsync(bool nativeAudio=false)
    {
        var directory=Path.Combine(Path.GetTempPath(),"Cratebase-collab-check-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        var owner=new Fixture(Path.Combine(directory,"owner"));var friend=new Fixture(Path.Combine(directory,"friend"));
        var music=Path.Combine(owner.Directory,"music");Directory.CreateDirectory(music);var path=Path.Combine(music,"club.wav");WriteTone(path);
        var root=await owner.Roots.AddOrGetAsync(music,"Private location");
        var id=await owner.Tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="club.wav",Title="Gemeinsam",Artist="Test",Format="wav",DurationMs=2000,FileSizeBytes=new FileInfo(path).Length,ClubReady=true,Extended=true});
        var privateId=await owner.Tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="private.wav",Title="PRIVATE MUST NOT LEAK",Format="wav",DurationMs=2000});
        await owner.Query.SetFlagAsync([id],"club",true);await owner.Query.SetFlagAsync([id],"extended",true);
        var collection=await owner.Collab.CreateAsync("Collab Techno");var inbox=(await owner.Playlists.GetAllNodesAsync()).Single(n=>n.ParentId==collection.RootId);
        await owner.Playlists.AddTracksAsync(inbox.Id,[id]);
        var other=await owner.Playlists.CreateAsync("Private",PlaylistNodeType.Playlist,null);await owner.Playlists.AddTracksAsync(other.Id,[privateId]);
        var favorites=new JsonFavoriteProfileStore(Path.Combine(directory,"favorites.json"));
        var socket=new TcpListener(IPAddress.Loopback,0);socket.Start();var port=((IPEndPoint)socket.LocalEndpoint).Port;socket.Stop();
        var settings=new ServerSettings{Port=port};
        await using var server=new LibraryServer(owner.Tracks,owner.Roots,owner.Playlists,owner.Query,new TargetActions(owner.Tracks,owner.Roots,owner.Playlists,new TagLibTagReader(),owner.Query),favorites,Path.Combine(directory,"cache"),new LibraryRevision(owner.Factory),collaborationState:owner.State);
        await server.StartAsync(settings);
        var address=$"http://127.0.0.1:{port}/";
        var metadataKey=await server.Collaboration!.InviteAsync(collection.RootId,"Nur Metadaten",new(),DateTime.UtcNow.AddDays(1),true);
        using var raw=new HttpClient{BaseAddress=new Uri(address)};raw.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",metadataKey);
        Check((await raw.GetAsync("api/status")).StatusCode==HttpStatusCode.Unauthorized,"Collab key cannot access owner/mobile API");
        var text=await raw.GetStringAsync("api/collab/v1/catalog");Check(!text.Contains(owner.Directory)&&!text.Contains("Private"),"Catalog does not expose private paths or unrelated playlists");
        Check((await raw.GetAsync($"api/collab/v1/tracks?node={other.Id}")).StatusCode==HttpStatusCode.Forbidden,"Queries cannot escape invitation subtree");
        Check((await raw.GetAsync($"api/collab/v1/file/{id}")).StatusCode==HttpStatusCode.Forbidden,"Metadata-only invitation cannot download");
        Check((await raw.GetAsync($"api/collab/v1/stream/{id}")).StatusCode==HttpStatusCode.Forbidden,"Streaming permission is separate");
        var allKey=await owner.Collab.InviteAsync(0,"Entire collection",new(),DateTime.UtcNow.AddDays(1),true);
        using(var allClient=new CollaborationClient(friend.Collab,friend.Tracks,friend.Roots,friend.Playlists))
        {var allPeer=new CollabConnection(Guid.NewGuid(),"All",address,allKey,true);Check((await allClient.CatalogAsync(allPeer)).RootId==0&&(await allClient.PageAsync(allPeer,0)).Total==2,"Entire collection can be explicitly shared including unassigned tracks");}
        var key=await server.Collaboration.InviteAsync(collection.RootId,"Kollege",new(true,true,true),DateTime.UtcNow.AddDays(1),true);
        using var client=new CollaborationClient(friend.Collab,friend.Tracks,friend.Roots,friend.Playlists);
        var peer=await client.ConnectAsync("Owner",new(address,key),true);var catalog=await client.CatalogAsync(peer);
        var page=await client.PageAsync(peer,collection.RootId);Check(page.Total==1&&page.Tracks.Single().Id==id,"Peer reads only shared tracks");
        raw.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",key);
        Check((await raw.GetAsync($"api/collab/v1/file/{privateId}")).StatusCode==HttpStatusCode.NotFound,"Guessed global track IDs cannot escape scope");
        Check(catalog.Revision==(await client.CatalogAsync(peer)).Revision,"Read-only browsing does not invalidate edit revisions");
        await client.EditAsync(peer,catalog,new("create",ParentId:collection.RootId,Name:"Gemeinsame Playlist"));
        try{await client.EditAsync(peer,catalog,new("create",ParentId:collection.RootId,Name:"Stale"));throw new Exception("Expected conflict");}catch(InvalidOperationException ex) when(ex.Message.Contains("inzwischen")){Console.WriteLine("PASS: stale concurrent edits rejected");}
        catalog=await client.CatalogAsync(peer);var shared=catalog.Nodes.Single(n=>n.Name=="Gemeinsame Playlist");
        await client.EditAsync(peer,catalog,new("add",Id:shared.Id,TrackIds:[id]));
        Check((await owner.Query.QueryAsync(new(new(LibraryTargetKind.Playlist,"",shared.Id)))).Count==1,"Peer playlist edits reach owner database");
        Check((await owner.Collab.ReadAsync()).Audit.Count==2,"Peer edits are audited");
        catalog=await client.CatalogAsync(peer);var beforeOwnerEdit=long.Parse(catalog.Revision);
        await owner.Playlists.RenameAsync(shared.Id,"Owner changed it");
        try{await owner.Playlists.ApplySharedEditAsync(collection.RootId,beforeOwnerEdit,new("rename",Id:shared.Id,Name:"Overwrite"));throw new Exception("Expected atomic conflict");}
        catch(SharedEditConflictException){Console.WriteLine("PASS: atomic DB check protects concurrent desktop edits");}
        catalog=await client.CatalogAsync(peer);
        try{await client.EditAsync(peer,catalog,new("rename",Id:other.Id,Name:"Intrusion"));throw new Exception("Expected scope rejection");}catch(UnauthorizedAccessException){Console.WriteLine("PASS: scoped editor cannot rename an unrelated playlist");}
        try{await client.EditAsync(peer,catalog,new("delete",Id:collection.RootId));throw new Exception("Expected root protection");}catch(UnauthorizedAccessException){Console.WriteLine("PASS: collaborator cannot destroy the shared root");}
        await client.EditAsync(peer,catalog,new("create",ParentId:collection.RootId,Name:"Shared group",Folder:true));
        catalog=await client.CatalogAsync(peer);var group=catalog.Nodes.Single(n=>n.Name=="Shared group");
        await client.EditAsync(peer,catalog,new("move",Id:shared.Id,ParentId:group.Id));catalog=await client.CatalogAsync(peer);
        Check(catalog.Nodes.Single(n=>n.Id==shared.Id).ParentId==group.Id,"Scoped playlist/group moves persist");
        var destination=Path.Combine(friend.Directory,"downloads");Directory.CreateDirectory(destination);catalog=await client.CatalogAsync(peer);
        var imported=await client.ImportTrackAsync(peer,catalog,page.Tracks[0],destination);
        var savedTrack=await friend.Tracks.GetByIdAsync(imported.Id);Check(savedTrack is {ClubReady:true,Extended:true},"New imports persist the shared flags");
        var importedRoot=(await friend.Roots.GetAllAsync()).Single(r=>r.Id==imported.LibraryRootId);var downloaded=Path.Combine(importedRoot.Path,imported.RelativePath);
        var actualHash=SHA256.HashData(await File.ReadAllBytesAsync(downloaded));var expectedHash=SHA256.HashData(await File.ReadAllBytesAsync(path));
        Check(actualHash.SequenceEqual(expectedHash),"Original audio copied with verified SHA-256");
        await friend.Query.SetFlagAsync([imported.Id],"trash",true);await friend.Query.SetFlagAsync([imported.Id],"club",false);
        var again=await client.ImportTrackAsync(peer,catalog,page.Tracks[0],destination);
        Check(again.Id==imported.Id&&again.Trash&&!again.ClubReady&&Directory.GetFiles(destination,"*",SearchOption.AllDirectories).Length==1,"Repeated import preserves local tags and does not duplicate files");
        await client.ImportTreeAsync(peer,catalog,collection.RootId,destination);
        Check((await friend.Collab.ReadAsync()).Collections.Count==1,"Whole subtree imported as independent local collection");
        var clubRoot=await owner.Playlists.EnsureClubRootAsync();var clubKey=await owner.Collab.InviteAsync(clubRoot,"Club",new(true,true),DateTime.UtcNow.AddDays(1),true);
        var clubPeer=new CollabConnection(Guid.NewGuid(),"Club",address,clubKey,true);var clubCatalog=await client.CatalogAsync(clubPeer);
        var clubCopy=await client.ImportTreeAsync(clubPeer,clubCatalog,clubRoot,destination);
        Check((await friend.Query.TotalsAsync(new(new(LibraryTargetKind.PlaylistFolder,"Club copy",clubCopy.RootId)))).Count==1,"Whole Club Collection includes marked tracks without playlist membership");
        using(var stream=await client.StreamAsync(peer,id,96))Check(stream.Content.Headers.ContentType?.MediaType=="audio/mpeg"&&(await stream.Content.ReadAsByteArrayAsync()).Length>1000,"Real compressed peer streaming at 96 kbit/s");
        if(nativeAudio)
        {
            LibVLCSharp.Shared.Core.Initialize();using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var response=await client.StreamAsync(peer,id,160,cancel.Token);using var player=new Cratebase.Audio.LibVlcAudioPlayer();
            var ended=false;player.PlaybackEnded+=(_,_)=>ended=true;
            player.LoadStream(new CollabPlaybackStream(await response.Content.ReadAsStreamAsync(cancel.Token),cancel.Token,response.Content.Headers.ContentLength??long.MaxValue));player.Volume=0;player.Play();
            var until=DateTime.UtcNow.AddSeconds(10);while(!ended&&player.Position.TotalMilliseconds<100&&DateTime.UtcNow<until)await Task.Delay(50);
            Check(ended||player.Position.TotalMilliseconds>=100,"Native VLC decodes authenticated peer stream without putting keys into URLs");
            response.Dispose();player.Stop();
        }
        using(var broken=new CollaborationClient(friend.Collab,friend.Tracks,friend.Roots,friend.Playlists,new BadHashHandler()))
        {
            var bad=page.Tracks[0] with{Id=9999};var count=Directory.GetFiles(destination,"*",SearchOption.AllDirectories).Length;
            try{await broken.ImportTrackAsync(peer,catalog,bad,destination);throw new Exception("Expected integrity failure");}catch(IOException ex) when(ex.Message.Contains("Prüfsumme")){}
            Check(Directory.GetFiles(destination,"*",SearchOption.AllDirectories).Length==count,"Corrupt transfer never becomes a completed file");
        }
        using(var cancel=new CancellationTokenSource())
        {
            var slow=new SlowStream();using var cancelling=new CollaborationClient(friend.Collab,friend.Tracks,friend.Roots,friend.Playlists,new SlowHandler(slow));
            var count=Directory.GetFiles(destination,"*",SearchOption.AllDirectories).Length;var pending=cancelling.ImportTrackAsync(peer,catalog,page.Tracks[0] with{Id=8888},destination,cancel.Token);
            await slow.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));cancel.Cancel();
            try{await pending;throw new Exception("Expected transfer cancellation");}catch(OperationCanceledException){}
            Check(Directory.GetFiles(destination,"*",SearchOption.AllDirectories).Length==count,"Cancellation removes the incomplete file and registers no finished copy");
        }
        using(var version=new LibraryRevision(owner.Factory))
        {
            var before=await version.ReadAsync();DatabaseInitializer.EnsureCreated(owner.Factory);
            using var reopened=new LibraryRevision(owner.Factory);Check(await reopened.ReadAsync()==before,"Persistent revisions survive reopening and additive migration");
        }
        var expiringKey=await owner.Collab.InviteAsync(collection.RootId,"Expired",new(),DateTime.UtcNow.AddDays(1),true);
        await owner.Collab.ChangeAsync(s=>{var i=s.Grants.FindIndex(g=>g.Label=="Expired");s.Grants[i]=s.Grants[i] with{ExpiresUtc=DateTime.UtcNow.AddMinutes(-1)};});
        try{await client.CatalogAsync(new(Guid.NewGuid(),"Expired",address,expiringKey,true));throw new Exception("Expected expired key failure");}catch(UnauthorizedAccessException){Console.WriteLine("PASS: expired invitations cannot access a catalog");}
        var grant=(await owner.Collab.ReadAsync()).Grants.Single(g=>g.Label=="Kollege");await owner.Collab.RevokeAsync(grant.Id);
        try{await client.CatalogAsync(peer);throw new Exception("Expected revoked key failure");}catch(UnauthorizedAccessException){Console.WriteLine("PASS: revoked invitation rejected immediately");}
        Check(await owner.Tracks.GetByIdAsync(privateId)!=null,"Unshared owner data unchanged");
        await server.StopAsync();Console.WriteLine("Collaboration checks completed; isolated fixtures: "+directory);
    }
    private sealed class BadHashHandler:HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {var response=new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent([1,2,3])};response.Headers.Add("X-Cratebase-Sha256",new string('0',64));return Task.FromResult(response);}
    }
    private sealed class SlowHandler(SlowStream stream):HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {var response=new HttpResponseMessage(HttpStatusCode.OK){Content=new StreamContent(stream)};response.Content.Headers.ContentLength=1000;response.Headers.Add("X-Cratebase-Sha256",new string('0',64));return Task.FromResult(response);}
    }
    private sealed class SlowStream:Stream
    {
        public TaskCompletionSource<bool> Started {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override bool CanRead=>true;public override bool CanWrite=>false;public override bool CanSeek=>false;
        public override long Length=>1000;public override long Position{get=>0;set=>throw new NotSupportedException();}
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken ct=default){Started.TrySetResult(true);await Task.Delay(Timeout.Infinite,ct);return 0;}
        public override int Read(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
        public override void Flush(){}public override long Seek(long value,SeekOrigin origin)=>throw new NotSupportedException();public override void SetLength(long value)=>throw new NotSupportedException();public override void Write(byte[] value,int offset,int count)=>throw new NotSupportedException();
    }
    private static void WriteTone(string path)
    {
        using var writer=new BinaryWriter(File.Create(path));const int samples=88200;
        writer.Write("RIFF"u8);writer.Write(36+samples*2);writer.Write("WAVEfmt "u8);writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(44100);writer.Write(88200);writer.Write((short)2);writer.Write((short)16);writer.Write("data"u8);writer.Write(samples*2);
        for(var i=0;i<samples;i++)writer.Write((short)(Math.Sin(i*2*Math.PI*220/44100)*4000));
    }
}
