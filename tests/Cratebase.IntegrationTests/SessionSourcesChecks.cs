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
        public async Task RestartAsync()
        {
            await Server.DisposeAsync();var factory=new SqliteConnectionFactory(Path.Combine(Directory,"library.db"));DatabaseInitializer.EnsureCreated(factory);
            Server=new LibraryServer(Tracks,Roots,Lists,Query,new TargetActions(Tracks,Roots,Lists,new TagLibTagReader(),Query),new JsonFavoriteProfileStore(Path.Combine(Directory,"favorites.json")),Path.Combine(Directory,"streams"),new LibraryRevision(factory),collaborationState:new WorkspaceStateStore(factory));
            await Server.StartAsync(Settings);
        }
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
        host.Server.EnableHeadlessHomeAssistant();await host.Store.SetDesktopListeningAsync(true,true,CancellationToken.None,shared.RootId);
        using(var ha=new HttpClient{BaseAddress=host.Address})
        {
            ha.DefaultRequestHeaders.Authorization=new("Bearer",host.Settings.AccessKey);
            var browse=(await ha.GetFromJsonAsync<LibraryServer.HaLibraryPage>("api/home-assistant/library"))!;
            var offered=browse.Items.Single(i=>i.Title.StartsWith(publicFolder,StringComparison.Ordinal));
            var remotePage=(await ha.GetFromJsonAsync<LibraryServer.HaLibraryPage>("api/home-assistant/library?node="+Uri.EscapeDataString(offered.Id)))!;
            var chosen=remotePage.Items.Single(i=>i.Playable);var response=await ha.PostAsJsonAsync("api/home-assistant/play",new LibraryServer.HaPlay(chosen.Id));if(!response.IsSuccessStatusCode)throw new Exception(await response.Content.ReadAsStringAsync());
            var haState=await response.Content.ReadFromJsonAsync<JsonElement>();Check(haState.GetProperty("title").GetString()=="Offered Techno"&&haState.GetProperty("playing").GetBoolean(),"HA on the central host browses an online PC's folder and plays its selected song in the shared room");
        }
        await owner.Store.RemoveLocalSessionSourcesAsync(localRoot);await publishing.RefreshSessionSourcesNowAsync(main);
        Check(host.Store.AvailableSessionPeers.Length==0,"Host desktop removes withdrawn participant sources");
        var updated=await browser.GetFromJsonAsync<JsonElement>("web/session");Check(updated.GetProperty("sources").GetArrayLength()==1&&!(await browser.GetAsync($"web/api/tracks?source={index}&node={catalog.RootId}")).IsSuccessStatusCode,"Leaving or withdrawing removes session sources and immediately denies old browser bindings");
    }
    public static async Task RunPcSetupAsync()
    {
        await CheckFolderIndexAsync();
        await CheckStorageAsync();
        await using var host=await Fixture.Create();await using var guest=await Fixture.Create();
        var hostCollection=await host.Store.CreateAsync("Shared Collection");await host.Store.EnableSharedAsync(hostCollection.RootId,Path.Combine(host.Directory,"shared"));
        var hostFolder=Path.Combine(host.Directory,"Musik");var guestFolder=Path.Combine(guest.Directory,"Musik");var hostPrivate=Path.Combine(host.Directory,"privat");var guestPrivate=Path.Combine(guest.Directory,"privat");
        foreach(var folder in new[]{hostFolder,guestFolder,hostPrivate,guestPrivate})System.IO.Directory.CreateDirectory(folder);
        var hostId=await AddTone(host,hostFolder,"Baka selected",180);var guestId=await AddTone(guest,guestFolder,"MrsHetzer selected",220);var privateHostId=await AddTone(host,hostPrivate,"PRIVATE BAKA",330);await AddTone(guest,guestPrivate,"PRIVATE MRS",440);
        var group=await host.Lists.CreateAsync("VirtualDJ · Test",PlaylistNodeType.Folder,null);var sub=await host.Lists.CreateAsync("Techno",PlaylistNodeType.Folder,group.Id);var list=await host.Lists.CreateAsync("Dark",PlaylistNodeType.Playlist,sub.Id);await host.Lists.AddTracksAsync(list.Id,[hostId]);
        var hChoices=await host.Server.PcShareChoicesAsync();var gChoices=await guest.Server.PcShareChoicesAsync();
        var setup=await host.Server.CreatePcHostAsync(host.Address.ToString()+"web/","Baka",[hChoices.Single(c=>c.Target.Path==hostFolder).Key,"dj","club"]);
        var offeredBefore=await host.Store.ReadAsync();var grantCount=offeredBefore.Grants.Count;await host.Store.PublishSessionChoicesAsync(hostCollection.RootId,new(host.Settings.Port,[host.Address.ToString()]),offeredBefore.SessionShareSelections[hostCollection.RootId]);
        Check((await host.Store.ReadAsync()).Grants.Count==grantCount,"Refreshing grouped DJ/Club shares retains existing invitations instead of constantly replacing sources");
        var decoded=CollabPairing.Decode(setup.Invitation!);Check(decoded.PcSetup&&decoded.Address==host.Address.ToString(),"Wizard creates a directly usable web invitation; /web/ addresses normalize to the existing host port");
        var tested=await guest.Server.TestPcInvitationAsync(setup.Invitation!);Check(tested.OwnerName=="Baka","A full copied web link can be tested without manually unpacking invitation codes");
        var joined=await guest.Server.JoinPcHostAsync(setup.Invitation!,"MrsHetzer",[gChoices.Single(c=>c.Target.Path==guestFolder).Key],collectionDirectory:Path.Combine(guest.Directory,"shared"));
        var guestState=await guest.Store.ReadAsync();var hostState=await host.Store.ReadAsync();
        Check(guestState.Relay.Enabled&&new Uri(guestState.Relay.Address).Authority==host.Address.Authority,"The joining PC uses the already reachable host as its outbound-only relay");
        var reciprocal=guestState.ReciprocalInvitations[joined.Peer!.Id];
        Check(reciprocal.Addresses!.All(a=>a.StartsWith(host.Address+"share/",StringComparison.Ordinal)),"Every return route points to the host; no guest LAN address, extra forwarded port or P2P traversal is needed");
        var hRemote=hostState.Connections.Single(p=>p.Cached?.SourceKind=="folder"&&p.Cached.OwnerName=="MrsHetzer");var gRemote=guestState.Connections.Single(p=>p.Cached?.SourceKind=="folder"&&p.Cached.OwnerName=="Baka");
        using var hClient=new CollaborationClient(host.Store,host.Tracks,host.Roots,host.Lists);using var gClient=new CollaborationClient(guest.Store,guest.Tracks,guest.Roots,guest.Lists);
        var hPage=await hClient.PageAsync(hRemote,hRemote.Cached!.RootId);var gPage=await gClient.PageAsync(gRemote,gRemote.Cached!.RootId);
        Check(hPage.Tracks.Single().Id==guestId&&gPage.Tracks.Single().Id==hostId,"Both desktops browse the other's selected folder through the connection");
        Check(hRemote.Cached.SourcePathLabel==guestFolder&&gRemote.Cached.SourcePathLabel==hostFolder,"Remote catalogs expose the explicitly selected folder label and the correct owner");
        var root=Cratebase.App.Desktop.Views.WorkspaceWindow.BuildRemoteBrowserRoot(hRemote);Check(root.Target.Name==guestFolder+" · Remote MrsHetzer","The normal folder tree displays Path · Remote Owner");
        var remoteGroup=guestState.Connections.Single(p=>p.Cached?.Name=="VirtualDJ · Test");var hierarchy=Cratebase.App.Desktop.Views.WorkspaceWindow.BuildRemoteBrowserRoot(remoteGroup);Check(hierarchy.Children.Single().Children.Single().Target.Name=="Dark","Remote collection subfolders and playlists retain their complete hierarchy");
        using(var audio=await hClient.StreamAsync(hRemote,guestId,160)){Check((await audio.Content.ReadAsByteArrayAsync()).Length>1000,"Host streams real audio back from the guest over the outbound relay");}
        LibVLCSharp.Shared.Core.Initialize();
        using(var input=await CollabRangeStream.OpenAsync(hClient,hRemote,guestId,320,CancellationToken.None))
        using(var player=new Cratebase.Audio.LibVlcAudioPlayer())
        {
            player.Volume=0;player.LoadStream(input);player.Play();
            var until=DateTime.UtcNow.AddSeconds(12);
            while(DateTime.UtcNow<until&&player.Position.TotalMilliseconds<200)await Task.Delay(50);
            Check(player.Position.TotalMilliseconds>=200,"Native desktop decoder actually plays authenticated range audio over the reverse relay");
        }
        Check((await guest.Query.TotalsAsync(new(new(LibraryTargetKind.Collection,"All")))).Count==2,"Browsing a music folder does not copy the other machine's complete library");
        var localRoot=await guest.Store.LocalSessionRootAsync(joined.Peer);var remoteRoot=decoded.SharedId!.Value;var rootId=(await host.Store.ReadAsync()).Collections.Single(c=>c.Id==remoteRoot).RootId;
        var marked=await gClient.SetRemoteFlagAsync(gRemote,gPage.Tracks.Single(),"dark",true);
        var savedRoots=await guest.Roots.GetAllAsync();var ownRoot=savedRoots.Single(r=>r.Id==marked.Local.LibraryRootId);var ownFile=Path.GetFullPath(Path.Combine(ownRoot.Path,marked.Local.RelativePath));
        Check(ownFile.StartsWith(Path.GetFullPath(guest.Directory)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&File.Exists(ownFile),"Tagging a remote song automatically saves a real copy in this client's collection directory");
        Check((await guest.Query.QueryAsync(new(new(LibraryTargetKind.PersonalCollection,"Personal")))).Any(t=>t.Id==marked.Local.Id&&t.Dark),"The downloaded track appears in the tagger's personal collection");
        var clubbed=await gClient.SetRemoteFlagAsync(gRemote,gPage.Tracks.Single(),"club",true);Check(clubbed.Local.Id==marked.Local.Id&&(await guest.Query.QueryAsync(new(new(LibraryTargetKind.ClubCollection,"Club")))).Any(t=>t.Id==clubbed.Local.Id),"Further tags reuse the same copy; Club membership is applied without another download");
        File.Delete(ownFile);var recovered=await gClient.SetRemoteFlagAsync(gRemote,gPage.Tracks.Single(),"banger",true);var recoveredRoot=(await guest.Roots.GetAllAsync()).Single(r=>r.Id==recovered.Local.LibraryRootId);
        Check(File.Exists(Path.Combine(recoveredRoot.Path,recovered.Local.RelativePath))&&recovered.Local.Dark&&recovered.Local.ClubReady&&recovered.Local.Banger,"A deleted local copy is fetched again while preserving all of this user's own tags");
        var hostOriginal=await host.Tracks.GetByIdAsync(hostId);Check(hostOriginal!=null,"Remote tagging leaves the owner's original track in place");
        var readKey=await host.Store.InviteSourceAsync(new(LibraryTargetKind.Directory,"Nur ansehen",Path:hostPrivate),"No copy",new(true),DateTime.UtcNow.AddHours(1),true);
        var readPeer=await gClient.ConnectAsync("No copy",new(host.Address.ToString(),readKey,Encrypted:true),false);var readTrack=await gClient.TrackAsync(readPeer,privateHostId);
        try{await gClient.SetRemoteFlagAsync(readPeer,readTrack,"dark",true);throw new Exception("Copy-disabled source was silently tagged");}catch(IOException){}
        Check(!(await guest.Store.ReadAsync()).PersonalTags.ContainsKey(Collaboration.TrackIdentity((await host.Store.ReadAsync()).HostId,privateHostId)),"Without copy permission no successful own tag is recorded for an unavailable local song");
        await gClient.RefreshSessionSourcesNowAsync(joined.Peer);
        Check(host.Store.AvailableSessionPeers.Any(p=>p.Cached?.OwnerName=="MrsHetzer"&&p.Cached.SourceKind=="folder"),"Participant folders also appear automatically among shared-session offers");
        var invite=(await host.Store.ReadAsync()).Grants.Single(g=>g.RootId==rootId&&g.KeyHash==Collaboration.Hash(decoded.Key));await host.Store.UpdateRightsAsync(invite.Id,invite.Rights,label:"tmb");
        var currentRoom=await gClient.RoomAsync(joined.Peer);var changed=await gClient.RoomCommandAsync(joined.Peer,new("mode",currentRoom.Revision,Guid.NewGuid(),PlaybackMode:"order"));Check(changed.ChangedBy=="MrsHetzer","The actor is the authenticated client's chosen name, not the old invitation label tmb");
        await host.Server.SetListeningModeAsync(true,true,selectedRoot:rootId);
        await host.Store.ControlHostRoom(new("pause"),new StreamCache(Path.Combine(host.Directory,"control-cache")),host.Settings,default);
        Check((await host.Server.ReadListeningRoomAsync(rootId)).ChangedBy=="Baka","The host's own controls use its native identity instead of selecting the first guest invitation named tmb");
        guest.Store.HostPresence(true,"Song","Artist");await gClient.UpdatePresenceAsync(joined.Peer,true);var participants=await host.Store.DesktopParticipantsAsync(rootId);
        Check(participants.Any(p=>p.Name=="MrsHetzer"&&p.Listening),"Real desktop playback reports the correct participant as listening");
        guest.Store.HostPresence(false);await gClient.UpdatePresenceAsync(joined.Peer,false);participants=await host.Store.DesktopParticipantsAsync(rootId);Check(participants.Any(p=>p.Name=="MrsHetzer"&&!p.Listening),"A paused desktop remains connected without claiming to listen");
        var map=(System.Collections.IDictionary)typeof(Collaboration).GetField("listeners",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(host.Store)!;
        foreach(System.Collections.DictionaryEntry entry in map)if(((CollabPresence)entry.Value!).Name=="MrsHetzer")map[entry.Key]=((CollabPresence)entry.Value!) with{Listening=true,LastSeenUtc=DateTime.UtcNow.AddSeconds(-20)};
        participants=await host.Store.DesktopParticipantsAsync(rootId);Check(participants.Where(p=>p.Name=="MrsHetzer").All(p=>!p.Listening&&p.Status=="unconfirmed"),"Stale presence is explicitly unconfirmed instead of being presented as active listening");
        using var web=new HttpClient();var route=CollabRelayAgent.ShareAddress(guestState.Relay);
        using(var bad=new HttpRequestMessage(HttpMethod.Post,guestState.Relay.Address+$"relay/v1/{guestState.Relay.DeviceId:N}/poll")){bad.Headers.Authorization=new("Bearer",new string('F',64));Check((await web.SendAsync(bad)).StatusCode==HttpStatusCode.Unauthorized,"Guessing a reverse device ID never grants access to its request queue");}
        await host.Store.RevokeAsync(invite.Id);Check((await web.GetAsync(route+"api/collab/v1/catalog")).StatusCode==HttpStatusCode.ServiceUnavailable,"Revoking the invitation immediately removes its reverse relay registration");
        Console.WriteLine("PASS: two-PC wizard, host-only reachability, bidirectional folders/audio, playlist hierarchy, real actor names, presence and revocation");
    }
    public static async Task RunSessionResumeAsync()
    {
        await using var host=await Fixture.Create();await using var guest=await Fixture.Create();
        var group=await host.Store.CreateAsync("Shared Collection");await host.Store.EnableSharedAsync(group.RootId,Path.Combine(host.Directory,"collection"));
        var folder=Path.Combine(guest.Directory,"Music");Directory.CreateDirectory(folder);var id=await AddTone(guest,folder,"Remote resume fixture",220,120);
        var next=await AddTone(guest,folder,"Remote continuation fixture",330,120);
        var setup=await host.Server.CreatePcHostAsync(host.Address.ToString(),"Host",["personal"]);
        var joined=await guest.Server.JoinPcHostAsync(setup.Invitation!,"Laptop",[(await guest.Server.PcShareChoicesAsync()).Single(c=>c.Target.Path==folder).Key],collectionDirectory:Path.Combine(guest.Directory,"collection"));
        using(var client=new CollaborationClient(guest.Store,guest.Tracks,guest.Roots,guest.Lists))await client.RefreshSessionSourcesNowAsync(joined.Peer!);
        await host.Server.SetListeningModeAsync(true,true,selectedRoot:group.RootId);
        var source=host.Store.AvailableSessionPeers.Single(p=>p.Cached?.SourcePathLabel==folder);
        await host.Server.PlayRemoteSourceAsync(source,id,source.Cached!.RootId,"",0);
        await host.Server.ReadListeningRoomAsync(group.RootId,new("seek",0,Guid.NewGuid(),PositionMs:7000));
        var before=await host.Server.ReadListeningRoomAsync(group.RootId);
        Check(before.Playing&&before.Track?.Title=="Remote resume fixture","The host initially plays an authorized remote session-cache track");
        await guest.Server.StopAsync();await host.RestartAsync();await host.Server.RestoreDesktopSessionAsync();
        var pending=await host.Server.ReadListeningRoomAsync(group.RootId);
        Check(pending.Track==null&&pending.MixStatus?.Contains("wieder verbunden")==true,"An offline source leaves a reconnecting room rather than destroying its resume queue");
        await host.RestartAsync(); // Even a second shutdown while waiting must preserve the first saved queue.
        await host.Server.RestoreDesktopSessionAsync();await guest.RestartAsync();await guest.Server.RestoreDesktopSessionAsync();
        host.Server.StartPeerSynchronization();guest.Server.StartPeerSynchronization();
        async Task<CollabRoomState> WaitTrack(string title)
        {
            var until=DateTime.UtcNow.AddSeconds(50);
            while(true){var state=await host.Server.ReadListeningRoomAsync(group.RootId);if(state.Track?.Title==title)return state;if(DateTime.UtcNow>until)throw new TimeoutException("Automatic session resume: "+state.MixStatus);await Task.Delay(250);}
        }
        var restored=await WaitTrack("Remote resume fixture");
        Check(restored.Playing&&restored.PositionMs>=7000&&restored.PositionMs<15000&&restored.Queue[restored.Index].Id==before.Queue[before.Index].Id,"A later-online PC is reconnected by the real background workers; the same queue entry resumes without counting offline time");
        var sessionRoom=((System.Collections.IDictionary)typeof(Collaboration).GetField("rooms",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(host.Store)!)[group.RootId]!;
        var origin=sessionRoom.GetType().GetField("Source")!.GetValue(sessionRoom)!;
        Check(origin.GetType().GetField("SessionSourceId")!.GetValue(origin)!=null,"Automatic continuation retains the remote source, offset and source identity after restart");
        await host.Server.ReadListeningRoomAsync(group.RootId,new("pause",0,Guid.NewGuid()));await host.RestartAsync();await host.Server.RestoreDesktopSessionAsync();host.Server.StartPeerSynchronization();
        restored=await WaitTrack("Remote resume fixture");Check(!restored.Playing,"A deliberately paused shared room remains paused after reconnecting");
        await guest.Server.StopAsync();await host.RestartAsync();await host.Server.RestoreDesktopSessionAsync();
        await host.Server.ReadListeningRoomAsync(group.RootId,new("clear",0,Guid.NewGuid()));await host.RestartAsync();
        Check((await host.Server.ReadListeningRoomAsync(group.RootId)).Track==null,"An explicit clear while the former source is offline stays cleared after restart");
        var ownFolder=Path.Combine(host.Directory,"Own Music");Directory.CreateDirectory(ownFolder);var ownId=await AddTone(host,ownFolder,"Own session resume",440,120);
        await host.Store.PublishLocalSessionSourcesAsync(group.RootId,new(host.Address.Port,[host.Address.ToString()]),ownFolder);
        await guest.RestartAsync();await guest.Server.RestoreDesktopSessionAsync();
        using(var client=new CollaborationClient(guest.Store,guest.Tracks,guest.Roots,guest.Lists))await client.RefreshSessionSourcesNowAsync((await guest.Store.ReadAsync()).Connections.Single(p=>p.Id==joined.Peer!.Id));
        var ownOffer=guest.Store.AvailableSessionPeers.Single(p=>p.Cached?.SourcePathLabel==ownFolder);
        await guest.Server.PlayRemoteSourceAsync(ownOffer,ownId,ownOffer.Cached!.RootId,"",0);
        await host.RestartAsync();await host.Server.RestoreDesktopSessionAsync();
        restored=await WaitTrack("Own session resume");
        Check(restored.Playing&&restored.Track?.Id==ownId,"The host restores its own session-shared original directly after its temporary sharing credential was replaced");
    }
    public static async Task RunReconnectLimitsAsync()
    {
        await using var host=await Fixture.Create();await using var guest=await Fixture.Create();
        var group=await host.Store.CreateAsync("Shared Collection");await host.Store.EnableSharedAsync(group.RootId,Path.Combine(host.Directory,"collection"));
        var folder=Path.Combine(host.Directory,"Music");Directory.CreateDirectory(folder);var id=await AddTone(host,folder,"Stored source",220,8);
        var setup=await host.Server.CreatePcHostAsync(host.Address.ToString(),"Home",[(await host.Server.PcShareChoicesAsync()).Single(c=>c.Target.Path==folder).Key]);
        var joined=await guest.Server.JoinPcHostAsync(setup.Invitation!,"Laptop",["personal"],collectionDirectory:Path.Combine(guest.Directory,"collection"));
        var root=await guest.Store.LocalSessionRootAsync(joined.Peer!);var connectionCount=(await guest.Store.ReadAsync()).Connections.Count;
        await guest.RestartAsync();await host.Server.StopAsync();
        await guest.Server.RestoreDesktopSessionAsync();
        Check(guest.Store.DesktopRoomRoot==root&&(await guest.Store.ReadAsync()).Connections.Count==connectionCount,"Restart restores the selected shared room without an online host or another invitation");
        await host.Server.StartAsync(host.Settings);await host.Store.PublishSessionChoicesAsync(group.RootId,new(host.Address.Port,[host.Address.ToString()]),[new(LibraryTargetKind.Directory,"Music",Path:folder)]);
        using var client=new CollaborationClient(guest.Store,guest.Tracks,guest.Roots,guest.Lists);var peer=(await guest.Store.ReadAsync()).Connections.Single(p=>p.Cached?.SourceKind=="folder");
        await guest.Server.PlayRemoteSourceAsync(peer,id,peer.Cached!.RootId,"",0);var playing=await guest.Server.ReadListeningRoomAsync(root);
        Check(playing.Playing&&(await host.Server.ReadListeningRoomAsync(group.RootId)).Track?.Id==id,"The host's own music starts from its original file without downloading its own file back over HTTP");
        var local=playing.Track!.Id;
        await guest.RestartAsync();await guest.Server.RestoreDesktopSessionAsync();
        playing=await guest.Server.ReadListeningRoomAsync(root);
        await guest.Server.ReadListeningRoomAsync(root,new("play",0,Guid.NewGuid(),playing.Track!.Id));
        Check((await guest.Server.ReadListeningRoomAsync(root)).Playing,"A remote current-song play command still resolves after runtime-only audio mappings were lost on restart");
        var remote=await client.TrackAsync(peer,id);var marked=await client.SetRemoteFlagAsync(peer,remote,"dark",true);
        await guest.Lists.AddTracksAsync(await guest.Store.SharedInboxAsync(root),[marked.Local.Id]);
        await guest.Store.ChangeAsync(s=>s.ImportedTracks.Clear());
        await guest.Server.ReadListeningRoomAsync(root,new("play",0,Guid.NewGuid(),marked.Local.Id));
        Check((await host.Server.ReadListeningRoomAsync(group.RootId)).Track?.Title==remote.Title,"A synchronized collection copy resolves by authorized live content identity even before an offline catalog has been populated");
        await guest.Server.SetListeningModeAsync(false,true);await guest.RestartAsync();await guest.Server.RestoreDesktopSessionAsync();
        Check(guest.Store.DesktopRoomRoot==null,"An explicitly selected Solo mode survives restart and is not overridden by automatic joining");
        try{await host.Store.SetTransferLimitsAsync(new(8,128));throw new Exception("Below-minimum limit accepted");}catch(ArgumentException){}
        var rateId=await AddTone(host,folder,"Transfer fixture",440,2);
        await host.Store.SetTransferLimitsAsync(new(64,128));
        using var homeClient=new CollaborationClient(host.Store,host.Tracks,host.Roots,host.Lists);var invitation=CollabPairing.Decode(setup.Invitation!);
        var folderInvite=invitation.Access!.Single(a=>a.Name=="Music");var downloadPeer=await homeClient.OpenSessionSourceAsync(folderInvite);
        async Task<byte[]> Download(string query){using var response=await homeClient.ForwardSessionAsync(downloadPeer,$"file/{rateId}"+query,HttpMethod.Get,null,null,default);return await response.Content.ReadAsByteArrayAsync();}
        var watch=System.Diagnostics.Stopwatch.StartNew();var downloads=await Task.WhenAll(Download(""),Download(""));watch.Stop();
        Check(watch.Elapsed.TotalSeconds>=4&&downloads[0].SequenceEqual(downloads[1]),"The upload cap is shared by concurrent background downloads and preserves every byte ("+watch.Elapsed.TotalSeconds.ToString("F1")+" s)");
        watch.Restart();var interactive=await Download("?interactive=1");watch.Stop();Check(watch.Elapsed.TotalSeconds<1.5&&interactive.SequenceEqual(downloads[0]),"Interactive playback data bypasses the background queue while maintaining the same bytes");
        await host.Store.SetTransferLimitsAsync(new(4096,128));await guest.Store.SetTransferLimitsAsync(new(96,32));
        using(var receive=new CollaborationClient(guest.Store,guest.Tracks,guest.Roots,guest.Lists))
        using(receive.BackgroundTransfers())
        {
            watch.Restart();using var response=await receive.ForwardSessionAsync(peer,$"file/{rateId}",HttpMethod.Get,null,null,default);var received=await response.Content.ReadAsByteArrayAsync();watch.Stop();
            Check(watch.Elapsed.TotalSeconds>=4&&received.SequenceEqual(downloads[0]),"The receiving PC independently caps background downloads and preserves the original bytes");
        }
        await guest.Store.SetTransferLimitsAsync(new(96,192,false));await guest.RestartAsync();
        Check((await guest.Store.ReadAsync()).TransferLimits==new PeerTransferLimits(96,192,false),"Per-PC bandwidth settings and the automatic-copy switch persist across restart");
        var mislabeled=await AddTone(host,folder,"Header fixture",330,2);var fixture=(await host.Tracks.GetByIdAsync(mislabeled))!;
        var wav=Path.Combine(folder,fixture.RelativePath);var mp3=Path.ChangeExtension(wav,".mp3");File.Move(wav,mp3);await host.Tracks.RelocateFileAsync(mislabeled,fixture.LibraryRootId,Path.GetFileName(mp3));
        fixture.RelativePath=Path.GetFileName(mp3);fixture.Format="mp3";await host.Tracks.UpsertAsync(fixture);
        await guest.Store.SetTransferLimitsAsync(new(96,32,false));
        using(var transfer=new CollaborationClient(guest.Store,guest.Tracks,guest.Roots,guest.Lists))
        {
            var destination=Path.Combine(guest.Directory,"format-check");Directory.CreateDirectory(destination);watch.Restart();var imported=await transfer.ImportTrackAsync(peer,peer.Cached!,await transfer.TrackAsync(peer,mislabeled),destination);watch.Stop();
            Check(watch.Elapsed.TotalSeconds>=4,"Explicit original-file imports also respect the receiving PC's background download cap");
            Check(imported.Format=="wav"&&imported.RelativePath.Split('/').Length==3&&File.ReadAllBytes(Path.Combine(destination,imported.RelativePath)).SequenceEqual(File.ReadAllBytes(mp3)),"Imports correct a misleading audio extension from the file header, use Genre/Artist/Title and preserve every original byte");
        }
        await CheckStorageAsync();
        Check(Path.GetFileName(Collaboration.DefaultCollectionDirectory(""))=="Cratebase","Fresh installations use one Music/Cratebase directory");
    }
    public static async Task RunOwnProfileAsync()
    {
        await using var host=await Fixture.Create();await using var guest=await Fixture.Create();
        var group=await host.Store.CreateAsync("Shared Collection");await host.Store.EnableSharedAsync(group.RootId,Path.Combine(host.Directory,"collection"));
        var folder=Path.Combine(host.Directory,"Music");Directory.CreateDirectory(folder);var id=await AddTone(host,folder,"My original",220);
        var only=await AddTone(host,folder,"Only own mark",440);await host.Query.SetFlagAsync([only],"dark",true);await host.Query.RecordPersonalFlagAsync([only],"dark",true);
        await host.Query.SetFlagAsync([id],"dark",true);await host.Query.RecordPersonalFlagAsync([id],"dark",true);
        // A flag inherited from another listener is deliberately not a personal mark.
        await host.Query.SetFlagAsync([id],"club",true);
        await host.Store.SetCustomTagNameAsync("custom1","Frost Vibes");
        var setup=await host.Server.CreatePcHostAsync(host.Address.ToString(),"DJBaka",[(await host.Server.PcShareChoicesAsync()).Single(c=>c.Target.Path==folder).Key]);
        var joined=await guest.Server.JoinPcHostAsync(setup.Invitation!,"DJBaka-KatLap",["personal"],collectionDirectory:Path.Combine(guest.Directory,"collection"));
        using var client=new CollaborationClient(guest.Store,guest.Tracks,guest.Roots,guest.Lists);
        Check(Cratebase.App.Desktop.Views.OwnProfileWindow.NamesSuggestOwnDevice("DJBaka","DJBaka-KatLap")&&!Cratebase.App.Desktop.Views.OwnProfileWindow.NamesSuggestOwnDevice("DJBaka","MrsHetzer"),"Similar device names suggest own-device pairing without identifying a different person as the owner");
        Check((await guest.Store.ReadAsync()).OwnProfiles.Count==0,"A matching name never automatically grants access to personal tags");
        try{await client.PairOwnProfileAsync(joined.Peer!,"INVALID");throw new Exception("Invalid own-device code accepted");}catch(UnauthorizedAccessException){}
        var expired=host.Store.CreateOwnProfileCode();typeof(Collaboration).GetField("ownCodeExpires",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.SetValue(host.Store,DateTime.UtcNow.AddSeconds(-1));
        try{await client.PairOwnProfileAsync(joined.Peer!,expired);throw new Exception("Expired code accepted");}catch(UnauthorizedAccessException){}
        var code=host.Store.CreateOwnProfileCode();
        await guest.Store.SetCustomTagNameAsync("custom1","Different meaning");
        try{await client.PairOwnProfileAsync(joined.Peer!,code);throw new Exception("Conflicting custom fields merged");}catch(HttpRequestException ex) when(ex.StatusCode==HttpStatusCode.BadRequest){}
        await guest.Store.ChangeAsync(s=>s.CustomTagNames.Remove("custom1"));
        var receipt=await client.PairOwnProfileAsync(joined.Peer!,code);
        try{await client.PairOwnProfileAsync(joined.Peer!,code);throw new Exception("Own-device code reused");}catch(UnauthorizedAccessException){}
        await guest.Store.SynchronizeOwnProfileAsync();
        Check((await guest.Store.ReadAsync()).CustomTagNames.GetValueOrDefault("custom1")=="Frost Vibes","Own custom-tag labels are copied together with the linked personal profile");
        await guest.Store.SetCustomTagNameAsync("custom1","Frost Radio");
        Check((await host.Store.ReadAsync()).CustomTagNames.GetValueOrDefault("custom1")=="Frost Radio","Renaming an own tag from the laptop updates the profile PC too");
        var folderPeer=(await guest.Store.ReadAsync()).Connections.Single(p=>p.Cached?.SourceKind=="folder");var remote=await client.TrackAsync(folderPeer,id);
        var own=Collaboration.OwnRemoteTags(await guest.Store.ReadAsync(),remote.Id>0?folderPeer.Cached!.HostId:Guid.Empty,remote);
        Check(own.Dark==true&&own.Club!=true,"An empty laptop receives the home PC's own tags while somebody else's library flags remain foreign");
        Check((await guest.Query.TotalsAsync(new(new(LibraryTargetKind.Collection,"All")))).Count==0,"Profile synchronization does not download the music library onto an empty laptop");
        Check((await guest.Store.ReadAsync()).HostId!=(await host.Store.ReadAsync()).HostId,"Own-device pairing preserves distinct host/device identities");
        var single=await client.TrackAsync(folderPeer,only);var removed=await client.SetRemoteFlagAsync(folderPeer,single,"dark");
        await guest.Store.SynchronizeOwnProfileAsync();
        Check(removed.Tags.Dark==false&&(await host.Query.PersonalFlagsAsync([only])).GetValueOrDefault(only)?.Contains("dark")!=true,"An empty laptop can remove the only profile-owned mark from a remote song without losing the deletion");
        var cached=await guest.Store.PreparePeerAudioAsync(folderPeer,remote with{ContentHash=null});
        Check((await guest.Query.PersonalFlagsAsync([cached.Id]))[cached.Id].Contains("dark"),"The current remote playback track has real personal ownership for green Mini-Player / WoW buttons");
        await guest.Query.SetFlagAsync([cached.Id],"funny",true);await guest.Query.RecordPersonalFlagAsync([cached.Id],"funny",true);
        await guest.Store.SynchronizeOwnProfileAsync();
        Check((await host.Query.PersonalFlagsAsync([id]))[id].Contains("funny"),"A laptop tag on a private remote playback cache reaches the home original as the same person's own mark");
        await guest.Query.RecordPersonalFlagAsync([cached.Id],"custom1",true);await guest.Query.SetFlagAsync([cached.Id],"custom1",true);await guest.Store.SynchronizeOwnProfileAsync();
        Check((await host.Query.PersonalFlagsAsync([id]))[id].Contains("custom1"),"An own named custom tag reaches the home original with its shared label");
        await host.Query.SetFlagAsync([id],"love",true);await host.Query.RecordPersonalFlagAsync([id],"love",true);
        await guest.Store.SynchronizeOwnProfileAsync();
        Check((await guest.Query.PersonalFlagsAsync([cached.Id]))[cached.Id].Contains("love"),"New home tags travel back to the laptop's playing track");
        await guest.Query.RecordPersonalFlagAsync([cached.Id],"dark",false);await guest.Query.SetFlagAsync([cached.Id],"dark",false);
        await guest.Store.SynchronizeOwnProfileAsync();
        Check(!(await host.Query.PersonalFlagsAsync([id]))[id].Contains("dark"),"Removing a personal tag propagates as a durable deletion instead of being re-added by the other PC");
        var updated=await client.TrackAsync(folderPeer,id);var toggled=await client.SetRemoteFlagAsync(folderPeer,updated,"love");
        Check(toggled.Tags.Love==false,"Clicking a profile-owned green tag in the remote player removes it instead of treating it as somebody else's mark");
        await guest.Store.SynchronizeOwnProfileAsync();
        Check(!(await host.Query.PersonalFlagsAsync([id]))[id].Contains("love"),"The actual remote-tagging workflow synchronizes its removal back home");
        var profilePeer=joined.Peer! with{Key=receipt.Key};
        try{await client.CatalogAsync(profilePeer);throw new Exception("Profile token accessed catalog");}catch(UnauthorizedAccessException){}
        try{await client.RoomAsync(profilePeer);throw new Exception("Profile token controlled room");}catch(UnauthorizedAccessException){}
        Check(true,"The dedicated profile credential grants neither music-library access nor room control");
        // Capture an offline edit, let home change the same field, then resume sync.
        var state=await guest.Store.ReadAsync();var funny=state.OwnProfileFlags.Values.Single(f=>f.Field=="funny"&&f.Value);
        await guest.Store.ChangeAsync(s=>s.OwnProfilePending[funny.Key]=funny with{Value=false});
        await host.Query.RecordPersonalFlagAsync([id],"funny",false);await host.Query.RecordPersonalFlagAsync([id],"funny",true);
        await guest.Store.SynchronizeOwnProfileAsync();
        Check((await guest.Store.ReadAsync()).OwnProfiles.Values.Single().Status.Contains("Konflikt"),"Contradictory offline changes are detected and reported instead of silently overwriting the home version");
        var beforeRestart=(await guest.Store.ReadAsync()).OwnProfileJournal;await guest.RestartAsync();
        Check((await guest.Store.ReadAsync()).OwnProfiles.Count==1&&(await guest.Store.ReadAsync()).OwnProfileJournal==beforeRestart,"Device credentials and change-journal progress survive an actual server/database restart");
        await guest.Store.SynchronizeOwnProfileAsync();
        Check(!(await host.Query.PersonalFlagsAsync([id]))[id].Contains("dark"),"Restarting and replaying the sync does not resurrect a removed tag");
        var grant=(await host.Store.ReadAsync()).Grants.Single(g=>g.KeyHash==Collaboration.Hash(receipt.Key));await host.Store.RevokeAsync(grant.Id);
        await guest.Query.RecordPersonalFlagAsync([cached.Id],"oldschool",true);
        try{await guest.Store.SynchronizeOwnProfileAsync();throw new Exception("Revoked profile still synchronized");}catch(UnauthorizedAccessException){}
        Check((await guest.Store.ReadAsync()).OwnProfilePending.Values.Any(f=>f.Field=="oldschool"),"Revocation stops profile access and retains unsent local changes");
        await guest.Store.DisconnectOwnProfileAsync();
        Check((await guest.Store.ReadAsync()).OwnProfiles.Count==0&&(await guest.Query.PersonalFlagsAsync([cached.Id]))[cached.Id].Contains("oldschool"),"A revoked device can unlink cleanly while keeping its personal tags");
    }
    public static async Task RunRemotePlaybackAsync()
    {
        await using var host=await Fixture.Create();await using var guest=await Fixture.Create();
        var collection=await host.Store.CreateAsync("Shared Collection");await host.Store.EnableSharedAsync(collection.RootId,Path.Combine(host.Directory,"shared"));
        var folder=Path.Combine(host.Directory,"Music");Directory.CreateDirectory(folder);var id=await AddTone(host,folder,"Remote only song",220);
        var choice=(await host.Server.PcShareChoicesAsync()).Single(c=>c.Target.Path==folder);
        var setup=await host.Server.CreatePcHostAsync(host.Address.ToString(),"Owner",[choice.Key]);
        var emptyPersonal=(await guest.Server.PcShareChoicesAsync()).Single(c=>c.Target.Kind==LibraryTargetKind.PersonalCollection);
        var joined=await guest.Server.JoinPcHostAsync(setup.Invitation!,"Empty laptop",[emptyPersonal.Key],collectionDirectory:Path.Combine(guest.Directory,"collection"));
        Check((await guest.Query.TotalsAsync(new(new(LibraryTargetKind.Collection,"All")))).Count==0,"Joining PC starts without any local library songs");
        var state=await guest.Store.ReadAsync();var peer=state.Connections.Single(p=>p.Cached?.SourceKind=="folder");
        using var client=new CollaborationClient(guest.Store,guest.Tracks,guest.Roots,guest.Lists);var remote=await client.TrackAsync(peer,id);
        var cached=await guest.Store.PreparePeerAudioAsync(peer,remote);var cacheRoot=(await guest.Roots.GetAllAsync()).Single(r=>r.Id==cached.LibraryRootId);var file=Path.Combine(cacheRoot.Path,cached.RelativePath);
        Check(cacheRoot.SessionCache&&File.Exists(file)&&cached.Title==remote.Title,"Solo remote playback obtains real audio in a private session cache with correct metadata");
        Check((await guest.Query.TotalsAsync(new(new(LibraryTargetKind.Collection,"All")))).Count==0&&!(await guest.Store.ReadAsync()).ImportedTracks.Any(),"Listening does not populate the user's library, import originals or set own tags");
        Check((await guest.Store.PreparePeerAudioAsync(peer,remote)).Id==cached.Id,"Repeated playback reuses the same private cache record");
        Check((await guest.Store.PreparePeerAudioAsync(peer,remote with{DurationMs=4000})).Id==cached.Id,"A room's effective mix-end duration does not invalidate prefetched audio of the same original file");
        LibVLCSharp.Shared.Core.Initialize();using(var audio=new Cratebase.Audio.LibVlcAudioPlayer())
        {audio.Volume=0;audio.Load(file);audio.Play();var end=DateTime.UtcNow.AddSeconds(10);while(audio.Position.TotalMilliseconds<200&&DateTime.UtcNow<end)await Task.Delay(50);Check(audio.Position.TotalMilliseconds>=200,"A laptop with no originals actually decodes and plays the cached remote audio");}
        var wave=await new Cratebase.Analysis.FfmpegWaveformGenerator(host.Settings.FfmpegPath,256).GenerateAsync(file);
        Check(wave?.HasData==true,"Remote audio provides a real waveform without resolving the owner's drive paths locally");
        var localRoot=await guest.Store.LocalSessionRootAsync(joined.Peer!);
        await host.Server.SetListeningModeAsync(true,true,selectedRoot:collection.RootId);
        await host.Store.PublishSessionChoicesAsync(collection.RootId,new(host.Address.Port,[host.Address.ToString()]),[new(LibraryTargetKind.Directory,"Music",Path:folder)]);
        var sourcePeers=(System.Collections.Concurrent.ConcurrentDictionary<Guid,CollabConnection>)typeof(Collaboration).GetField("SessionPeers",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(guest.Store)!;
        var offered=sourcePeers.Values.First(p=>p.Cached?.HostId==peer.Cached?.HostId&&p.Cached?.RootId==peer.Cached?.RootId);
        sourcePeers[offered.Id]=offered with{Key=peer.Key}; // stale read-only route from another invitation
        await guest.Server.PlayRemoteSourceAsync(peer,id,peer.Cached!.RootId,"",0);
        var room=await guest.Server.ReadListeningRoomAsync(localRoot);
        Check(room.Playing&&room.Track?.Title==remote.Title&&room.Track.Id>0,"Remote double-click starts the authoritative shared room and projects a playable local cache identity");
        Check(sourcePeers[offered.Id].Key==joined.Peer!.Key,"Remote double-click repairs a stale source route using the selected room authority, without granting library controls");
        try{await client.RoomAsync(peer);throw new Exception("Library invitation gained room controls");}catch(UnauthorizedAccessException){}
        Check(true,"The folder invitation remains read-only after routing a shared play command");
        var localOffers=(SessionSource[])typeof(Collaboration).GetMethod("LocalSessionSources",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(guest.Store,[localRoot])!;
        var publication=JsonSerializer.SerializeToElement(new SessionSourcePost((await guest.Store.ReadAsync()).HostId,guest.Store.ParticipantName,localOffers));
        var reconnectKey=await host.Store.InviteAsync(collection.RootId,"Reconnected room",new(Stream:true,ListenTogether:true),DateTime.UtcNow.AddHours(1),true,encrypted:true);
        var reconnect=await client.OpenSessionSourceAsync(new(host.Address.ToString(),reconnectKey,Encrypted:true));
        using(var renewed=await client.ForwardSessionAsync(reconnect,"session-sources",HttpMethod.Post,publication,null,default))Check(renewed.IsSuccessStatusCode,"A second valid invitation to the same room renews identical sources without a spurious permission failure");
        await client.RefreshSessionSourcesNowAsync(joined.Peer!);
        var separate=await host.Store.CreateAsync("Unrelated room");await host.Store.EnableSharedAsync(separate.RootId,Path.Combine(host.Directory,"separate"));
        var separateKey=await host.Store.InviteAsync(separate.RootId,"Other room",new(Stream:true,ListenTogether:true),DateTime.UtcNow.AddHours(1),true,encrypted:true);
        var other=await client.OpenSessionSourceAsync(new(host.Address.ToString(),separateKey,Encrypted:true));
        try{using var denied=await client.ForwardSessionAsync(other,"session-sources",HttpMethod.Post,publication,null,default);throw new Exception("Source moved between unrelated rooms");}catch(UnauthorizedAccessException){}
        Check(true,"An unrelated room still cannot claim the same source identity");
        var hostOutput=await guest.Store.ReadHostRoom(new StreamCache(Path.Combine(guest.Directory,"cache")),guest.Settings,CancellationToken.None);
        Check(hostOutput?.Track?.Title==remote.Title&&File.Exists(hostOutput?.Path),"Shared desktop output has actual audio even when no collection mirror contains this song");
        var paused=await guest.Server.ReadListeningRoomAsync(localRoot,new("pause",room.Revision,Guid.NewGuid()));
        Check(!paused.Playing&&!(await host.Server.ReadListeningRoomAsync(collection.RootId)).Playing,"Shared pause controls the authoritative room rather than an unrelated solo player");
        var tagged=await client.SetRemoteFlagAsync(peer,remote,"dark",true);
        await guest.Server.PlayListeningSourceAsync(tagged.Local.Id,new(new(LibraryTargetKind.PersonalCollection,"Personal"),"Remote only",Sort:"title",Descending:true));
        var resumed=await host.Server.ReadListeningRoomAsync(collection.RootId);
        Check(resumed.Playing&&resumed.Track?.Title==remote.Title,"Starting a tagged local copy from Personal Collection forwards the exact source to the shared host instead of requiring a host-side click");
        var hostRoom=((System.Collections.IDictionary)typeof(Collaboration).GetField("rooms",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(host.Store)!)[collection.RootId]!;
        var selection=hostRoom.GetType().GetField("Source")!.GetValue(hostRoom)!;
        using(var selectionOptions=JsonDocument.Parse((string)selection.GetType().GetField("Options")!.GetValue(selection)!))
            Check((string?)selection.GetType().GetField("Search")!.GetValue(selection)=="Remote only"&&selectionOptions.RootElement.GetProperty("descending").GetBoolean(),"The host keeps the client's selected source, search and sorting for continuation");
        await guest.Server.PlayListeningSourceAsync(tagged.Local.Id,new(new(LibraryTargetKind.Collection,"All")));
        Check((await host.Server.ReadListeningRoomAsync(collection.RootId)).Playing,"A synchronized song selected from the general collection resolves its exact approved remote origin too");
        var ownFolder=Path.Combine(guest.Directory,"Own Music");Directory.CreateDirectory(ownFolder);
        var ownId=await AddTone(guest,ownFolder,"Guest original",330);
        try{await guest.Server.PlayListeningSourceAsync(ownId,new(new(LibraryTargetKind.Directory,"Own Music",Path:ownFolder)));throw new Exception("Unshared folder was published implicitly");}
        catch(ArgumentException ex) when(ex.Message.Contains("noch nicht freigegeben")){}
        Check((await host.Server.ReadListeningRoomAsync(collection.RootId)).Track?.Title==remote.Title,"An unshared local folder is not exposed and a rejected selection preserves current host playback");
        var guestState=await guest.Store.ReadAsync();
        await guest.Store.ChangeAsync(s=>s.SessionShareSelections[localRoot]=[new(LibraryTargetKind.Directory,"Own Music",Path:ownFolder)]);
        await guest.Store.PublishSessionChoicesAsync(localRoot,new(guest.Address.Port,[CollabRelayAgent.ShareAddress(guestState.Relay)]),[new(LibraryTargetKind.Directory,"Own Music",Path:ownFolder)]);
        await guest.Server.PlayListeningSourceAsync(ownId,new(new(LibraryTargetKind.Directory,"Own Music",Path:ownFolder)));
        var guestSong=await host.Server.ReadListeningRoomAsync(collection.RootId);
        Check(guestSong.Playing&&guestSong.Track?.Title=="Guest original","A track genuinely owned by the client starts in the host's shared room through the already configured outbound return route");
        var key=await host.Store.InviteSourceAsync(new(LibraryTargetKind.Directory,"Stream only",Path:folder),"No download",new(true),DateTime.UtcNow.AddHours(1),true);
        var limited=await client.OpenSessionSourceAsync(new(host.Address.ToString(),key,Encrypted:true));
        Check((await guest.Store.PreparePeerAudioAsync(limited,remote)).Id>0,"Streaming-only permission permits playback without granting original downloads");
        var limitedGrant=(await host.Store.ReadAsync()).Grants.Single(g=>g.KeyHash==Collaboration.Hash(key));await host.Store.RevokeAsync(limitedGrant.Id);
        try{await guest.Store.PreparePeerAudioAsync(limited,remote);throw new Exception("Revoked playback used the cache");}catch(UnauthorizedAccessException){}
        Check(true,"A cached copy never bypasses a revoked remote playback invitation");
    }
    public static async Task RunRemoteTransitionAsync()
    {
        await using var host=await Fixture.Create();await using var guest=await Fixture.Create();
        var group=await host.Store.CreateAsync("Shared Collection");await host.Store.EnableSharedAsync(group.RootId,Path.Combine(host.Directory,"collection"));
        var folder=Path.Combine(host.Directory,"Music");Directory.CreateDirectory(folder);
        var a=await AddTone(host,folder,"Outgoing",220,60);var b=await AddTone(host,folder,"Incoming",330,60);
        var setup=await host.Server.CreatePcHostAsync(host.Address.ToString(),"Host",[(await host.Server.PcShareChoicesAsync()).Single(c=>c.Target.Path==folder).Key]);
        await host.Server.SetListeningModeAsync(true,true,selectedRoot:group.RootId);
        await host.Server.PlayListeningSourceAsync(a,new(new(LibraryTargetKind.Directory,"Music",Path:folder)));
        await host.Server.QueueLiveTracksAsync(group.RootId,[b],new(new(LibraryTargetKind.Directory,"Music",Path:folder)));
        var joined=await guest.Server.JoinPcHostAsync(setup.Invitation!,"Viewer",["personal"],collectionDirectory:Path.Combine(guest.Directory,"collection"));
        var localRoot=await guest.Store.LocalSessionRootAsync(joined.Peer!);var ownerRoom=await host.Server.ReadListeningRoomAsync(group.RootId);
        var room=((System.Collections.IDictionary)typeof(Collaboration).GetField("rooms",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(host.Store)!)[group.RootId]!;
        void Set(string field,object value)=>room.GetType().GetField(field)!.SetValue(room,value);
        var key=new string('A',64);var markers=new RoomMixMarkers(40000,48000,55000,0);
        var plan=new RoomMixInfo(key,b,markers,1,"genre","Remote waveform fixture",a,BpmA:120,BpmB:120,BeatSyncVerified:true);
        float[][] wa=[[.11f,.22f,.33f],[.22f,.11f,.12f]];float[][] wb=[[.44f,.55f,.77f],[.55f,.44f,.66f]];
        WaveformData Detail(float[][] p)=>new(){DurationMs=60000,Columns=p.Select(c=>new WaveformColumn(c[0],c[1],c[2])).ToArray()};
        Set("MixStyle","genre");Set("MixNext",b);Set("MixKey",key);Set("MixActive",true);Set("ContinuityEntry",ownerRoom.Queue[ownerRoom.Index].Id);
        Set("MixJob",Task.FromResult(new RoomMixResult(plan,Path.Combine(folder,"Outgoing.wav"),wa,wb,60000,60000,Detail(wa),Detail(wb))));
        var snapshot=await guest.Server.ReadListeningRoomAsync(localRoot);var transition=await guest.Server.ReadLiveTransitionAsync(localRoot);
        var next=snapshot.Queue.Skip(snapshot.Index+1).First();
        Check(snapshot.Track?.Id>0&&transition.Plan?.TrackId==snapshot.Track.Id,"Shared transition identity matches the local playing track");
        var warmDeadline=DateTime.UtcNow.AddSeconds(20);
        while(snapshot.NextTrack==null&&DateTime.UtcNow<warmDeadline){await Task.Delay(100);snapshot=await guest.Server.ReadListeningRoomAsync(localRoot);}
        next=snapshot.Queue.Skip(snapshot.Index+1).First();transition=await guest.Server.ReadLiveTransitionAsync(localRoot);
        Check(snapshot.NextTrack?.Id>0&&next.TrackId==snapshot.NextTrack.Id&&transition.Plan?.NextTrackId==next.TrackId,"The actual incoming audio is prefetched before the mix ends and its identity matches both waveform lanes");
        var cachedIncoming=await guest.Tracks.GetByIdAsync(next.TrackId);var incomingRoot=(await guest.Roots.GetAllAsync()).Single(r=>r.Id==cachedIncoming!.LibraryRootId);
        Check(incomingRoot.SessionCache&&File.Exists(Path.Combine(incomingRoot.Path,cachedIncoming!.RelativePath)),"Incoming source is ready in the private playback cache before handoff");
        var output=await guest.Store.ReadHostRoom(new StreamCache(Path.Combine(guest.Directory,"cache")),guest.Settings,CancellationToken.None);
        Check(output?.Continuation?.AtPositionMs==markers.StartMs,"The rendered mix is scheduled while outgoing audio is still playing");
        var authoritative=await host.Server.ReadListeningRoomAsync(group.RootId);
        await host.Server.ReadListeningRoomAsync(group.RootId,new("seek",authoritative.Revision,Guid.NewGuid(),PositionMs:50000));
        output=await guest.Store.ReadHostRoom(new StreamCache(Path.Combine(guest.Directory,"cache")),guest.Settings,CancellationToken.None);
        Check(output?.Continuation is {} handoff&&handoff.Path==Path.Combine(incomingRoot.Path,cachedIncoming!.RelativePath)&&handoff.AtPositionMs==markers.EndMs&&handoff.PositionMs==15000,"During the mix the decoder schedules the prefetched incoming source at mix-end with its exact continued source position");
        authoritative=await host.Server.ReadListeningRoomAsync(group.RootId);
        await host.Server.ReadListeningRoomAsync(group.RootId,new("seek",authoritative.Revision,Guid.NewGuid(),PositionMs:0));
        Check(transition.WaveA[0][0]==.11f&&transition.WaveB[0][2]==.77f&&transition.DetailA?.Columns[0].Low==.11f&&transition.DetailB?.Columns[0].High==.77f,"Both distinct RGB waveforms, full detail and transition markers arrive from the host");
        var again=await guest.Server.ReadLiveTransitionAsync(localRoot);
        Check(ReferenceEquals(transition.DetailB,again.DetailB),"Repeated desktop polls reuse detailed waveform data while refreshing host status");
        Check(File.Exists(await guest.Server.LivePreviewFileAsync(localRoot,key)),"The remote studio can prepare the same host transition for local headphone preview");
        var token=await guest.Store.InviteAsync(localRoot,"Browser",new(Stream:true,ListenTogether:true),DateTime.UtcNow.AddHours(1),true,encrypted:true);
        using var browser=new CollaborationClient(guest.Store,guest.Tracks,guest.Roots,guest.Lists);var peer=await browser.OpenSessionSourceAsync(new(guest.Address.ToString(),token,Encrypted:true));
        var browserView=await browser.ReadTransitionAsync(peer);
        Check(browserView.Plan?.NextTrackId==next.TrackId&&browserView.WaveB[0][2]==.77f,"Authenticated browser/peer transition requests also forward the second waveform");
        using(var response=await browser.ForwardSessionAsync(peer,$"automix-wave?key={key}&lane=B&from=0&to=60000",HttpMethod.Get,null,null,default))
        {using var wave=JsonDocument.Parse(await response.Content.ReadAsStringAsync());Check(wave.RootElement.GetProperty("wave").GetArrayLength()==2048,"Zoomed incoming-waveform requests reach the authoritative host");}
        var adjusted=markers with{TradeMs=49000};
        await guest.Server.ReadListeningRoomAsync(localRoot,new("markers",0,Guid.NewGuid(),snapshot.Track!.Id,Markers:adjusted,ExpectedNextTrackId:next.TrackId));
        Check(((RoomMixMarkers?)room.GetType().GetField("Markers")!.GetValue(room))?.TradeMs==49000,"Remote marker edits translate display identities back to the exact host pair");
        var invitation=CollabPairing.Decode(setup.Invitation!);var grant=(await host.Store.ReadAsync()).Grants.Single(g=>g.KeyHash==Collaboration.Hash(invitation.Key));await host.Store.RevokeAsync(grant.Id);
        try{await guest.Server.ReadLiveTransitionAsync(localRoot);throw new Exception("Revoked transition served from cache");}catch(UnauthorizedAccessException){}
        Check(true,"Revoking access also blocks cached transition waveforms");
    }
    private static async Task CheckStorageAsync()
    {
        await using var f=await Fixture.Create();var original=Path.Combine(f.Directory,"Originals");Directory.CreateDirectory(original);
        var id=await AddTone(f,original,"Keep original",180);await f.Query.SetFlagAsync([id],"dark",true);await f.Query.RecordPersonalFlagAsync([id],"dark",true);
        var first=await f.Store.CreateAsync("First");first=await f.Store.EnableSharedAsync(first.RootId,Path.Combine(f.Directory,"old-first"));
        var second=await f.Store.CreateAsync("Second");second=await f.Store.EnableSharedAsync(second.RootId,Path.Combine(f.Directory,"old-second"));
        var copy1=await f.Store.AddToSharedAsync(first.Id,(await f.Tracks.GetByIdAsync(id))!);var copy2=await f.Store.AddToSharedAsync(second.Id,(await f.Tracks.GetByIdAsync(id))!);
        await f.Query.RecordPersonalFlagAsync([copy1.Id],"dark",true);
        var ownList=await f.Lists.CreateAsync("Keep playlist",PlaylistNodeType.Playlist,first.RootId);await f.Lists.AddTracksAsync(ownList.Id,[copy1.Id]);
        try{await f.Store.PlanStorageAsync(original);throw new Exception("Original library accepted as store destination");}catch(ArgumentException){}
        var target=Path.Combine(f.Directory,"one-store");var moved=await f.Store.MoveStorageAsync(target);
        var roots=(await f.Roots.GetAllAsync()).ToDictionary(r=>r.Id);var a=(await f.Tracks.GetByIdAsync(copy1.Id))!;var b=(await f.Tracks.GetByIdAsync(copy2.Id))!;
        Check(moved.Moved==2&&roots[a.LibraryRootId].Path==target&&roots[b.LibraryRootId].Path==target&&a.RelativePath.Split('/').Length==3&&b.RelativePath.Split('/').Length==3,"One store with Genre/Artist/Title files replaces per-collection directories");
        Check(a.Dark&&(await f.Query.QueryAsync(new(new(LibraryTargetKind.Playlist,"Keep",ownList.Id)))).Single().Id==copy1.Id,"Moving storage preserves track IDs, own tags and playlist memberships");
        Check(File.Exists(Path.Combine(original,"Keep original.wav"))&&!(Directory.Exists(first.Directory!)||Directory.Exists(second.Directory!)),"Only managed copies move; original music stays in place and empty old collection folders are removed");
        var after=await f.Store.ReadAsync();Check(after.Collections.Where(c=>c.Shared).All(c=>c.Directory==target)&&after.CollectionStorageDirectory==target,"Every shared collection points at the chosen common store after the move");
        var organized=Path.Combine(target,a.RelativePath);var flat=Path.Combine(target,"old-flat-file.wav");File.Move(organized,flat);await f.Tracks.RelocateFileAsync(a.Id,a.LibraryRootId,Path.GetFileName(flat));
        var inPlace=await f.Store.MoveStorageAsync(target);a=(await f.Tracks.GetByIdAsync(a.Id))!;
        Check(inPlace.Moved==1&&a.RelativePath.Split('/').Length==3&&!File.Exists(flat),"Existing flat files are organized in place without requiring a second storage directory");
        var again=await f.Store.MoveStorageAsync(Path.Combine(f.Directory,"moved-again"));Check(again.Moved==2&&File.Exists(Path.Combine(original,"Keep original.wav")),"Storage can be moved again without dropping mappings or moving the original library");
    }
    private static async Task CheckFolderIndexAsync()
    {
        await using var f=await Fixture.Create();
        var music=Path.Combine(f.Directory,"Musik");System.IO.Directory.CreateDirectory(music);
        var id=await AddTone(f,f.Directory,"Existing",180);var track=(await f.Tracks.GetByIdAsync(id))!;
        File.Move(Path.Combine(f.Directory,track.RelativePath),Path.Combine(music,track.RelativePath));
        track.RelativePath="Musik/"+track.RelativePath;await f.Tracks.RelocateFileAsync(id,track.LibraryRootId,track.RelativePath);await f.Query.SetFlagAsync([id],"dark",true);
        var volume=await f.Roots.AddOrGetAsync(Path.GetPathRoot(f.Directory)!,"Imported volume");
        await f.Tracks.RelocateFileAsync(id,volume.Id,Path.GetRelativePath(volume.Path,Path.Combine(music,Path.GetFileName(track.RelativePath))).Replace('\\','/'));
        var rootCount=(await f.Roots.GetAllAsync()).Count;
        var choices=await f.Server.PcShareChoicesAsync();
        Check(!choices.Any(c=>c.Target.Kind==LibraryTargetKind.Directory&&c.Target.Path==Path.GetPathRoot(f.Directory)),"Wizard never offers volume roots as music shares");
        Check(choices.Count(c=>c.Key=="dj")==1&&!choices.Any(c=>c.Key.StartsWith("collection:")),"DJ libraries use one opt-in choice instead of listing every playlist folder");
        try{await f.Server.AddPcShareFolderAsync(Path.GetPathRoot(f.Directory)!);throw new Exception("Volume share accepted");}catch(ArgumentException){}
        try{await f.Store.InviteSourceAsync(new(LibraryTargetKind.Directory,"Drive",Path:Path.GetPathRoot(f.Directory)),"Drive",new(true,true),DateTime.UtcNow.AddHours(1),true);throw new Exception("Volume invite accepted");}catch(DirectoryNotFoundException){}
        var gate=(SemaphoreSlim)typeof(LibraryServer).GetField("pcIndexGate",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(f.Server)!;
        await gate.WaitAsync();
        try
        {
            await f.Server.AddPcShareFolderAsync(music).WaitAsync(TimeSpan.FromSeconds(2));
            choices=await f.Server.PcShareChoicesAsync();Check(choices.Any(c=>c.Target.Path==music)&&f.Server.PcFolderIndexes.Length==1,"Folder registration returns while indexing is queued; the exact subfolder is immediately selectable");
            var key=await f.Store.InviteSourceAsync(choices.Single(c=>c.Target.Path==music).Target,"Music",new(true,true),DateTime.UtcNow.AddHours(1),true);
            using var client=new CollaborationClient(f.Store,f.Tracks,f.Roots,f.Lists);var peer=await client.OpenSessionSourceAsync(new(f.Address.ToString(),key,Encrypted:true));
            Check((await client.PageAsync(peer,peer.Cached!.RootId)).Tracks.Single().Id==id,"Already indexed tracks remain available before the background scan can run");
        }
        finally{gate.Release();}
        var deadline=DateTime.UtcNow.AddSeconds(12);while(!f.Server.PcFolderIndexes.Single().Stage.StartsWith("bereit")){await Task.Delay(20);if(DateTime.UtcNow>deadline)throw new Exception("Background index did not finish: "+f.Server.PcFolderIndexes.Single());}
        Check((await f.Roots.GetAllAsync()).Count==rootCount&&(await f.Tracks.GetByIdAsync(id))!.Dark&&f.Server.PcFolderIndexes.Single().Progress.FilesUnchanged==1,"Incremental subfolder scan reuses the imported root and preserves track IDs and own tags without duplicate rows");
        f.Server.PausePcFolderIndexes();
    }
    private static async Task<long> AddTone(Fixture f,string directory,string title,int hz,int seconds=8)
    {
        var file=Path.Combine(directory,title+".wav");using(var writer=new BinaryWriter(File.Create(file))){var samples=44100*seconds;writer.Write("RIFF"u8);writer.Write(36+samples*2);writer.Write("WAVEfmt "u8);writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(44100);writer.Write(88200);writer.Write((short)2);writer.Write((short)16);writer.Write("data"u8);writer.Write(samples*2);for(var i=0;i<samples;i++)writer.Write((short)(Math.Sin(i*2*Math.PI*hz/44100)*200));}
        var root=await f.Roots.AddOrGetAsync(directory,Path.GetFileName(directory));return await f.Tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath=Path.GetFileName(file),Title=title,Artist="Participant",GenreRaw="Techno",DurationMs=seconds*1000,Format="wav",FileSizeBytes=new FileInfo(file).Length,FileModifiedAtUtc=File.GetLastWriteTimeUtc(file)});
    }
    private static void Check(bool condition,string text){if(!condition)throw new Exception(text);Console.WriteLine("PASS: "+text);}
}
