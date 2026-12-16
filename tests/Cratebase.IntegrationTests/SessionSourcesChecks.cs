using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Cratebase.Core.Models;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Scanning;
using Cratebase.Server;
using Cratebase.Tagging;
internal static class SessionSourcesChecks
{
    private sealed class Fixture: IAsyncDisposable
    {
        public required string Directory;public required TrackRepository Tracks;public required LibraryRootRepository Roots;public required PlaylistRepository Lists;public required LibraryQuery Query;public required LibraryServer Server;public required Uri Address;public required ServerSettings Settings;
        public Collaboration Store=>Server.Collaboration!;
        public static async Task<Fixture> Create()
        {
            var dir=Path.Combine(Path.GetTempPath(),"Cratebase-session-"+Guid.NewGuid().ToString("N"));System.IO.Directory.CreateDirectory(dir);
            var factory=new SqliteConnectionFactory(Path.Combine(dir,"library.db"));DatabaseInitializer.EnsureCreated(factory);
            var tracks=new TrackRepository(factory);var roots=new LibraryRootRepository(factory);var lists=new PlaylistRepository(factory);var query=new LibraryQuery(factory);
            var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();var port=((IPEndPoint)listener.LocalEndpoint).Port;listener.Stop();
            var settings=new ServerSettings{Port=port,WebEnabled=true,AllowLan=false,FfmpegPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","tools","ffmpeg.exe")};
            var server=new LibraryServer(tracks,roots,lists,query,new TargetActions(tracks,roots,lists,new TagLibTagReader(),query),new JsonFavoriteProfileStore(Path.Combine(dir,"favorites.json")),Path.Combine(dir,"streams"),new LibraryRevision(factory),collaborationState:new WorkspaceStateStore(factory));
            await server.StartAsync(settings);return new(){Directory=dir,Tracks=tracks,Roots=roots,Lists=lists,Query=query,Server=server,Settings=settings,Address=new($"http://127.0.0.1:{port}/")};
        }
        public ValueTask DisposeAsync()=>Server.DisposeAsync();
    }
    public static async Task RunAsync()
    {
        await using var host=await Fixture.Create();await using var owner=await Fixture.Create();await using var guest=await Fixture.Create();
        var shared=await host.Store.CreateAsync("Shared Collection");await host.Store.EnableSharedAsync(shared.RootId,Path.Combine(host.Directory,"shared"));
        var guestShared=await guest.Store.CreateAsync("Shared Collection");await guest.Store.EnableSharedAsync(guestShared.RootId,Path.Combine(guest.Directory,"shared"));
        var ownerKey=await host.Store.InviteAsync(shared.RootId,"Participant B",new(true,true,true,true),DateTime.UtcNow.AddHours(1),true,encrypted:true);
        var guestKey=await host.Store.InviteAsync(shared.RootId,"Participant C",new(true,true,true,true),DateTime.UtcNow.AddHours(1),true,encrypted:true);
        var publicFolder=Path.Combine(owner.Directory,"public");var privateFolder=Path.Combine(owner.Directory,"private");System.IO.Directory.CreateDirectory(publicFolder);System.IO.Directory.CreateDirectory(privateFolder);
        var publicId=await AddTone(owner,publicFolder,"Offered Techno",180);var privateId=await AddTone(owner,privateFolder,"DO NOT SHARE",330);
        await owner.Query.SetFlagAsync([publicId],"dark",true);await owner.Query.RecordPersonalFlagAsync([publicId],"dark",true);await owner.Query.SetFlagAsync([privateId],"banger",true);
        using var publishing=new CollaborationClient(owner.Store,owner.Tracks,owner.Roots,owner.Lists);using var visiting=new CollaborationClient(guest.Store,guest.Tracks,guest.Roots,guest.Lists);
        var main=await publishing.ConnectAsync("Main room",new(host.Address.ToString(),ownerKey,Encrypted:true),false);
        var viewing=await visiting.ConnectAsync("Main room",new(host.Address.ToString(),guestKey,Encrypted:true),false);
        var localRoot=await owner.Store.LocalSessionRootAsync(main);
        await owner.Store.PublishLocalSessionSourcesAsync(localRoot,new(owner.Settings.Port,[owner.Address.ToString()]),publicFolder);
        await publishing.RefreshSessionSourcesNowAsync(main);await visiting.RefreshSessionSourcesNowAsync(viewing);
        Check(host.Store.AvailableSessionPeers.Any(p=>p.Name.EndsWith("public",StringComparison.Ordinal)),"Host desktop discovers incoming participant folder announcements too");
        Check(guest.Store.AvailableSessionPeers.Length==2&&(await guest.Store.ReadAsync()).Connections.Count==1,"Native participant discovers personal collection and selected folder without persisting permanent extra invitations");
        var folderPeer=guest.Store.AvailableSessionPeers.Single(p=>p.Name.EndsWith("public",StringComparison.Ordinal));var personalPeer=guest.Store.AvailableSessionPeers.Single(p=>p.Name.Contains("Persönliche Collection"));
        var nativePage=await visiting.PageAsync(folderPeer,folderPeer.Cached!.RootId);Check(nativePage.Tracks.Length==1&&nativePage.Tracks[0].Id==publicId,"Native session folder browser sees only explicitly offered tracks");
        Check(folderPeer.Cached.SourceKind=="folder"&&personalPeer.Cached!.SourceKind=="collection","Remote catalog distinguishes filesystem folders from collections");
        var ownPage=await visiting.PageAsync(personalPeer,personalPeer.Cached!.RootId);Check(ownPage.Tracks.Length==1&&ownPage.Tracks[0].Id==publicId&&ownPage.Tracks[0].Dark,"Personal collection exposes the owner's own tags instead of another author's effective flags");
        using var browser=new HttpClient(new HttpClientHandler{CookieContainer=new CookieContainer()}){BaseAddress=host.Address};browser.DefaultRequestHeaders.Add("Origin",host.Address.GetLeftPart(UriPartial.Authority));browser.DefaultRequestHeaders.Add("X-Cratebase-Web","1");
        (await browser.PostAsJsonAsync("web/login",new{invitation=CollabPairing.Encode(new(host.Address.ToString(),guestKey,Encrypted:true))})).EnsureSuccessStatusCode();
        var session=await browser.GetFromJsonAsync<JsonElement>("web/session");var sources=session.GetProperty("sources").EnumerateArray().ToArray();var source=sources.Single(s=>s.TryGetProperty("remote",out var remote)&&remote.GetBoolean()&&s.GetProperty("kind").GetString()=="folder");var index=source.GetProperty("index").GetInt32();
        Check(!session.GetRawText().Contains(ownerKey)&&!session.GetRawText().Contains("invitation",StringComparison.OrdinalIgnoreCase),"Browser discovers session sources without receiving participant capability secrets");
        var catalog=(await browser.GetFromJsonAsync<CollabCatalog>($"web/api/catalog?source={index}"))!;
        var page=(await browser.GetFromJsonAsync<CollabPage>($"web/api/tracks?source={index}&node={catalog.RootId}"))!;Check(page.Tracks.Length==1&&page.Tracks[0].Id==publicId,"Web session source appears through the scoped encrypted peer gateway");
        var denied=await browser.GetAsync($"web/api/file/{privateId}?source={index}");Check(!denied.IsSuccessStatusCode,"Session proxy cannot fetch guessed IDs outside the selected folder");
        Check((await guest.Query.TotalsAsync(new(new(LibraryTargetKind.Collection,"All")))).Count==0,"Browsing another participant does not download or clone their music library");
        var room=(await browser.GetFromJsonAsync<CollabRoomState>("web/api/room?source=0"))!;
        var play=await browser.PostAsJsonAsync("web/api/room-add",new{fromSource=index,roomSource=0,trackId=publicId,node=catalog.RootId,action="play",revision=room.Revision,operation=Guid.NewGuid()});if(!play.IsSuccessStatusCode)throw new Exception(await play.Content.ReadAsStringAsync());
        room=(await play.Content.ReadFromJsonAsync<CollabRoomState>())!;Check(room.Track?.Title=="Offered Techno"&&room.Playing,"A track from another participant can play in the existing shared room");
        using(var audio=await browser.GetAsync($"web/api/stream/{room.Track!.Id}?source=0")){audio.EnsureSuccessStatusCode();Check(audio.Content.Headers.ContentType?.MediaType=="audio/mpeg"&&(await audio.Content.ReadAsByteArrayAsync()).Length>1000,"Room listeners receive real transcoded audio for the remote track");}
        Check((await host.Query.TotalsAsync(new(new(LibraryTargetKind.Collection,"All")))).Count==0,"Unclaimed room cache is excluded from the host's main library");
        (await browser.PostAsJsonAsync($"web/api/reviews?source={index}&track={publicId}",new CollabPersonalTags(Uplifting:true))).EnsureSuccessStatusCode();
        var hostShared=await host.Query.QueryAsync(new(new(LibraryTargetKind.PlaylistFolder,"Shared",shared.RootId)));Check(hostShared.Count==1&&hostShared[0].Uplifting,"A participant's tag enrolls an original-quality copy into the shared collection");
        Check((await host.Query.TotalsAsync(new(new(LibraryTargetKind.PersonalCollection,"Personal")))).Count==0,"A friend's session tags never become the host's personal collection");
        var remote=nativePage.Tracks[0];await visiting.PublishReviewAsync(folderPeer,remote.Id,new(Oldschool:true));await visiting.SavePersonalAsync(folderPeer.Cached!.HostId,remote,new(Oldschool:true));
        var personal=await guest.Query.QueryAsync(new(new(LibraryTargetKind.PersonalCollection,"Personal")));Check(personal.Count==1&&personal[0].Oldschool&&!personal[0].Dark,"Native self-tagging imports into local shared storage and personal selection without claiming the owner's tags");
        await owner.Store.RemoveLocalSessionSourcesAsync(localRoot);await publishing.RefreshSessionSourcesNowAsync(main);
        Check(host.Store.AvailableSessionPeers.Length==0,"Host desktop removes withdrawn participant sources");
        var updated=await browser.GetFromJsonAsync<JsonElement>("web/session");Check(updated.GetProperty("sources").GetArrayLength()==1&&!(await browser.GetAsync($"web/api/tracks?source={index}&node={catalog.RootId}")).IsSuccessStatusCode,"Leaving or withdrawing removes session sources and immediately denies old browser bindings");
    }
    private static async Task<long> AddTone(Fixture f,string directory,string title,int hz)
    {
        var file=Path.Combine(directory,title+".wav");using(var writer=new BinaryWriter(File.Create(file))){var samples=44100*8;writer.Write("RIFF"u8);writer.Write(36+samples*2);writer.Write("WAVEfmt "u8);writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(44100);writer.Write(88200);writer.Write((short)2);writer.Write((short)16);writer.Write("data"u8);writer.Write(samples*2);for(var i=0;i<samples;i++)writer.Write((short)(Math.Sin(i*2*Math.PI*hz/44100)*200));}
        var root=await f.Roots.AddOrGetAsync(directory,Path.GetFileName(directory));return await f.Tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath=Path.GetFileName(file),Title=title,Artist="Participant",GenreRaw="Techno",DurationMs=8000,Format="wav",FileSizeBytes=new FileInfo(file).Length,FileModifiedAtUtc=File.GetLastWriteTimeUtc(file)});
    }
    private static void Check(bool condition,string text){if(!condition)throw new Exception(text);Console.WriteLine("PASS: "+text);}
}
