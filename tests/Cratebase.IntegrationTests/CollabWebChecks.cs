using System.Text.Json;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using Cratebase.Core.Models;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Import;
using Cratebase.Scanning;
using Cratebase.Server;
using Cratebase.Tagging;

internal static class CollabWebChecks
{
    public static async Task RunAsync(bool visualizer=false,bool tagFeatures=false,bool unreadableAudio=false,bool serve=false,bool download=false,bool radio=false,bool radioMix=false,bool radioSequence=false,string? realSequenceManifest=null,string realSequenceGroup="House",bool realSequencePrepareOnly=false,bool resume=false,bool lateMix=false,bool realSequenceSingle=false,bool realSequenceContinuity=false,bool hostTransient=false,bool sourceCycle=false,bool sourceCycleAudio=false,bool radioTransient=false,bool radioSelection=false,bool defaultRadio=false,bool discovery=false)
    {
        var dir=Path.Combine(Path.GetTempPath(),"Cratebase-web-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        var factory=new SqliteConnectionFactory(Path.Combine(dir,"library.db"));DatabaseInitializer.EnsureCreated(factory);
        var tracks=new TrackRepository(factory);var roots=new LibraryRootRepository(factory);var lists=new PlaylistRepository(factory);var query=new LibraryQuery(factory);var state=new TransientStateStore(new WorkspaceStateStore(factory));var favorites=new JsonFavoriteProfileStore(Path.Combine(dir,"favorites.json"));
        var path=Path.Combine(dir,"public.wav");using(var writer=new BinaryWriter(File.Create(path))){var samples=44100*(serve||unreadableAudio?45:8);writer.Write("RIFF"u8);writer.Write(36+samples*2);writer.Write("WAVEfmt "u8);writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(44100);writer.Write(88200);writer.Write((short)2);writer.Write((short)16);writer.Write("data"u8);writer.Write(samples*2);for(var i=0;i<samples;i++)writer.Write((short)(Math.Sin(i*2*Math.PI*440/44100)*100));}
        var root=await roots.AddOrGetAsync(dir,"Private physical path");
        var id=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="public.wav",Title="Night Drive",Artist="Test Artist",GenreRaw="Techno",DurationMs=serve||unreadableAudio?45000:8000,Format="wav",Bpm=128,MusicalKey="8A",FileSizeBytes=new FileInfo(path).Length});
        var secretId=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="private.wav",Title="PRIVATE TRACK",DurationMs=8000});
        var actions=new TargetActions(tracks,roots,lists,new TagLibTagReader(),query);
        var hostAudio=new HostPlaybackSpy();
        await using var server=new LibraryServer(tracks,roots,lists,query,actions,favorites,Path.Combine(dir,"streams"),new LibraryRevision(factory),playback:hostAudio,collaborationState:state);
        var collab=server.Collaboration!;var collection=await collab.CreateAsync("Shared Techno");var playlist=(await lists.GetAllNodesAsync()).Single(n=>n.ParentId==collection.RootId);await lists.AddTracksAsync(playlist.Id,[id]);
        var key=await collab.InviteAsync(collection.RootId,"Web friend",new(true,true,true,true),DateTime.UtcNow.AddHours(1),true,encrypted:true);
        var secondKey=await collab.InviteAsync(collection.RootId,"Second listener",new(true,false,false,true),DateTime.UtcNow.AddHours(1),true,encrypted:true);
        var readonlyKey=await collab.InviteAsync(collection.RootId,"Read only",new(),DateTime.UtcNow.AddHours(1),true,encrypted:true);
        var socket=new TcpListener(IPAddress.Loopback,0);socket.Start();var port=((IPEndPoint)socket.LocalEndpoint).Port;socket.Stop();
        var settings=new ServerSettings{Port=port,WebEnabled=true,AllowLan=false,AutoStemBeatSync=false,AutoDjCandidateRetry=false};await server.StartAsync(settings);var address=new Uri($"http://127.0.0.1:{port}");
        var invitation=CollabPairing.Encode(new(address.ToString(),key,Encrypted:true));
        if(serve){
            await collab.EnableSharedAsync(collection.RootId,Path.Combine(dir,"shared-copy"));var fixtureGrant=(await collab.ReadAsync()).Grants.Single(g=>g.Label=="Web friend");await collab.UpdateRightsAsync(fixtureGrant.Id,new(true,true,true,true,true,true));settings.AllowHostRoomPlayback=true;settings.AllowListeningDownloads=true;settings.ListeningDownloadFolder=Path.Combine(dir,"downloads");
            var fixtureFolderKey=await collab.InviteSourceAsync(new(LibraryTargetKind.Directory,"Testmusik",Path:dir),"Testmusik",new(true,false,false,false,true),DateTime.UtcNow.AddHours(1),true);
            invitation=CollabPairing.Encode(new CollabInvitation(address.ToString(),key,Access:[new(address.ToString(),fixtureFolderKey)]));
            var demoPath=Path.Combine(dir,"demo-b.wav");File.Copy(path,demoPath);var demo=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="demo-b.wav",Title="Incoming demo",Artist="Test Artist",GenreRaw="Hands Up",DurationMs=45000,Format="wav",Bpm=128});await lists.AddTracksAsync(playlist.Id,[demo]);
            using var demoClient=Client();await Login(demoClient,key);
            foreach(var command in new[]{("play",(long?)id), ("enqueue",(long?)demo),("automix",(long?)null)}){var r=await demoClient.GetFromJsonAsync<CollabRoomState>("/web/api/room");(await Post(demoClient,"/web/api/room",new CollabRoomCommand(command.Item1,r!.Revision,Guid.NewGuid(),command.Item2,MixStyle:"short"))).EnsureSuccessStatusCode();}
            Console.WriteLine("WEB_FIXTURE="+address+"web/#join="+Uri.EscapeDataString(invitation));Console.WriteLine("Isolated fixture only; press Ctrl+C to stop.");await Task.Delay(Timeout.Infinite);return;}
        using var first=Client();using var second=Client();using var readOnly=Client();
        var html=await first.GetAsync("/web/");Check(html.IsSuccessStatusCode&&(await html.Content.ReadAsStringAsync()).Contains("Gemeinsam hören")&&html.Headers.Contains("Content-Security-Policy"),"Browser UI and security headers load without exposing the owner key");
        Check((await first.GetAsync("/web/api/catalog")).StatusCode==HttpStatusCode.Unauthorized,"Anonymous browser cannot browse the shared catalog");
        using(var csrf=new HttpRequestMessage(HttpMethod.Post,"/web/login"){Content=JsonContent.Create(new{invitation})}){csrf.Headers.Add("Origin","https://evil.example");csrf.Headers.Add("X-Cratebase-Web","1");Check((await first.SendAsync(csrf)).StatusCode==HttpStatusCode.Forbidden,"Cross-origin login and CSRF attempts are rejected");}
        await Login(first,key);await Login(second,secondKey);await Login(readOnly,readonlyKey);
        if(discovery){await MusicDiscoveryChecks.RunWebAsync(first,second,collab,tracks,lists,collection.RootId,playlist.Id,id,path,dir,settings,Post);return;}
        if(sourceCycle||sourceCycleAudio){await SourceCycleChecks.RunAsync(server,collab,tracks,lists,root.Id,collection.RootId,playlist.Id,id,path,dir,settings,sourceCycleAudio?first:null);return;}
        if(defaultRadio){
            await collab.EnableSharedAsync(collection.RootId,Path.Combine(dir,"default-shared"));var music=Path.Combine(dir,"Music");Directory.CreateDirectory(music);var freshFile=Path.Combine(music,"new.wav");
            await Cratebase.Analysis.TransitionRenderer.RunAsync(settings.FfmpegPath,["-v","error","-f","lavfi","-i","sine=frequency=237:duration=45","-ac","2",freshFile],default);
            var fresh=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="Music/new.wav",Title="Unheard music folder track",Artist="Fixture",Bpm=128,GenreRaw="Techno",DurationMs=45000});
            Directory.CreateDirectory(Path.Combine(music,"Acapellas"));File.Copy(freshFile,Path.Combine(music,"Acapellas","voice.wav"));
            var acapella=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="Music/Acapellas/voice.wav",Title="Voice only",Artist="Fixture",Bpm=128,GenreRaw="Techno",DurationMs=45000});
            File.Copy(freshFile,Path.Combine(music,"instrumental.wav"));var instrumental=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="Music/instrumental.wav",Title="Instrumental",Artist="Fixture",Bpm=128,GenreRaw="Techno",DurationMs=45000});
            settings.DefaultDjFolder=music;var before=await server.ReadListeningRoomAsync(collection.RootId);
            var started=await server.ReadListeningRoomAsync(collection.RootId,new("play",before.Revision,Guid.NewGuid(),id,PlaybackMode:"dj",MixStyle:"genre"));
            Check(started.Queue.Skip(started.Index+1).Any(e=>e.TrackId==fresh),"An implicit startup collection uses the configured whole music folder, including an unheard untagged track: "+started.MixStatus+"; pending="+string.Join(",",started.Queue.Select(e=>e.TrackId))+"; folder total="+(await query.TotalsAsync(new(new(LibraryTargetKind.Directory,"Music",Path:music)))).Count);
            Check(!started.Queue.Any(e=>e.TrackId==acapella||e.TrackId==instrumental),"Default DJ radio excludes acapella folder and instrumental title candidates");
            var onlyFirst=new TrackQuery(new(LibraryTargetKind.Playlist,"Explicit playlist",PlaylistId:playlist.Id));
            var selected=await collab.NativePlayAsync(new(id,onlyFirst,"dj","off"),new StreamCache(Path.Combine(dir,"explicit-cache")),settings,default,collection.RootId);
            Check(!selected.Queue.Skip(selected.Index+1).Any(e=>e.TrackId==fresh),"Explicitly selecting another source for the same playing song removes unplayed automatic suggestions from the old source");return;
        }
        if(radioSelection){await RadioSourceSelectionChecks.RunAsync(server,tracks,lists,root.Id,collection.RootId,id,path,dir,settings);return;}
        if(radioTransient){
            settings.ContinuousRoomAudioEnabled=true;
            var transientRoom=await first.GetFromJsonAsync<CollabRoomState>("/web/api/room");
            (await Post(first,"/web/api/room",new CollabRoomCommand("play",transientRoom!.Revision,Guid.NewGuid(),id,MixStyle:"genre",PlaybackMode:"off"))).EnsureSuccessStatusCode();
            transientRoom=await first.GetFromJsonAsync<CollabRoomState>("/web/api/room");
            var transientListener=Guid.NewGuid();(await Post(first,"/web/api/presence",new CollabPresencePost(transientListener,"Hidden personal name",true,Public:false,Title:"Hidden title"))).EnsureSuccessStatusCode();
            using var lifetime=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var transientResponse=await first.GetAsync("/web/api/room-radio/"+transientRoom!.ContinuousAudioKey+"?bitrate=320&presence="+transientListener,HttpCompletionOption.ResponseHeadersRead,lifetime.Token);transientResponse.EnsureSuccessStatusCode();
            await using var body=await transientResponse.Content.ReadAsStreamAsync(lifetime.Token);using var audio=new MemoryStream();var receipt=new LiveMp3Receipt();var copy=receipt.CopyAsync(body,audio,lifetime.Token);
            var presenceMap=(System.Collections.IDictionary)typeof(Collaboration).GetField("listeners",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(collab)!;
            foreach(System.Collections.DictionaryEntry entry in presenceMap){if((Guid)entry.Key.GetType().GetField("Item3")!.GetValue(entry.Key)! == transientListener)presenceMap[entry.Key]=((CollabPresence)entry.Value!) with{LastSeenUtc=DateTime.UtcNow.AddMinutes(-2)};}
            var activeListeners=await second.GetFromJsonAsync<CollabPresence[]>("/web/api/presence");
            Check(activeListeners!.Any(p=>p.Client==transientListener&&!p.Listening&&p.Status=="unconfirmed"&&!p.Public&&p.Name=="Privater Hörer"&&p.Title==null),"A background radio connection with a stale heartbeat remains visible as unconfirmed, without inventing listening status or exposing private metadata");
            await Task.Delay(500);state.FailingReads=2;await Task.Delay(2500);
            Check(state.FailedReads==2&&!copy.IsCompleted,"Two transient metadata read failures do not close the active radio HTTP response");
            var still=await first.GetFromJsonAsync<CollabRoomState>("/web/api/room");Check(still!.Playing&&still.Track?.Id==id,"Radio retains the audible track and room clock through temporary read failures");
            lifetime.Cancel();try{await copy;}catch(OperationCanceledException){}
            CollabPresence[] remaining=[];for(var n=0;n<20;n++){remaining=(await second.GetFromJsonAsync<CollabPresence[]>("/web/api/presence"))!;if(remaining.All(p=>p.Client!=transientListener))break;await Task.Delay(50);}
            Check(remaining.All(p=>p.Client!=transientListener),"Disconnecting the radio stream releases expired background-listener presence");
            Check(receipt.Frames>100&&receipt.MaxDeficitMs<200,"Radio audio keeps flowing during failed metadata reads without a new HTTP response");return;
        }
        if(hostTransient){
            settings.AllowHostRoomPlayback=true;
            async Task Act(string action){var room=await first.GetFromJsonAsync<CollabRoomState>("/web/api/room");(await Post(first,"/web/api/room",new CollabRoomCommand(action,room!.Revision,Guid.NewGuid(),TrackId:action=="play"?id:null,OutputDevice:action=="output"?"desktop":null))).EnsureSuccessStatusCode();}
            await Act("play");await Act("output");for(var n=0;n<40&&hostAudio.CurrentId!=id;n++)await Task.Delay(50);
            Check(hostAudio.CurrentId==id,"Native output follows the selected room before the fault test");
            var stops=hostAudio.Unloads;hostAudio.FailingReads=2;for(var n=0;n<60&&hostAudio.FailedReads<2;n++)await Task.Delay(50);await Task.Delay(600);
            Check(hostAudio.FailedReads==2&&hostAudio.CurrentId==id&&hostAudio.Unloads==stops,"Two transient host-status failures do not stop or reload the audio output");
            Check(await state.ReadAsync("host-playback-last-error-v1")!=null,"A transient status failure is retained for diagnosis instead of silently discarded");
            hostAudio.DenyReads=true;await Task.Delay(1100);Check(hostAudio.Unloads>stops&&hostAudio.CurrentId==null,"Access failures still stop protected audio immediately");hostAudio.DenyReads=false;return;
        }
        if(lateMix){await LateMixRoomChecks.RunAsync(first,collab,tracks,lists,root.Id,collection.RootId,playlist.Id,id,path,dir,settings);return;}
        if(resume){
            await collab.EnableSharedAsync(collection.RootId,Path.Combine(dir,"resume-shared"));
            using var owner=Client();owner.DefaultRequestHeaders.Authorization=new("Bearer",settings.AccessKey);
            var source=new TrackQuery(new(LibraryTargetKind.Playlist,"Resume source",PlaylistId:playlist.Id));
            var startResume=await owner.PostAsJsonAsync("/api/listening/play?root="+collection.RootId,new NativeListeningPlay(id,source,"order","off"));if(!startResume.IsSuccessStatusCode)throw new Exception(await startResume.Content.ReadAsStringAsync());
            async Task<CollabRoomState> Command(HttpClient client,string action,double? position=null,string? mode=null){var before=await client.GetFromJsonAsync<CollabRoomState>("/web/api/room");var response=await Post(client,"/web/api/room",new CollabRoomCommand(action,before!.Revision,Guid.NewGuid(),PositionMs:position,PlaybackMode:mode));response.EnsureSuccessStatusCode();return (await response.Content.ReadFromJsonAsync<CollabRoomState>())!;}
            await Command(first,"seek",2000);await Command(first,"pause");await Command(first,"mode",mode:"shuffle");
            var before=await first.GetFromJsonAsync<CollabRoomState>("/web/api/room");await server.StopAsync();
            var legacyResume=System.Text.Json.Nodes.JsonNode.Parse((await state.ReadAsync("room-resume-v1:"+collection.RootId))!)!;
            var currentNative=legacyResume["NativeTracks"]!.Deserialize<long[]>()!;
            legacyResume["NativeTracks"]=JsonSerializer.SerializeToNode(currentNative.Concat(Enumerable.Range(1000000,2100).Select(n=>(long)n)).ToArray());
            await state.WriteAsync("room-resume-v1:"+collection.RootId,legacyResume.ToJsonString());
            await using var restarted=new LibraryServer(tracks,roots,lists,query,actions,favorites,Path.Combine(dir,"streams"),new LibraryRevision(factory),playback:hostAudio,collaborationState:state);
            await restarted.StartAsync(settings);using var resumed=Client();await Login(resumed,key);
            var after=await resumed.GetFromJsonAsync<CollabRoomState>("/web/api/room");
            Check(after!.Track?.Id==id&&!after.Playing&&Math.Abs(after.PositionMs-before!.PositionMs)<20&&after.PlaybackMode=="shuffle","Server restart restores paused native track, source position and playback mode");
            Check(after.Queue.Select(e=>e.Id).SequenceEqual(before!.Queue.Select(e=>e.Id))&&after.HistorySessionId==before.HistorySessionId,"Restart preserves queue identity and listening history");
            var restoredSources=typeof(Collaboration).GetField("roomSources",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(restarted.Collaboration!)!;
            Check(Convert.ToInt32(restoredSources.GetType().GetProperty("Count")!.GetValue(restoredSources))<=after.Queue.Length,"Restoring a legacy session drops more than 2048 obsolete listening capabilities instead of restoring an already-full limit");
            var snapshot=System.Text.Json.JsonDocument.Parse((await state.ReadAsync("room-resume-v1:"+collection.RootId))!);
            Check(snapshot.RootElement.GetProperty("Recent").EnumerateArray().Any(t=>t.GetProperty("Id").GetInt64()==id),"Restart retains the private recent-recording memory alongside source and history");
            Check(snapshot.RootElement.GetProperty("Source").GetProperty("NativeSource").GetProperty("PlaylistId").GetInt64()==playlist.Id,"Native library source survives with the queue for automatic continuation");
            await Command(resumed,"resume");await restarted.StopAsync();await Task.Delay(1100);
            await using var again=new LibraryServer(tracks,roots,lists,query,actions,favorites,Path.Combine(dir,"streams"),new LibraryRevision(factory),playback:hostAudio,collaborationState:state);
            await again.StartAsync(settings);using var third=Client();await Login(third,key);var restartedPlaying=await third.GetFromJsonAsync<CollabRoomState>("/web/api/room");
            Check(restartedPlaying!.Playing&&restartedPlaying.Track?.Id==id&&restartedPlaying.PositionMs>=2000&&restartedPlaying.PositionMs<2800,"Playing room resumes at saved audio position without counting offline time");
            await Command(third,"clear");await again.StopAsync();
            await again.StartAsync(settings);using var cleared=Client();await Login(cleared,key);var restartedEmpty=await cleared.GetFromJsonAsync<CollabRoomState>("/web/api/room");
            Check(restartedEmpty!.Queue.Length==0&&!restartedEmpty.Playing,"Explicitly cleared playback is not resurrected by restart");return;
        }
        if(realSequenceManifest!=null){await RealRadioSequenceChecks.RunAsync(first,collab,tracks,roots,lists,collection.RootId,playlist.Id,dir,settings,realSequenceManifest,realSequenceGroup,realSequencePrepareOnly,realSequenceSingle,realSequenceContinuity);return;}
        if(visualizer){
            hostAudio.VisualState=new(id,true,1000,8000,80,[],0);
            using var viewer=new HttpClient();var visual=await server.CreateVisualizerAsync();
            if(Environment.GetEnvironmentVariable("CRATEBASE_VISUAL_SERVE")=="1"){Console.WriteLine("VISUAL_URL="+visual);await Task.Delay(Timeout.Infinite);return;}
            var visualPage=await viewer.GetStringAsync(visual);Check(visualPage.Contains("chat-mask")&&!visualPage.Contains("otherTitle"),"Public visualizer page includes a fail-closed chat mask and no transition UI");
            Check((await viewer.GetStringAsync(visual+"visualizer-chat.js")).Contains("window.CratebaseTwitch"),"Published visualizer includes the read-only Twitch and emote renderer");
            var revision=await viewer.GetStringAsync(visual+"assets-version");var cssPath=Path.Combine(AppContext.BaseDirectory,"Visualizer","visualizer.css");var originalCss=await File.ReadAllTextAsync(cssPath);
            try{await File.WriteAllTextAsync(cssPath,originalCss+"\n/* reload test */");Check(await viewer.GetStringAsync(visual+"assets-version")!=revision&&(await viewer.GetStringAsync(visual+"visualizer.css")).Contains("reload test"),"Visualizer assets update without restarting the server or playback");}finally{await File.WriteAllTextAsync(cssPath,originalCss);}
            var publicState=await viewer.GetStringAsync(visual+"state");using var projection=System.Text.Json.JsonDocument.Parse(publicState);
            Check(projection.RootElement.GetProperty("title").GetString()=="Night Drive"&&!new[]{"relativePath","queue","nextTrack","mixing","otherTitle","markers","accessKey","roomRoot"}.Any(publicState.Contains),"Public state exposes only the current title, timeline and visual features, never paths, queue or mix planning");
            Check((await viewer.PostAsJsonAsync(visual+"state",new{action="next"})).StatusCode==HttpStatusCode.MethodNotAllowed,"Visualizer capability cannot issue playback commands");
            Check((await viewer.GetAsync(visual+"../wrong/state")).StatusCode==HttpStatusCode.NotFound,"Unknown visualizer routes cannot expose additional data");
            var identity=projection.RootElement.GetProperty("identity").GetString();HttpResponseMessage? waveResult=null;
            for(var attempt=0;attempt<100;attempt++){waveResult=await viewer.GetAsync(visual+"wave?identity="+identity);if(waveResult.StatusCode!=HttpStatusCode.Accepted)break;await Task.Delay(50);}
            Check(waveResult!.IsSuccessStatusCode&&(await waveResult.Content.ReadAsStringAsync()).Contains("wave"),"Current track waveform loads asynchronously without decoding inside the audio callback");
            Check((await viewer.GetAsync(visual+"wave?identity=arbitrary-track")).StatusCode==HttpStatusCode.NotFound,"Visualizer cannot request arbitrary library waveforms");
            var custom=new VisualizerOptions{Effect="nebula",Fps=30,Mask=new(.02,.6,.3,.38),Static=true};await server.SaveVisualizerOptionsAsync(custom);Check((await server.ReadVisualizerOptionsAsync())==custom,"Visualizer settings and normalized mask geometry persist");
            try{await server.SaveVisualizerOptionsAsync(custom with{Mask=new(.9,.9,.4,.4)});throw new Exception("Invalid mask accepted");}catch(ArgumentException){}
            await server.RevokeVisualizerAsync();Check((await viewer.GetAsync(visual+"state")).StatusCode==HttpStatusCode.NotFound,"Revoked visualizer links stop exposing state immediately");Check(await server.CreateVisualizerAsync()!=visual,"Replacement visualizer capability differs from the revoked one");
            Console.WriteLine("VISUAL_FIXTURE="+dir);return;
        }
        if(tagFeatures){
            foreach(var field in TrackMetadata.Fields.Where(f=>f.Kind==MetadataKind.Boolean)){
                await query.SetFlagAsync([id],field.Key,true);await query.RecordPersonalFlagAsync([id],field.Key,true);
                var saved=await tracks.GetByIdAsync(id);Check((bool)typeof(Track).GetProperty(field.Binding)!.GetValue(saved)!&& (await query.PersonalFlagsAsync([id]))[id].Contains(field.Key),"Database roundtrip and personal attribution: "+field.Key);
                var dto=Collaboration.ApplyTags(CollabTrack.From(saved!),new(),true).ToLocal();Check((bool)typeof(Track).GetProperty(field.Binding)!.GetValue(dto)!,"Shared transfer retains "+field.Key);
                await query.SetFlagAsync([id],field.Key,false);await query.RecordPersonalFlagAsync([id],field.Key,false);
            }
            (await Post(first,$"/web/api/reviews?track={id}",new CollabPersonalTags(Love:true,Sadlove:true,Funny:true,Custom2:true,RemixBootleg:true,Remixmetal:true))).EnsureSuccessStatusCode();
            var mine=await first.GetFromJsonAsync<System.Text.Json.JsonElement>($"/web/api/reviews?track={id}&attribution=1");
            var theirs=await second.GetFromJsonAsync<System.Text.Json.JsonElement>($"/web/api/reviews?track={id}&attribution=1");
            Check(mine.GetProperty("own").GetProperty("love").GetBoolean()&&!theirs.GetProperty("own").GetProperty("love").GetBoolean()&&theirs.GetProperty("others").GetProperty("love").GetString()=="Web friend","Same shared tag is own/green for its author and peer/blue for another listener");
            (await Post(second,$"/web/api/reviews?track={id}",new CollabPersonalTags(Love:true))).EnsureSuccessStatusCode();
            var both=await first.GetFromJsonAsync<System.Text.Json.JsonElement>($"/web/api/reviews?track={id}&attribution=1");Check(both.GetProperty("own").GetProperty("love").GetBoolean()&&both.GetProperty("others").TryGetProperty("love",out _),"Own and peer attribution remain visible when both listeners set the same tag");
            (await Post(first,"/web/api/reviews?labels=1",new{key="custom2",name="Festival Finale"})).EnsureSuccessStatusCode();
            Check((await first.GetFromJsonAsync<Dictionary<string,string>>("/web/api/reviews?labels=1"))!["custom2"]=="Festival Finale","Custom tag names persist and are shared with other clients");
            Check((await Post(readOnly,"/web/api/reviews?labels=1",new{key="custom2",name="Denied"})).StatusCode==HttpStatusCode.Forbidden,"Read-only listeners cannot rename shared tags");
            Check((await Post(first,"/web/api/reviews?labels=1",new{key="custom7",name="Invalid"})).StatusCode==HttpStatusCode.BadRequest,"Only the six configured custom slots may be renamed");
            await query.SetFlagAsync([id],"custom2",true);await query.RecordPersonalFlagAsync([id],"custom2",true);
            var generated=await new TaggedTraktorPlaylists(query,roots,state).BuildAsync();Check(generated.Descendants("NODE").Any(n=>(string?)n.Attribute("NAME")=="Festival Finale"),"Traktor export uses the custom tag name for its playlists");return;
        }
        if(unreadableAudio){
            await collab.EnableSharedAsync(collection.RootId,Path.Combine(dir,"decode-shared"));
            settings.AutoDjCandidateRetry=true;
            var emptySource=Path.Combine(dir,"emptySource.mp3");await File.WriteAllBytesAsync(emptySource,[]);
            var broken=Path.Combine(dir,"broken.mp3");await File.WriteAllTextAsync(broken,"This is not MPEG audio.");
            var emptyId=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="emptySource.mp3",Title="Empty",Bpm=128,DurationMs=45000});
            var brokenId=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="broken.mp3",Title="Corrupt",Bpm=128,DurationMs=45000});
            File.Copy(path,Path.Combine(dir,"valid-next.wav"));
            var goodId=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="valid-next.wav",Title="Valid successor",Bpm=129,DurationMs=45000});
            await lists.AddTracksAsync(playlist.Id,[emptyId,brokenId,goodId]);
            foreach(var bad in new[]{emptySource,broken}){
                try{await new Cratebase.Analysis.FfmpegWaveformGenerator(settings.FfmpegPath).GenerateAsync(bad);throw new Exception("Invalid source accepted");}
                catch(Cratebase.Analysis.AudioDecodeException ex){Check(ex.SourcePath==bad,"Decode failure identifies the exact unreadable source");}
            }
            var recoveryRequest=new TrackQuery(new(LibraryTargetKind.Playlist,"Decode recovery",PlaylistId:playlist.Id));
            await server.StartLiveSourceAsync(collection.RootId,id,recoveryRequest,"short",mode:"order");
            CollabRoomState? recoveryRoom=null;
            for(var attempt=0;attempt<100;attempt++){
                recoveryRoom=await server.ReadListeningRoomAsync(collection.RootId);var next=recoveryRoom.Queue.Skip(recoveryRoom.Index+1).FirstOrDefault();
                if(next?.TrackId==emptyId)throw new Exception("An emptySource source entered the automatic queue");
                if(next?.TrackId==goodId)break;await Task.Delay(100);
            }
            Check(recoveryRoom?.Track?.Id==id&&recoveryRoom.Playing&&recoveryRoom.Queue.Skip(recoveryRoom.Index+1).FirstOrDefault()?.TrackId==goodId,"Automatic listening skips zero-byte files and replaces a nonempty undecodable successor without interrupting the current track");
            Check(new FileInfo(emptySource).Length==0&&File.ReadAllText(broken)=="This is not MPEG audio.","Unreadable music files are preserved unchanged");return;
        }
        if(radioSequence){if(Environment.GetEnvironmentVariable("CRATEBASE_VISUAL_RADIO")=="1"){await collab.EnableSharedAsync(collection.RootId,Path.Combine(dir,"visual-radio-shared"));await server.SaveVisualizerOptionsAsync(new(){Desktop=false,RoomRoot=collection.RootId});Console.WriteLine("VISUAL_URL="+await server.CreateVisualizerAsync());}await RadioSequenceChecks.RunAsync(first,tracks,lists,root.Id,playlist.Id,id,dir,settings);return;}
        if(radio){await RadioWebChecks.RunAsync(first,readOnly,collab,tracks,lists,root.Id,playlist.Id,id,dir,settings,radioMix);return;}
        var catalog=await first.GetFromJsonAsync<CollabCatalog>("/web/api/catalog");var page=await first.GetFromJsonAsync<CollabPage>("/web/api/tracks");
        Check(page!.Tracks.Length==1&&page.Tracks[0].Id==id&&!System.Text.Json.JsonSerializer.Serialize(catalog).Contains(dir),"Browser receives only the granted collection without physical paths or private tracks");
        var filterOptions=Uri.EscapeDataString(System.Text.Json.JsonSerializer.Serialize(new{sort="bpm",descending=true,searchField="all",filters=new[]{new{field="bpm",@operator=5,value="130"}}}));
        Check((await first.GetFromJsonAsync<CollabPage>("/web/api/tracks?options="+filterOptions))!.Total==0,"Metadata filters run in the scoped database query before pagination");
        Check((await first.GetAsync("/web/api/tracks?options="+Uri.EscapeDataString("{\"sort\":\"invalid sql\"}"))).StatusCode==HttpStatusCode.BadRequest,"Unknown sort fields cannot enter SQL queries");
        Check((await first.GetAsync("/api/player")).StatusCode==HttpStatusCode.Unauthorized,"Browser cookie never authorizes owner or desktop-player APIs");
        Check((await first.GetAsync("/api/listening/room")).StatusCode==HttpStatusCode.Unauthorized,"A browser invitation cannot invoke native owner listening endpoints");
        Check((await first.GetAsync($"/web/api/stream/{secretId}")).StatusCode==HttpStatusCode.NotFound,"Guessed private track IDs cannot escape browser invitation scope");
        Check((await readOnly.GetAsync($"/web/api/stream/{id}")).StatusCode==HttpStatusCode.Forbidden&&(await readOnly.GetAsync("/web/api/room")).StatusCode==HttpStatusCode.Forbidden,"Read-only browser cannot stream or join a listening room");
        Check((await Post(first,"/web/api/room-link",new{url="https://www.youtube.com/watch?v=test"})).StatusCode==HttpStatusCode.Forbidden,"Hearing-room control does not implicitly allow downloads onto the host");
        foreach(var unsafeUrl in new[]{"file:///C:/secret","https://youtube.com.evil.example/test","http://youtube.com/test","https://user:pass@youtube.com/test"})
        {try{Cratebase.Analysis.ListeningDownload.ValidateUrl(unsafeUrl);throw new Exception("Unsafe listening URL accepted.");}catch(ArgumentException){}}
        var room=await first.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        var response=await Post(first,"/web/api/room",new CollabRoomCommand("play",room!.Revision,Guid.NewGuid(),id));response.EnsureSuccessStatusCode();
        var otherRoom=await second.GetFromJsonAsync<CollabRoomState>("/web/api/room");Check(otherRoom!.Playing&&otherRoom.Track?.Id==id,"Two browser sessions share the existing desktop-compatible listening room");
        response=await Post(second,"/web/api/room",new CollabRoomCommand("pause",otherRoom.Revision,Guid.NewGuid()));response.EnsureSuccessStatusCode();Check(!(await first.GetFromJsonAsync<CollabRoomState>("/web/api/room"))!.Playing,"Another authorized browser can pause the shared room");
        var noHost=await first.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        response=await Post(first,"/web/api/room",new CollabRoomCommand("output",noHost!.Revision,Guid.NewGuid(),OutputDevice:"desktop"));Check(response.StatusCode==HttpStatusCode.BadRequest,"Remote listeners cannot enable host speakers without the owner's opt-in");
        settings.AllowHostRoomPlayback=true;noHost=await first.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        (await Post(first,"/web/api/room",new CollabRoomCommand("output",noHost!.Revision,Guid.NewGuid(),OutputDevice:"desktop"))).EnsureSuccessStatusCode();
        for(var wait=0;wait<30&&hostAudio.CurrentId!=id;wait++)await Task.Delay(100);
        Check(hostAudio.CurrentId==id&&hostAudio.Control!=null,"Selecting host output forwards the room track and controls to the desktop playback bridge");
        await server.QueueRoomTracksAsync([id]);Check((await first.GetFromJsonAsync<CollabRoomState>("/web/api/room"))!.Queue.Last().TrackId==id,"Host desktop library can enqueue an authorized local track into the active room");
        try{await server.QueueRoomTracksAsync([secretId]);throw new Exception("Private track leaked into room");}catch(ArgumentException){}

        await hostAudio.Control!(new("resume"),CancellationToken.None);Check((await first.GetFromJsonAsync<CollabRoomState>("/web/api/room"))!.Playing,"Desktop transport controls update the shared room");
        var hostState=await first.GetFromJsonAsync<CollabRoomState>("/web/api/room");(await Post(first,"/web/api/room",new CollabRoomCommand("output",hostState!.Revision,Guid.NewGuid(),OutputDevice:"browser"))).EnsureSuccessStatusCode();
        using(var stream=new HttpRequestMessage(HttpMethod.Get,$"/web/api/stream/{id}?bitrate=96")){stream.Headers.Range=new(0,1023);var audio=await first.SendAsync(stream);Check(audio.StatusCode==HttpStatusCode.PartialContent&&(await audio.Content.ReadAsByteArrayAsync()).Length==1024,"Browser audio streams compressed MP3 with authenticated range seeking");}
        response=await Post(first,$"/web/api/reviews?track={id}",new CollabPersonalTags(Club:true,Rating:5,Review:"Banger",Banger:true,Chill:true));response.EnsureSuccessStatusCode();Check((await second.GetFromJsonAsync<CollabReview[]>($"/web/api/reviews?track={id}"))!.Single().Tags.Rating==5,"Browser reviews and tags reach the shared server state");
        response=await Post(first,$"/web/api/reviews?track={id}&library=true",new CollabPersonalTags(Extended:true));Check(response.StatusCode==HttpStatusCode.Forbidden,"Personal-only invitations cannot overwrite main-library tags");
        Check(!(await tracks.GetByIdAsync(id))!.ClubReady,"Personal web reviews remain separate until library synchronization is requested");
        await collab.EnableSharedAsync(collection.RootId,Path.Combine(dir,"shared-copy"));var tagGrant=(await collab.ReadAsync()).Grants.Single(g=>g.Label=="Web friend");await collab.UpdateRightsAsync(tagGrant.Id,new(true,true,true,true,true));
        if(download)
        {
            await collab.EnableSharedAsync(collection.RootId,Path.Combine(dir,"shared-downloads"));settings.AllowListeningDownloads=true;settings.ListeningDownloadFolder=Path.Combine(dir,"downloads");await collab.UpdateRightsAsync(tagGrant.Id,new(true,true,true,true,true,true));
            (await Post(first,"/web/api/room-link",new{url=Environment.GetEnvironmentVariable("CRATEBASE_TEST_DOWNLOAD_URL")??"https://www.youtube.com/watch?v=DTi8wZ1a1TA",playlist=Environment.GetEnvironmentVariable("CRATEBASE_TEST_PLAYLIST")=="1",maxItems=2})).EnsureSuccessStatusCode();
            System.Text.Json.JsonElement job=default;for(var attempt=0;attempt<240;attempt++){job=await first.GetFromJsonAsync<System.Text.Json.JsonElement>("/web/api/room-link");if(!job.GetProperty("running").GetBoolean())break;await Task.Delay(500);}
            if(job.GetProperty("trackId").ValueKind!=System.Text.Json.JsonValueKind.Number)throw new Exception(job.ToString());var downloaded=job.GetProperty("trackId").GetInt64();
            Check(Directory.EnumerateFiles(settings.ListeningDownloadFolder,"*.mp3").Any()&&(await first.GetFromJsonAsync<CollabRoomState>("/web/api/room"))!.Queue.Any(e=>e.TrackId==downloaded),"Actual yt-dlp test audio is downloaded, indexed and queued only after successful completion");
            var downloadedTrack=await tracks.GetByIdAsync(downloaded);
            Check(downloadedTrack!=null&&(await roots.GetAllAsync()).Single(r=>r.Id==downloadedTrack.LibraryRootId).Path==Path.Combine(dir,"shared-downloads"),"Downloaded room entry uses the canonical shared copy before publication");
            await collab.NormalizeSharedAsync();
            var downloadRoom=await first.GetFromJsonAsync<CollabRoomState>("/web/api/room");
            Check(downloadRoom!.Queue.Any(e=>e.TrackId==downloaded),"Background normalization preserves the queued download identity");
            using(var stream=await first.GetAsync($"/web/api/stream/{downloaded}?bitrate=160")){stream.EnsureSuccessStatusCode();Check((await stream.Content.ReadAsByteArrayAsync()).Length>10000,"Downloaded shared audio remains streamable after the periodic collection normalization");}
            // The remaining permission tests deliberately address the original fixture track.
            await lists.AddTracksAsync(playlist.Id,[id]);

        }
        var profileCache=new StreamCache(Path.Combine(dir,"profile-check"));var mp3Source=await profileCache.PrepareAsync(path,96,settings,CancellationToken.None);
        Check(await profileCache.PrepareAsync(mp3Source,320,settings,CancellationToken.None)==mp3Source,"MP3 within the selected bitrate profile is served without another lossy encode");
        var listener=Guid.NewGuid();
        (await Post(first,"/web/api/presence",new CollabPresencePost(listener,"Listener A",true))).EnsureSuccessStatusCode();
        Check((await second.GetFromJsonAsync<CollabPresence[]>("/web/api/presence"))!.Any(p=>p.Client==listener&&p.Listening),"Other listeners see active browser listening presence");
        (await Post(first,"/web/api/presence",new CollabPresencePost(listener,"Listener A",false))).EnsureSuccessStatusCode();
        Check((await second.GetFromJsonAsync<CollabPresence[]>("/web/api/presence"))!.Any(p=>p.Client==listener&&!p.Listening),"Paused participants remain visible without claiming to listen");
        Check((await Post(readOnly,"/web/api/presence",new CollabPresencePost(Guid.NewGuid(),"Unauthorized",true))).StatusCode==HttpStatusCode.Forbidden,"Presence requires room rights");
        var cue=new CollabCue(Guid.NewGuid(),1200,"Bass");
        Check((await Post(second,$"/web/api/track-tools?track={id}",new CollabTrackEdit(Cues:[cue]))).StatusCode==HttpStatusCode.Forbidden,"Cue editing requires explicit library metadata permission");
        (await Post(first,$"/web/api/track-tools?track={id}",new CollabTrackEdit(new(Rating:4,Bpm:129,Comment2:"Second note"),[cue]))).EnsureSuccessStatusCode();
        Check((await tracks.GetByIdAsync(id)) is {Rating:4,Bpm:129,Comment2:"Second note"},"Player metadata updates rating, BPM and second comment in the main library");
        var tools=await first.GetFromJsonAsync<System.Text.Json.JsonElement>($"/web/api/track-tools?track={id}");
        Check(tools.GetProperty("cues").GetArrayLength()==1&&tools.GetProperty("editable").GetBoolean(),"Cratebase cue positions are persisted and returned");
        Check((await Post(first,$"/web/api/track-tools?track={id}",new CollabTrackEdit(Cues:[cue with{PositionMs=999999}]))).StatusCode==HttpStatusCode.BadRequest,"Out-of-track cues are rejected");
        Check((await first.GetAsync($"/web/api/track-tools?track={secretId}")).StatusCode==HttpStatusCode.NotFound,"Waveform tools cannot expose private audio");
        var desktopLink=await first.GetFromJsonAsync<System.Text.Json.JsonElement>("/web/desktop-link");var desktopInvitation=CollabPairing.Decode(desktopLink.GetProperty("link").GetString()!);Check(desktopInvitation.Key==key&&desktopInvitation.Encrypted&&desktopInvitation.AutoListen,"Desktop handoff retains the existing scoped invitation and encrypted automatic listening");
        using(var desktopClient=new CollaborationClient(collab,tracks,roots,lists)){var connected=await desktopClient.ConnectAsync("Desktop handoff",desktopInvitation,false);Check((await desktopClient.RoomAsync(connected)).Track!=null,"Desktop link connects over the authenticated encrypted peer protocol without an extra browser plugin");}
        for(var attempt=0;attempt<60;attempt++){tools=await first.GetFromJsonAsync<System.Text.Json.JsonElement>($"/web/api/track-tools?track={id}");if(!tools.GetProperty("pending").GetBoolean())break;await Task.Delay(50);}
        Check(tools.GetProperty("wave").ValueKind==System.Text.Json.JsonValueKind.Array&&tools.GetProperty("wave").GetArrayLength()>100,"Player waveform is generated from actual decoded audio");
        Check((await Post(second,"/web/api/collection-export",new{})).StatusCode==HttpStatusCode.Forbidden,"ZIP export requires file download rights");
        (await Post(first,"/web/api/collection-export",new{})).EnsureSuccessStatusCode();
        System.Text.Json.JsonElement archive=default;for(var attempt=0;attempt<100;attempt++){archive=await first.GetFromJsonAsync<System.Text.Json.JsonElement>("/web/api/collection-export");if(!archive.GetProperty("running").GetBoolean())break;await Task.Delay(50);}
        Check(archive.GetProperty("ready").GetBoolean(),"Shared collection ZIP publishes only after copying files and playlists");
        var zipBytes=await first.GetByteArrayAsync("/web/api/collection-export/file");using(var zip=new System.IO.Compression.ZipArchive(new MemoryStream(zipBytes))){Check(zip.Entries.Any(e=>e.FullName.StartsWith("Musik/Techno/"))&&zip.Entries.Any(e=>e.FullName=="Collection.m3u8")&&!zip.Entries.Any(e=>e.FullName.Contains("private.wav")),"ZIP includes genre-sorted audio and playlists without private files");}
        Check((await Post(first,"/web/api/collection-export",new{})).StatusCode==HttpStatusCode.BadRequest&&(await first.GetAsync("/web/api/collection-export/file")).IsSuccessStatusCode,"Twelve-hour cooldown blocks rebuilding but allows downloading the completed ZIP again");
        response=await Post(first,$"/web/api/reviews?track={id}&library=true",new CollabPersonalTags(Club:true,Extended:true,Chill:true,Ok:true,Melodic:true,Abriss:true,Kinky:true,GoodVibes:true,Depressed:true,RemixBootleg:true,Party:true,Classic:true,Dark:true,Uplifting:true,Oldschool:true));response.EnsureSuccessStatusCode();
        Check((await tracks.GetByIdAsync(id)) is {ClubReady:true,Extended:true,Chill:true,Ok:true,Melodic:true,Abriss:true,Kinky:true,GoodVibes:true,Depressed:true,RemixBootleg:true,Party:true,Classic:true,Dark:true,Uplifting:true,Oldschool:true},"Opt-in web flags update the same main-library tracks used by desktop");
        response=await Post(first,$"/web/api/reviews?track={id}",new CollabPersonalTags(Intro:true));response.EnsureSuccessStatusCode();await collab.ApplyGrantReviewsAsync(tagGrant.Id);
        Check((await tracks.GetByIdAsync(id))!.Intro,"Existing invitation reviews can be explicitly adopted into the main library");
        catalog=await first.GetFromJsonAsync<CollabCatalog>("/web/api/catalog");response=await Post(first,"/web/api/playlists",new CollabEdit("create",ParentId:collection.RootId,Name:"Web playlist"),catalog!.Revision);response.EnsureSuccessStatusCode();Check((await lists.GetAllNodesAsync()).Any(n=>n.Name=="Web playlist"),"Permitted shared-playlist editing reaches the desktop repository");
        var histories=await first.GetFromJsonAsync<ListeningSession[]>("/web/api/listening-history");Check(histories!.Length>0&&histories[0].Count>0,"Shared-room history contains actual starts, not just queued tracks");
        var heard=await first.GetFromJsonAsync<ListeningSessionData>("/web/api/listening-history?session="+histories[0].Id);Check(heard!.Entries.Count==histories[0].Count,"Room history restores ordered entries");
        Check((await Post(second,"/web/api/listening-history",new{sessionId=histories[0].Id})).StatusCode==HttpStatusCode.Forbidden,"Listening permission does not implicitly allow publishing history as playlists");
        (await Post(first,"/web/api/listening-history",new{sessionId=histories[0].Id})).EnsureSuccessStatusCode();
        var privateHistory=await new Cratebase.Core.Services.ListeningSessionStore(state,lists,tracks).CreateAsync("Private desktop session","Private");Check((await first.GetAsync("/web/api/listening-history?session="+privateHistory.Id)).StatusCode==HttpStatusCode.NotFound,"Web history cannot inspect private desktop sessions");
        // A bundled physical-folder grant can contribute to the pinned shared room.
        await collab.EnableSharedAsync(collection.RootId,Path.Combine(dir,"shared-copy"));
        var sourceDir=Path.Combine(dir,"source");Directory.CreateDirectory(sourceDir);File.Copy(path,Path.Combine(sourceDir,"folder.wav"));
        var folderTrack=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="source/folder.wav",Title="Folder Track",Artist="Test Artist",GenreRaw="Hard Techno",DurationMs=8000,Format="wav"});
        var folderKey=await collab.InviteSourceAsync(new LibraryTarget(LibraryTargetKind.Directory,"Music folder",Path:sourceDir),"Music folder",new(true,true),DateTime.UtcNow.AddHours(1),true);
        using var bundled=Client();var bundle=CollabPairing.Encode(new CollabInvitation(address.ToString(),key,Access:[new(address.ToString(),folderKey)]));
        (await Post(bundled,"/web/login",new{invitation=bundle})).EnsureSuccessStatusCode();
        var currentRoom=await bundled.GetFromJsonAsync<CollabRoomState>("/web/api/room?source=0");
        response=await Post(bundled,"/web/api/room-add",new{fromSource=1,roomSource=0,trackId=folderTrack,action="enqueue",revision=currentRoom!.Revision,operation=Guid.NewGuid()});
        if(!response.IsSuccessStatusCode)throw new Exception(await response.Content.ReadAsStringAsync());
        var queued=await response.Content.ReadFromJsonAsync<CollabRoomState>();
        Check(queued!.Queue.Any(q=>q.Title=="Folder Track")&&File.Exists(Path.Combine(sourceDir,"folder.wav")),"Folder track is queued without changing its source");
        var visible=await second.GetFromJsonAsync<CollabRoomState>("/web/api/room");Check(visible!.Queue.Any(q=>q.Title=="Folder Track"),"Existing listeners receive the cross-source queue entry");
        response=await Post(bundled,"/web/api/room-add",new{fromSource=1,roomSource=0,trackId=secretId,action="enqueue",revision=visible.Revision,operation=Guid.NewGuid()});
        Check(response.StatusCode==HttpStatusCode.NotFound,"Cross-source queue cannot import guessed tracks outside the granted folder");
        var streamOnlyKey=await collab.InviteSourceAsync(new LibraryTarget(LibraryTargetKind.Directory,"Music folder",Path:sourceDir),"Streaming only",new(true,false),DateTime.UtcNow.AddHours(1),true);
        using var restricted=Client();(await Post(restricted,"/web/login",new{invitation=CollabPairing.Encode(new CollabInvitation(address.ToString(),key,Access:[new(address.ToString(),streamOnlyKey)]))})).EnsureSuccessStatusCode();
        response=await Post(restricted,"/web/api/room-add",new{fromSource=1,roomSource=0,trackId=folderTrack,action="enqueue",revision=visible.Revision,operation=Guid.NewGuid()});
        response.EnsureSuccessStatusCode();
        Check(!(await first.GetFromJsonAsync<CollabPage>("/web/api/tracks"))!.Tracks.Any(t=>t.Id==folderTrack),"Streaming a folder track never adds collection membership");
        Check((await first.GetAsync($"/web/api/file/{folderTrack}")).StatusCode==HttpStatusCode.NotFound,"Temporary room permission never grants original-file download");
        var editorKey=await collab.InviteAsync(collection.RootId,"Playlist editor",new(true,false,true,true),DateTime.UtcNow.AddHours(1),true);
        using(var editor=Client())
        {
            await Login(editor,editorKey);
            (await Post(editor,$"/web/api/reviews?track={folderTrack}",new CollabPersonalTags(Kinky:true,Dark:true,Uplifting:true,Oldschool:true))).EnsureSuccessStatusCode();
            var sharedTracks=await query.QueryAsync(new(new(LibraryTargetKind.PlaylistFolder,"Shared",collection.RootId)));
            Check(sharedTracks.Any(t=>t.Kinky&&t.Dark&&t.Uplifting&&t.Oldschool)&&!(await tracks.GetByIdAsync(folderTrack))!.Kinky,"Playlist-edit permission enrolls tagged audio into shared copies without overwriting the personal source tags");
        }

        using(var roomAudio=new HttpRequestMessage(HttpMethod.Get,$"/web/api/stream/{folderTrack}?bitrate=96")){roomAudio.Headers.Range=new(0,1023);Check((await second.SendAsync(roomAudio)).StatusCode==HttpStatusCode.PartialContent,"Other lobby listeners stream the temporary source without copy or edit rights");}
        var nextIds=new List<long>{folderTrack};
        foreach(var title in new[]{"Next B","Next C"}){var name=title+".wav";File.Copy(path,Path.Combine(sourceDir,name));nextIds.Add(await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="source/"+name,Title=title,DurationMs=8000,Format="wav"}));}
        var ordered=await restricted.GetFromJsonAsync<CollabPage>("/web/api/tracks?source=1");
        var firstId=ordered!.Tracks[0].Id;var secondId=ordered.Tracks[1].Id;
        async Task<CollabRoomState> RoomAction(string action,long? track=null,string? mode=null){var r=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");var result=await Post(restricted,"/web/api/room",new CollabRoomCommand(action,r!.Revision,Guid.NewGuid(),track,PlaybackMode:mode));result.EnsureSuccessStatusCode();return (await result.Content.ReadFromJsonAsync<CollabRoomState>())!;}
        await RoomAction("clear");var empty=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        response=await Post(restricted,"/web/api/room-add",new{fromSource=1,roomSource=0,trackId=firstId,action="play",revision=empty!.Revision,operation=Guid.NewGuid()});response.EnsureSuccessStatusCode();
        await RoomAction("enqueue",id);
        Check((await RoomAction("next")).Track!.Id==id,"Manual queue entries take priority over automatic source continuation");
        Check((await RoomAction("next")).Track!.Id==secondId,"Empty queue continues in the original folder's browser ordering");
        await RoomAction("mode",mode:"shuffle");var shuffled=await RoomAction("next");
        Check(shuffled.Track!=null&&shuffled.Track.Id!=firstId&&shuffled.Track.Id!=secondId&&nextIds.Contains(shuffled.Track.Id),"Shuffle chooses an unplayed track from the original source");
        await RoomAction("mode",mode:"off");Check((await RoomAction("next")).Track==null,"Disabling continuation stops at the end of the explicit queue");
        var resumePath=Path.Combine(dir,"resume-unique.wav");File.Copy(path,resumePath);using(var change=new FileStream(resumePath,FileMode.Open,FileAccess.ReadWrite)){change.Position=change.Length-1;var last=change.ReadByte();change.Position=change.Length-1;change.WriteByte((byte)(last^1));}
        var resumeId=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="resume-unique.wav",Title="New queued recording",Artist="Queue test",DurationMs=8000});await lists.AddTracksAsync(playlist.Id,[resumeId]);
        var resumedQueued=await RoomAction("enqueue",resumeId);
        Check(resumedQueued.Playing&&resumedQueued.Track?.Id==resumeId,"Enqueue after an exhausted room starts a different newly queued recording instead of replaying its old queue");
        await RoomAction("clear");
        await RoomAction("mode",mode:"order");var stopped=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        response=await Post(restricted,"/web/api/room-add",new{fromSource=1,roomSource=0,trackId=firstId,action="play",revision=stopped!.Revision,operation=Guid.NewGuid()});response.EnsureSuccessStatusCode();
        var playing=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        (await Post(restricted,"/web/api/room",new CollabRoomCommand("seek",playing!.Revision,Guid.NewGuid(),PositionMs:7900))).EnsureSuccessStatusCode();
        await Task.Delay(150);var advanced=await second.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        Check(advanced!.Playing&&advanced.Track?.Id==secondId,"Natural end-of-track advances server-side for all listeners");
        var mixIds=new List<long>();
        for(var n=0;n<3;n++)
        {
            var name=$"mix-{n}.wav";var mixPath=Path.Combine(dir,name);
            using(var writer=new BinaryWriter(File.Create(mixPath))){var samples=44100*120;writer.Write("RIFF"u8);writer.Write(36+samples*2);writer.Write("WAVEfmt "u8);writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(44100);writer.Write(88200);writer.Write((short)2);writer.Write((short)16);writer.Write("data"u8);writer.Write(samples*2);for(var sample=0;sample<samples;sample++)writer.Write((short)(Math.Sin(sample*2*Math.PI*(n==0?180:660+n*110)/44100)*2000));}
            mixIds.Add(await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath=name,Title="Mix "+n,DurationMs=120000,Format="wav",Bpm=n==0?128:130}));
        }
        await lists.AddTracksAsync(playlist.Id,mixIds);await RoomAction("clear");await RoomAction("play",mixIds[0]);await RoomAction("enqueue",mixIds[1]);
        // This block exercises manual audition/approval, not autonomous radio's
        // deliberate unverified-but-audible fallback for pure tones.
        var manualReview=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        (await Post(restricted,"/web/api/room",new CollabRoomCommand("dj-settings",manualReview!.Revision,Guid.NewGuid(),DjSettings:new(Autonomous:false)))).EnsureSuccessStatusCode();
        var mixRoom=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        (await Post(restricted,"/web/api/room",new CollabRoomCommand("automix",mixRoom!.Revision,Guid.NewGuid(),MixStyle:"short"))).EnsureSuccessStatusCode();
        async Task<System.Text.Json.JsonElement> WaitMix(){for(var attempt=0;attempt<100;attempt++){await restricted.GetAsync("/web/api/room");var data=await restricted.GetFromJsonAsync<System.Text.Json.JsonElement>("/web/api/automix");if(data.GetProperty("plan").ValueKind==System.Text.Json.JsonValueKind.Object)return data;if(data.GetProperty("status").GetString()!.StartsWith("Normale Wiedergabe:"))throw new Exception(data.GetProperty("status").GetString());await Task.Delay(100);}throw new Exception("Automix preparation timed out.");}
        var mixData=await WaitMix();var mixPlan=mixData.GetProperty("plan");var mixKey=mixPlan.GetProperty("key").GetString();
        Check(mixPlan.GetProperty("requiresReview").GetBoolean(),"Pure-tone fixtures are not misrepresented as verified beat-synchronized music");
        Check(!Directory.EnumerateFiles(Path.Combine(dir,"collab-cache","automix"),"*.flac").Any(),"Rejected automatic proposals do not render full audio before an explicit preview or approval");
        var unverified=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");(await Post(restricted,"/web/api/room",new CollabRoomCommand("approve-mix",unverified!.Revision,Guid.NewGuid(),ExpectedMixKey:mixKey))).EnsureSuccessStatusCode();
        var renderedPath=await server.LivePreviewFileAsync(collection.RootId,mixKey!);
        Check(File.Exists(renderedPath),"Explicit approval materializes deferred audio and keeps a valid preview");
        Check(Math.Abs(mixPlan.GetProperty("tempo").GetDouble()-128d/130)<.0001,"Different BPM tracks now render a tempo-adjusted overlap rather than silently falling back");
        Check(mixPlan.GetProperty("bpmA").GetDouble()==128&&mixPlan.GetProperty("gridAMs").GetDouble()>=0,"Editor receives the analyzed beat-grid offset and lane BPM");
        var analysisFolder=Path.Combine(dir,"collab-cache","automix","analysis-rgb-v1");var analysisTimes=Directory.GetFiles(analysisFolder,"*.cwf").ToDictionary(p=>p,p=>File.GetLastWriteTimeUtc(p));
        Check(analysisTimes.Count==2&&File.Exists(renderedPath),"High-resolution analyses and the native/radio mix are ready without requiring four unused MP3 derivatives");

        var decodeInfo=new System.Diagnostics.ProcessStartInfo(settings.FfmpegPath){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{"-v","error","-ss",(mixPlan.GetProperty("markers").GetProperty("startMs").GetDouble()/1000-.03).ToString(System.Globalization.CultureInfo.InvariantCulture),"-i",renderedPath,"-t","0.06","-ac","1","-ar","44100","-f","f32le","pipe:1"})decodeInfo.ArgumentList.Add(arg);
        using(var decoder=System.Diagnostics.Process.Start(decodeInfo)!){var errors=decoder.StandardError.ReadToEndAsync();using var pcm=new MemoryStream();await decoder.StandardOutput.BaseStream.CopyToAsync(pcm);await decoder.WaitForExitAsync();if(decoder.ExitCode!=0)throw new Exception(await errors);var samples=pcm.ToArray();double maximumJump=0;for(var i=4;i<samples.Length;i+=4)maximumJump=Math.Max(maximumJump,Math.Abs(BitConverter.ToSingle(samples,i)-BitConverter.ToSingle(samples,i-4)));Check(samples.Length>400&&maximumJump<.015,"Rendered transition entry has no crossover-induced click on continuous test audio");}
        Check(mixData.GetProperty("waveA").GetArrayLength()>64&&mixPlan.GetProperty("style").GetString()=="short","Real FFmpeg phrase analysis and short bass-trade rendering produce editor waveforms");
        using(var rendered=new HttpRequestMessage(HttpMethod.Get,$"/web/api/room-mix/{mixKey}?bitrate=96")){rendered.Headers.Range=new(0,1023);Check((await restricted.SendAsync(rendered)).StatusCode==HttpStatusCode.PartialContent,"Prepared room transition streams as compressed audio with range seeking");}
        var planMarkers=mixPlan.GetProperty("markers");var currentMix=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        response=await Post(restricted,"/web/api/room",new CollabRoomCommand("markers",currentMix!.Revision,Guid.NewGuid(),mixIds[0],Markers:new(-1,5000,10000,0),ExpectedNextTrackId:mixIds[1]));
        Check(response.StatusCode==HttpStatusCode.BadRequest,"Invalid dragged transition markers are rejected without replacing the active mix");
        currentMix=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        (await Post(restricted,"/web/api/room",new CollabRoomCommand("seek",currentMix!.Revision,Guid.NewGuid(),PositionMs:planMarkers.GetProperty("endMs").GetDouble()-100))).EnsureSuccessStatusCode();
        await Task.Delay(180);var afterMix=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        Check(afterMix!.Track?.Id==mixIds[1]&&afterMix.PositionMs>1000,"Room handoff continues incoming track beyond its already mixed intro");
        await RoomAction("enqueue",mixIds[2]);
        var followingPlan=await WaitMix();var following=followingPlan.GetProperty("plan");
        Check(following.GetProperty("trackId").GetInt64()==mixIds[1]&&following.GetProperty("nextTrackId").GetInt64()==mixIds[2],"After the first handoff the next pair is analyzed without restarting the source or automix");
        var followingRoom=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        (await Post(restricted,"/web/api/room",new CollabRoomCommand("approve-mix",followingRoom!.Revision,Guid.NewGuid(),ExpectedMixKey:following.GetProperty("key").GetString()))).EnsureSuccessStatusCode();
        followingRoom=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        (await Post(restricted,"/web/api/room",new CollabRoomCommand("seek",followingRoom!.Revision,Guid.NewGuid(),PositionMs:following.GetProperty("markers").GetProperty("endMs").GetDouble()-100))).EnsureSuccessStatusCode();
        await Task.Delay(180);var secondHandoff=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        Check(secondHandoff!.Track?.Id==mixIds[2]&&secondHandoff.PositionMs>1000,"Two consecutive rendered handoffs reach the third track without restarting the first mix");
        await RoomAction("clear");await RoomAction("play",mixIds[0]);await RoomAction("enqueue",mixIds[1]);
        var smoothRoom=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        (await Post(restricted,"/web/api/room",new CollabRoomCommand("automix",smoothRoom!.Revision,Guid.NewGuid(),MixStyle:"smooth"))).EnsureSuccessStatusCode();
        var smooth=await WaitMix();Check(smooth.GetProperty("plan").GetProperty("style").GetString()=="smooth","Smooth style renders a longer bass-trade envelope");
        var manual=smooth.GetProperty("plan").GetProperty("markers");var edited=new RoomMixMarkers(manual.GetProperty("startMs").GetDouble()+500,manual.GetProperty("tradeMs").GetDouble(),manual.GetProperty("endMs").GetDouble(),manual.GetProperty("incomingMs").GetDouble());
        smoothRoom=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        (await Post(restricted,"/web/api/room",new CollabRoomCommand("markers",smoothRoom!.Revision,Guid.NewGuid(),mixIds[0],Markers:edited,ExpectedNextTrackId:mixIds[1]))).EnsureSuccessStatusCode();
        var editedData=await WaitMix();Check(Math.Abs(editedData.GetProperty("plan").GetProperty("markers").GetProperty("startMs").GetDouble()-edited.StartMs)<1,"Manual editor markers rebuild and replace the suggested mix");
        Check(analysisTimes.All(p=>File.GetLastWriteTimeUtc(p.Key)==p.Value),"Changing style and dragging markers reuse unchanged audio analysis");
        // A new unattended source must use an unheard successor: the previous
        // blocks deliberately auditioned all of mixIds already.
        File.Copy(Path.Combine(dir,"mix-1.wav"),Path.Combine(dir,"fresh-dj.wav"));
        var freshDj=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="fresh-dj.wav",Title="Unheard DJ fixture",Artist="Fixture",DurationMs=120000,Format="wav",Bpm=130});
        var freshDjList=await lists.CreateAsync("Fresh DJ source",PlaylistNodeType.Playlist,collection.RootId);await lists.AddTracksAsync(freshDjList.Id,[mixIds[0],freshDj]);
        await RoomAction("clear");await RoomAction("mode",mode:"dj");
        var djStart=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        (await Post(restricted,"/web/api/room-add",new{fromSource=0,roomSource=0,trackId=mixIds[0],node=freshDjList.Id,action="play",revision=djStart!.Revision,operation=Guid.NewGuid()})).EnsureSuccessStatusCode();
        var djMix=await WaitMix();var djRoom=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        Check(djMix.GetProperty("plan").GetProperty("nextTrackId").GetInt64()==freshDj&&djRoom!.Queue.Any(e=>e.TrackId==freshDj&&e.Automatic),"DJ mode chooses a compatible source track and prepares its transition without manual enqueue or opening the editor");
        // Use a separate path/identity so the outgoing track is not overwritten.
        File.Copy(Path.Combine(dir,"mix-0.wav"),Path.Combine(dir,"mix-wrong.wav"));
        var wrong=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="mix-wrong.wav",Title="Incompatible",DurationMs=120000,Format="wav",Bpm=90});
        await lists.AddTracksAsync(playlist.Id,[wrong]);
        await RoomAction("clear");await RoomAction("play",mixIds[0]);await RoomAction("pause");await RoomAction("enqueue",wrong);await RoomAction("enqueue",mixIds[1]);
        var optimized=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        Check(optimized!.Queue[optimized.Index+1].TrackId==mixIds[1],"DJ mode moves a compatible queued track ahead of an incompatible BPM jump: "+string.Join(",",optimized.Queue.Select(e=>$"{e.TrackId}:{e.Automatic}:{e.Title}"))+"; index="+optimized.Index);
        await RoomAction("clear");await RoomAction("mode",mode:"off");
        async Task<HttpResponseMessage> StudioCommand(string action,LiveDjSettings? config=null,string? expected=null,string? style=null,double? position=null)
        {var state=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");return await Post(restricted,"/web/api/room",new CollabRoomCommand(action,state!.Revision,Guid.NewGuid(),MixStyle:style,PositionMs:position,DjSettings:config,ExpectedMixKey:expected));}
        (await StudioCommand("dj-settings",new(ReviewWarnings:true))).EnsureSuccessStatusCode();
        await RoomAction("play",mixIds[0]);await RoomAction("enqueue",mixIds[1]);
        (await StudioCommand("automix",style:"short")).EnsureSuccessStatusCode();var reviewPlan=await WaitMix();
        Check(reviewPlan.GetProperty("awaitingApproval").GetBoolean()&&(await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room"))!.Mix==null,"Moderator review mode leaves unapproved uncertain transitions out of the live stream");
        Check((await StudioCommand("approve-mix",expected:"obsolete")).StatusCode==HttpStatusCode.BadRequest,"A stale transition approval cannot authorize a different mix");
        var reviewKey=reviewPlan.GetProperty("plan").GetProperty("key").GetString();(await StudioCommand("approve-mix",expected:reviewKey)).EnsureSuccessStatusCode();
        Check((await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room"))!.Mix?.Key==reviewKey,"Explicit moderator approval activates exactly the reviewed transition");
        (await StudioCommand("seek",position:reviewPlan.GetProperty("plan").GetProperty("markers").GetProperty("startMs").GetDouble()+100)).EnsureSuccessStatusCode();
        Check((await StudioCommand("automix",style:"off")).StatusCode==HttpStatusCode.BadRequest,"Changing mix style cannot swap out an already audible transition");
        var locked=await RoomAction("enqueue",wrong);Check(locked.Queue[locked.Index+1].TrackId==mixIds[1],"A new request during the blend is placed after the pinned incoming track");
        var blendHistoryStore=new Cratebase.Core.Services.ListeningSessionStore(state,lists,tracks);var blendedHistory=await blendHistoryStore.ReadAsync(locked.HistorySessionId!.Value);
        Check(blendedHistory!.Entries.Count(e=>e.TrackId==mixIds[1])==1,"Live history records the incoming track when its blend becomes audible, before the outgoing track ends");
        var mixingOverlay=await server.CreateObsOverlayAsync(collection.RootId);using(var obsClient=new HttpClient()){var mixedState=await obsClient.GetFromJsonAsync<System.Text.Json.JsonElement>(mixingOverlay+"state");Check(mixedState.GetProperty("mixing").GetBoolean()&&!string.IsNullOrEmpty(mixedState.GetProperty("otherTitle").GetString()),"OBS reports both actually mixed tracks instead of guessing the incoming title from audio");}
        (await StudioCommand("seek",position:reviewPlan.GetProperty("plan").GetProperty("markers").GetProperty("endMs").GetDouble()-10)).EnsureSuccessStatusCode();await Task.Delay(60);await restricted.GetAsync("/web/api/room");
        Check((await blendHistoryStore.ReadAsync(locked.HistorySessionId.Value))!.Entries.Count(e=>e.TrackId==mixIds[1])==1,"Incoming-track history is not duplicated at the later deck handoff");
        await RoomAction("clear");
        var interruptQuery=new TrackQuery(new(LibraryTargetKind.Playlist,"Fixture",PlaylistId:playlist.Id));
        await server.StartLiveSourceAsync(collection.RootId,mixIds[0],interruptQuery,"short");
        var nativePlan=(await WaitMix()).GetProperty("plan");
        var nativeState=await server.ReadListeningRoomAsync(collection.RootId);
        await server.ReadListeningRoomAsync(collection.RootId,new("approve-mix",nativeState.Revision,Guid.NewGuid(),ExpectedMixKey:nativePlan.GetProperty("key").GetString()));
        await server.ReadListeningRoomAsync(collection.RootId,new("seek",0,Guid.NewGuid(),PositionMs:nativePlan.GetProperty("markers").GetProperty("startMs").GetDouble()+100));
        await server.StartLiveSourceAsync(collection.RootId,mixIds[2],interruptQuery,"smooth",mode:"order");
        nativeState=await server.ReadListeningRoomAsync(collection.RootId);
        Check(nativeState.Track?.Id==mixIds[2]&&nativeState.Playing&&nativeState.MixStyle=="smooth"&&nativeState.PlaybackMode=="order","Desktop double-click can interrupt an audible blend and start the selected track with its chosen selection mode");
        Check(nativeState.Queue.Skip(nativeState.Index+1).FirstOrDefault()?.TrackId==wrong,"Sequential playback retains the next playlist entry even if another track has a closer BPM");
        await RoomAction("clear");settings.AutoDjCandidateRetry=true;(await StudioCommand("dj-settings",new())).EnsureSuccessStatusCode();
        var retryQuery=interruptQuery with{Filters=[new("bpm",MetadataOperator.GreaterOrEqual,"128"),new("bpm",MetadataOperator.LessOrEqual,"130")]};
        await server.StartLiveSourceAsync(collection.RootId,mixIds[0],retryQuery,"short");
        var sequentialRetry=await server.ReadListeningRoomAsync(collection.RootId);
        await server.ReadListeningRoomAsync(collection.RootId,new("mode",sequentialRetry.Revision,Guid.NewGuid(),PlaybackMode:"order"));
        var seenAlternatives=new HashSet<long>();CollabRoomState? retried=null;
        for(var attempt=0;attempt<200;attempt++)
        {
            retried=await server.ReadListeningRoomAsync(collection.RootId);var candidate=retried.Queue.Skip(retried.Index+1).FirstOrDefault();
            if(candidate!=null){seenAlternatives.Add(candidate.TrackId);Check(await query.MatchesAsync(retryQuery,candidate.TrackId),"DJ alternative stays within the original playlist and BPM filters");}
            if(retried.MixStatus?.Contains("kein weiterer",StringComparison.OrdinalIgnoreCase)==true)break;
            await Task.Delay(100);
        }
        Check(seenAlternatives.Contains(mixIds[2])&&retried?.Track?.Id==mixIds[0]&&retried.MixStatus?.Contains("DJ-Automatik:")==true,"An unverified next track is replaced by another scoped candidate while the current track keeps playing; seen="+string.Join(",",seenAlternatives)+" expected="+mixIds[2]+" current="+retried?.Track?.Id+" status="+retried?.MixStatus);
        Check(retried?.PlaybackMode=="order","A rejected automatic successor is replaced even in sequential automix without changing the selected playback order mode");
        Check(retried!.MixStatus!.Contains("kein weiterer",StringComparison.OrdinalIgnoreCase),"Exhausted quality candidates stop retrying and show an explicit review reason");
        settings.AutoDjCandidateRetry=false;
        await RoomAction("clear");
        var relocatedLogical=new List<long>();var relocatedPhysical=new List<long>();
        for(var n=0;n<2;n++)
        {
            var title="Relocated fixture "+n;var original=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath=$"old-folder/track-{n}.wav",Title=title,Artist="Recovery artist",DurationMs=45000,Format="wav",Bpm=128+n});relocatedLogical.Add(original);
            Directory.CreateDirectory(Path.Combine(dir,"new-folder"));File.Copy(Path.Combine(dir,$"mix-{n}.wav"),Path.Combine(dir,$"new-folder/track-{n}.wav"));
            relocatedPhysical.Add(await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath=$"new-folder/track-{n}.wav",Title=title,Artist="Recovery artist",DurationMs=45000,Format="wav",Bpm=128+n}));
        }
        var oldFolder=new TrackQuery(new(LibraryTargetKind.Directory,"Old logical source",Path:Path.Combine(dir,"old-folder")));
        await server.StartLiveSourceAsync(collection.RootId,relocatedLogical[0],oldFolder,"short",mode:"order");
        var recoveredState=await server.ReadListeningRoomAsync(collection.RootId);
        Check(recoveredState.Track?.Id==relocatedPhysical[0]&&recoveredState.Playing,"Native playback starts the recovered audio outside its stale directory using the validated original selection");
        Check(recoveredState.Queue.Skip(recoveredState.Index+1).FirstOrDefault()?.TrackId==relocatedPhysical[1],"Continuation keeps the original logical folder while resolving its next relocated audio file");
        try{await server.StartLiveSourceAsync(collection.RootId,secretId,oldFolder,"short",mode:"order",resolvedFromId:relocatedLogical[0]);throw new Exception("Mismatched recovery accepted");}catch(ArgumentException){}
        Check((await server.ReadListeningRoomAsync(collection.RootId)).Track?.Id==relocatedPhysical[0],"A mismatched physical track cannot masquerade as recovery of the selected song");
        await RoomAction("clear");(await StudioCommand("dj-settings",new())).EnsureSuccessStatusCode();
        try{await server.QueueLiveTracksAsync(collection.RootId,[secretId],new(new(LibraryTargetKind.Playlist,"Scoped",PlaylistId:playlist.Id)));throw new Exception("AI source escape accepted");}catch(ArgumentException){}
        Check(true,"Native KI queue checks every proposed ID against the selected source and filters before queuing");
        var previousData=Environment.GetEnvironmentVariable("CRATEBASE_DATA_DIR");
        try
        {
            Environment.SetEnvironmentVariable("CRATEBASE_DATA_DIR",Path.Combine(dir,"empty-ai-profile"));
            (await StudioCommand("dj-settings",new(UseLocalAi:true,Brief:"Düsterer Techno"))).EnsureSuccessStatusCode();
            await RoomAction("mode",mode:"dj");var advisorStart=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");
            (await Post(restricted,"/web/api/room-add",new{fromSource=0,roomSource=0,trackId=mixIds[0],node=freshDjList.Id,action="play",revision=advisorStart!.Revision,operation=Guid.NewGuid()})).EnsureSuccessStatusCode();
            await WaitMix();var fallback=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");
            Check(fallback!.Playing&&(await server.ReadLiveTransitionAsync(collection.RootId)).Plan!=null&&fallback.MixStatus!.Contains("KI nicht eingerichtet"),"Missing local model cannot stop music or discard a reviewable prepared transition");
        }finally{Environment.SetEnvironmentVariable("CRATEBASE_DATA_DIR",previousData);}
        await RoomAction("clear");(await StudioCommand("dj-settings",new())).EnsureSuccessStatusCode();
        await collab.ChangeAsync(s=>s.TaggedCollectionId=collection.Id);
        var overlayUrl=await server.CreateObsOverlayAsync(collection.RootId);using(var overlay=new HttpClient())
        {
            var obsHtml=await overlay.GetStringAsync(overlayUrl);Check(obsHtml.Contains("NOW PLAYING")&&!obsHtml.Contains(settings.AccessKey),"OBS overlay has a dedicated read-only link without exposing the owner credential");
            var obs=await overlay.GetFromJsonAsync<System.Text.Json.JsonElement>(overlayUrl+"state");Check(obs.TryGetProperty("title",out _)&&!obs.TryGetProperty("queue",out _)&&!obs.TryGetProperty("path",out _),"OBS state exposes only current playback metadata, never files, queue or collection browsing");
            Check((await overlay.GetAsync("http://127.0.0.1:"+port+"/obs/invalid/state")).StatusCode==HttpStatusCode.NotFound,"Unknown OBS tokens cannot read playback metadata");
            await server.RevokeObsOverlayAsync(collection.RootId);Check((await overlay.GetAsync(overlayUrl+"state")).StatusCode==HttpStatusCode.NotFound,"Revoking the OBS link immediately removes its metadata access");
        }
        using(var ownerClient=Client())
        {
            ownerClient.DefaultRequestHeaders.Authorization=new("Bearer",settings.AccessKey);
            Check((await second.GetAsync("/web/devices")).StatusCode==HttpStatusCode.Forbidden,"A listening invitation alone cannot list or control the owner's personal audio endpoints");
            var registration=await ownerClient.PostAsJsonAsync("/api/listening/devices/register",new AudioDeviceRegistration("android:test","Phone","android",70));registration.EnsureSuccessStatusCode();
            var pairCode=server.CreateOutputPairingCode();(await Post(first,"/web/devices/pair",new{code=pairCode})).EnsureSuccessStatusCode();
            Check((await Post(second,"/web/devices/pair",new{code=pairCode})).StatusCode==HttpStatusCode.BadRequest,"Device pairing code is single-use and does not authorize another browser");
            var browserDevices=await Post(first,"/web/devices/register",new AudioDeviceRegistration("ignored","Own browser","browser",80));browserDevices.EnsureSuccessStatusCode();
            var paired=await browserDevices.Content.ReadFromJsonAsync<AudioDeviceState>();Check(paired!.Devices.Any(d=>d.Id=="android:test")&&paired.Devices.Any(d=>d.Id=="desktop")&&paired.SelfId!.StartsWith("web:"),"Explicitly paired browser sees owner devices without receiving the owner access key");
            (await Post(first,"/web/devices/select",new AudioDeviceSelection("desktop",collection.RootId))).EnsureSuccessStatusCode();
            (await Post(first,"/web/devices/volume",new AudioDeviceVolume("desktop",37))).EnsureSuccessStatusCode();
            Check(hostAudio.Volume==37,"Web volume reaches the real desktop playback bridge while room transport stays unchanged");
            (await ownerClient.PostAsJsonAsync("/api/listening/devices/select",new AudioDeviceSelection("android:test",collection.RootId))).EnsureSuccessStatusCode();
            var deviceState=await ownerClient.GetFromJsonAsync<AudioDeviceState>("/api/listening/devices");Check(deviceState!.SelectedId=="android:test"&&deviceState.RoomRoot==collection.RootId&&collab.DesktopRoomRoot==null,"Selecting the phone releases host audio but preserves the shared room for its listeners");
            (await Post(first,"/web/devices/volume",new AudioDeviceVolume("android:test",22))).EnsureSuccessStatusCode();
            var phonePoll=await ownerClient.PostAsJsonAsync("/api/listening/devices/register",new AudioDeviceRegistration("android:test","Phone","android",70));var pendingVolume=await phonePoll.Content.ReadFromJsonAsync<AudioDeviceState>();
            Check(pendingVolume!.DesiredVolume==22&&pendingVolume.VolumeRevision>0,"Phone receives remote volume with a revision so later local volume changes are not repeatedly overwritten");
            using var acknowledged=await ownerClient.PostAsJsonAsync("/api/listening/devices/register",new AudioDeviceRegistration("android:test","Phone","android",22));var acknowledgedVolume=await acknowledged.Content.ReadFromJsonAsync<AudioDeviceState>();
            Check(acknowledgedVolume!.DesiredVolume==null,"Acknowledged remote volume is consumed so a page reload cannot replay an old volume command");
            (await ownerClient.PostAsJsonAsync("/api/listening/room",new CollabRoomCommand("clear",0,Guid.NewGuid()))).EnsureSuccessStatusCode();
            var nativeQuery=new TrackQuery(new(LibraryTargetKind.Directory,"Native source",PlaylistId:root.Id,Path:"source"),Search:"Next",Filters:[new("duration",MetadataOperator.LessThan,"10")]);
            var nativeResponse=await ownerClient.PostAsJsonAsync("/api/listening/play",new NativeListeningPlay(nextIds[1],nativeQuery,"order"));nativeResponse.EnsureSuccessStatusCode();
            var nativeRoom=(await nativeResponse.Content.ReadFromJsonAsync<CollabRoomState>())!;
            var webRoom=await first.GetFromJsonAsync<CollabRoomState>("/web/api/room");
            Check(nativeRoom.Track?.Id==nextIds[1]&&webRoom!.Track?.Id==nextIds[1],"Native Android and web listen to the same authoritative room");
            var nextNative=await ownerClient.PostAsJsonAsync("/api/listening/room",new CollabRoomCommand("next",0,Guid.NewGuid()));nextNative.EnsureSuccessStatusCode();
            var nativeNext=(await nextNative.Content.ReadFromJsonAsync<CollabRoomState>())!;Check(nativeNext.Track?.Id==nextIds[2],"Native room continuation retains the selected folder, search and metadata filters · expected "+nextIds[2]+" got "+nativeNext.Track?.Id+" index "+nativeNext.Index+" queue "+string.Join(",",nativeNext.Queue.Select(e=>e.TrackId)));
            var capacityRoom=await collab.CreateAsync("Queue capacity regression");await collab.EnableSharedAsync(capacityRoom.RootId,Path.Combine(dir,"capacity-shared"));
            var capacityUrl="/api/listening/room?root="+capacityRoom.RootId;var playUrl="/api/listening/play?root="+capacityRoom.RootId;
            var capacityQuery=new TrackQuery(new(LibraryTargetKind.Collection,"All"));
            var initialCapacity=await ownerClient.PostAsJsonAsync(playUrl,new NativeListeningPlay(id,capacityQuery,"order"));if(!initialCapacity.IsSuccessStatusCode)throw new Exception(await initialCapacity.Content.ReadAsStringAsync());
            async Task<CollabRoomState> CapacityCommand(string action,long? song=null){var response=await ownerClient.PostAsJsonAsync(capacityUrl,new CollabRoomCommand(action,0,Guid.NewGuid(),song));response.EnsureSuccessStatusCode();return (await response.Content.ReadFromJsonAsync<CollabRoomState>())!;}
            await CapacityCommand("pause");
            for(var n=0;n<200;n++)await CapacityCommand("enqueue",id);
            var fullResponse=await ownerClient.PostAsJsonAsync(capacityUrl,new CollabRoomCommand("enqueue",0,Guid.NewGuid(),id));Check(fullResponse.StatusCode==HttpStatusCode.BadRequest,"Only genuinely pending manual entries reach the 200-track queue limit");
            for(var n=0;n<205;n++){var capResponse=await ownerClient.PostAsJsonAsync(playUrl,new NativeListeningPlay(nextIds[1],capacityQuery,"order"));capResponse.EnsureSuccessStatusCode();}
            var bounded=await ownerClient.GetFromJsonAsync<CollabRoomState>(capacityUrl);
            Check(bounded!.Track?.Id==nextIds[1]&&bounded.Queue.Length-bounded.Index-1==200&&bounded.Index<=20,"Play-now remains available at full capacity, preserves pending requests and prunes old queue history");
            await CapacityCommand("pause");for(var n=0;n<200;n++)await CapacityCommand("next");
            bounded=await ownerClient.GetFromJsonAsync<CollabRoomState>(capacityUrl);Check(bounded!.Queue.Length<=21&&bounded.Index<=20,"Long-session advancement keeps only a bounded Previous window instead of accumulating every played song");
            var duplicateRoom=await collab.CreateAsync("Adjacent duplicate checks");await collab.EnableSharedAsync(duplicateRoom.RootId,Path.Combine(dir,"duplicate-shared"));
            var duplicateIds=new List<long>();
            for(var n=0;n<3;n++){var rel="duplicate-"+n+".wav";File.Copy(path,Path.Combine(dir,rel));duplicateIds.Add(await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath=rel,Title=n==2?"Duplicate Song (Other Remix)":"Duplicate Song (Original Mix)",Artist="Duplicate Artist",DurationMs=n==1?8500:8000,Bpm=n==1?139.99:140,MusicalKey=n==1?"11d":"8m"}));}
            var duplicatePlaylist=(await lists.GetAllNodesAsync()).Single(n=>n.ParentId==duplicateRoom.RootId);await lists.AddTracksAsync(duplicatePlaylist.Id,duplicateIds);
            var duplicateUrl="/api/listening/room?root="+duplicateRoom.RootId;var duplicatePlayUrl="/api/listening/play?root="+duplicateRoom.RootId;
            var duplicateQuery=new TrackQuery(new(LibraryTargetKind.Playlist,"Duplicates",duplicatePlaylist.Id));
            async Task<CollabRoomState> DuplicateCommand(string action,long? song=null,long? position=null){var result=await ownerClient.PostAsJsonAsync(duplicateUrl,new CollabRoomCommand(action,0,Guid.NewGuid(),song,PositionMs:position));result.EnsureSuccessStatusCode();return (await result.Content.ReadFromJsonAsync<CollabRoomState>())!;}
            (await ownerClient.PostAsJsonAsync(duplicatePlayUrl,new NativeListeningPlay(duplicateIds[0],duplicateQuery,"order"))).EnsureSuccessStatusCode();
            var uniqueNext=await DuplicateCommand("next");Check(uniqueNext.Track?.Id==duplicateIds[2],"Source continuation skips adjacent copies with different IDs, BPM and key while retaining a different remix");
            await DuplicateCommand("seek",position:1500);var beforeSame=await ownerClient.GetFromJsonAsync<CollabRoomState>(duplicateUrl);
            var sameNow=await ownerClient.PostAsJsonAsync(duplicatePlayUrl,new NativeListeningPlay(duplicateIds[2],duplicateQuery,"order"));sameNow.EnsureSuccessStatusCode();var afterSame=await sameNow.Content.ReadFromJsonAsync<CollabRoomState>();
            Check(afterSame!.Queue[afterSame.Index].Id==beforeSame!.Queue[beforeSame.Index].Id&&afterSame.PositionMs>=1500,"Play-now on the already playing recording does not restart it or add another occurrence");
            await DuplicateCommand("clear");(await ownerClient.PostAsJsonAsync(duplicatePlayUrl,new NativeListeningPlay(duplicateIds[0],duplicateQuery,"order"))).EnsureSuccessStatusCode();await DuplicateCommand("enqueue",duplicateIds[1]);await DuplicateCommand("enqueue",duplicateIds[2]);
            Check((await DuplicateCommand("next")).Track?.Id==duplicateIds[2],"Explicit queued duplicates are also skipped by the shared room used by desktop, web and Android");
            await DuplicateCommand("clear");(await ownerClient.PostAsJsonAsync(duplicatePlayUrl,new NativeListeningPlay(duplicateIds[0],duplicateQuery,"order"))).EnsureSuccessStatusCode();await DuplicateCommand("enqueue",duplicateIds[1]);await DuplicateCommand("enqueue",duplicateIds[2]);
            var nearingEnd=await ownerClient.GetFromJsonAsync<CollabRoomState>(duplicateUrl);await DuplicateCommand("seek",position:nearingEnd!.Track!.DurationMs-200);await Task.Delay(350);
            var afterDuplicate=await ownerClient.GetFromJsonAsync<CollabRoomState>(duplicateUrl);
            Check(afterDuplicate!.Track?.Id==duplicateIds[2]&&afterDuplicate.PositionMs<1000,"Automatic duplicate skipping starts the distinct next remix at its beginning instead of carrying the old track clock");
            // Force an exhausted, reviewed proposal in the isolated room. Autonomous mode must schedule its own continuity fallback.
            await DuplicateCommand("clear");(await ownerClient.PostAsJsonAsync(duplicatePlayUrl,new NativeListeningPlay(duplicateIds[0],duplicateQuery,"dj"))).EnsureSuccessStatusCode();await DuplicateCommand("enqueue",duplicateIds[2]);
            var fallbackState=(await ownerClient.GetFromJsonAsync<CollabRoomState>(duplicateUrl))!;
            var roomDictionary=typeof(Collaboration).GetField("rooms",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(collab)!;
            object?[] roomArgs=[duplicateRoom.RootId,null];roomDictionary.GetType().GetMethod("TryGetValue")!.Invoke(roomDictionary,roomArgs);var privateRoom=roomArgs[1]!;
            void SetRoom(string field,object value)=>privateRoom.GetType().GetField(field)!.SetValue(privateRoom,value);
            SetRoom("Mode","dj");SetRoom("MixStyle","genre");SetRoom("MixNext",duplicateIds[2]);SetRoom("MixKey","blocked-fixture");SetRoom("MixSelectionEntry",fallbackState.Queue[fallbackState.Index].Id);
            var rejected=(List<Track>)privateRoom.GetType().GetField("RejectedMixTracks")!.GetValue(privateRoom)!;for(var n=0;n<8;n++)rejected.Add(new(){Id=-100-n});
            var blocked=new RoomMixInfo("blocked-fixture",duplicateIds[2],new(2000,4000,7000,0),1,"short","blocked",duplicateIds[0],RequiresReview:true);
            SetRoom("MixJob",Task.FromResult(new RoomMixResult(blocked,"",[],[],8000,8000)));
            var fallbackDeadline=DateTime.UtcNow.AddSeconds(5);CollabRoomState fallbackRoom;
            do{fallbackRoom=(await ownerClient.GetFromJsonAsync<CollabRoomState>(duplicateUrl))!;if(fallbackRoom.Mix?.ContinuityFallback==true)break;await Task.Delay(50);}while(DateTime.UtcNow<fallbackDeadline);
            Check(fallbackRoom.Mix?.ContinuityFallback==true&&!fallbackRoom.Mix.RequiresReview,"Exhausted uncertain DJ candidates automatically schedule an audible continuity handoff without a manual approval");
            await DuplicateCommand("clear");(await ownerClient.PostAsJsonAsync(duplicatePlayUrl,new NativeListeningPlay(duplicateIds[0],duplicateQuery,"dj"))).EnsureSuccessStatusCode();await DuplicateCommand("enqueue",duplicateIds[2]);
            var pendingState=(await ownerClient.GetFromJsonAsync<CollabRoomState>(duplicateUrl))!;SetRoom("Mode","dj");SetRoom("MixStyle","genre");SetRoom("MixNext",duplicateIds[2]);SetRoom("MixKey","never-ready-fixture");SetRoom("ContinuityEntry",null!);SetRoom("MixActive",false);SetRoom("MixSelectionEntry",pendingState.Queue[pendingState.Index].Id);SetRoom("MixJob",new TaskCompletionSource<RoomMixResult>().Task);
            var lateDeadline=DateTime.UtcNow.AddSeconds(5);CollabRoomState lateRoom;
            do{lateRoom=(await ownerClient.GetFromJsonAsync<CollabRoomState>(duplicateUrl))!;if(lateRoom.Mix?.ContinuityFallback==true)break;await Task.Delay(50);}while(DateTime.UtcNow<lateDeadline);
            Check(lateRoom.Mix?.ContinuityFallback==true&&lateRoom.Playing&&lateRoom.Track?.Id==duplicateIds[0],"An unfinished analysis cannot hold up unattended playback: the watchdog replaces it before the source ends");



            var nativeClient=Guid.NewGuid();
            (await ownerClient.PostAsJsonAsync("/api/listening/presence",new CollabPresencePost(nativeClient,"Phone",true,"android",true,"own","Visible title",Sequence:1))).EnsureSuccessStatusCode();
            Check((await first.GetFromJsonAsync<CollabPresence[]>("/web/api/presence"))!.Any(p=>p.Client==nativeClient&&p.Session=="own"&&p.Title=="Visible title"),"Explicitly public own-session presence can expose its chosen title");
            (await ownerClient.PostAsJsonAsync("/api/listening/presence",new CollabPresencePost(nativeClient,"Phone",true,"android",false,"own","Private title",Sequence:3))).EnsureSuccessStatusCode();
            (await ownerClient.PostAsJsonAsync("/api/listening/presence",new CollabPresencePost(nativeClient,"Phone",true,"android",true,"own","Stale public title",Sequence:2))).EnsureSuccessStatusCode();
            Check((await first.GetFromJsonAsync<CollabPresence[]>("/web/api/presence"))!.All(p=>p.Client!=nativeClient),"Private presence removes participant/title and a stale heartbeat cannot publish it again");
        }
        Check((await readOnly.GetAsync("/web/api/automix")).StatusCode==HttpStatusCode.Forbidden,"Read-only grants cannot inspect or stream room mixes");
        var shuffleState=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");
        var shuffledResponse=await Post(restricted,"/web/api/room-shuffle",new{fromSource=0,roomSource=0,revision=shuffleState!.Revision,operation=Guid.NewGuid(),preferences=new ShufflePreferences("Techno","",false,true )});shuffledResponse.EnsureSuccessStatusCode();var activeShuffle=await restricted.GetFromJsonAsync<CollabRoomState>("/web/api/room");Check(activeShuffle!.PlaybackMode=="shuffle"&&activeShuffle.ShufflePreferences!.Include=="Techno","A browser can start a scoped filtered source shuffle without using only its loaded table page");
        var originGrant=(await collab.ReadAsync()).Grants.Single(g=>g.Label=="Streaming only");await collab.RevokeAsync(originGrant.Id);
        Check((await second.GetAsync($"/web/api/stream/{folderTrack}")).StatusCode==HttpStatusCode.NotFound,"Revoking the source immediately denies new room streams");
        using(var unsafeHttp=new HttpRequestMessage(HttpMethod.Get,"/web/")){unsafeHttp.Headers.Host="public.example";unsafeHttp.Headers.Add("X-Forwarded-Proto","https");Check((await first.SendAsync(unsafeHttp)).StatusCode==HttpStatusCode.UpgradeRequired,"Public HTTP and spoofed forwarding headers are refused");}
        var grant=(await collab.ReadAsync()).Grants.Single(g=>g.Label=="Web friend");await collab.RevokeAsync(grant.Id);Check((await first.GetAsync("/web/api/catalog")).StatusCode==HttpStatusCode.Unauthorized&&(await first.GetAsync($"/web/api/stream/{id}")).StatusCode==HttpStatusCode.Unauthorized,"Revocation immediately denies new browser catalog and audio requests");
        var link=LibraryServer.WebInvitationLink("https://music.example:8443",invitation);Check(link.StartsWith("https://music.example:8443/web/#join=",StringComparison.Ordinal)&&!new Uri(link).Query.Contains(key),"Web invitation supports custom HTTPS ports and keeps its secret out of URL queries");
        await server.StopAsync();settings.WebAllowHttp=true;settings.WebPublicAddress=$"http://public.example:{port}";await server.StartAsync(settings);
        Check((await second.GetAsync("/web/api/catalog")).IsSuccessStatusCode,"Browser invitation session survives server restart without entering its token again");
        using(var publicHttp=new HttpRequestMessage(HttpMethod.Get,"/web/")){publicHttp.Headers.Host=$"public.example:{port}";Check((await first.SendAsync(publicHttp)).IsSuccessStatusCode,"Explicit HTTP opt-in permits the public web interface without TLS");}
        var httpLink=LibraryServer.WebInvitationLink($"http://public.example:{port}",invitation,true);Check(httpLink.StartsWith($"http://public.example:{port}/web/#join=",StringComparison.Ordinal),"HTTP invitation links require and support the explicit opt-in");
        Console.WriteLine("Collab web checks passed. Fixture: "+dir);
        HttpClient Client()=>new(new HttpClientHandler{CookieContainer=new CookieContainer()}){BaseAddress=address};
        async Task Login(HttpClient client,string secret){var response=await Post(client,"/web/login",new{invitation=CollabPairing.Encode(new CollabInvitation(address.ToString(),secret,Encrypted:true))});response.EnsureSuccessStatusCode();Check(response.Headers.GetValues("Set-Cookie").Single().Contains("httponly",StringComparison.OrdinalIgnoreCase),"Login creates an HttpOnly invitation session");}
        async Task<HttpResponseMessage> Post(HttpClient client,string route,object body,string? revision=null){var request=new HttpRequestMessage(HttpMethod.Post,route){Content=JsonContent.Create(body)};request.Headers.Add("Origin",address.GetLeftPart(UriPartial.Authority));request.Headers.Add("X-Cratebase-Web","1");if(revision!=null)request.Headers.TryAddWithoutValidation("If-Match",revision);return await client.SendAsync(request);}
    }
    private sealed class HostPlaybackSpy:Cratebase.Core.Abstractions.IRemotePlayback
    {
        public Cratebase.Core.Abstractions.RemotePlaybackState? VisualState;public double Volume=80;public long? CurrentId;public Func<Cratebase.Core.Abstractions.RemotePlaybackCommand,CancellationToken,Task>? Control;
        public int FailingReads,FailedReads,Unloads;public bool DenyReads;
        public Task FollowRoomAsync(Track? track,string? path,double position,bool playing,Func<Cratebase.Core.Abstractions.RemotePlaybackCommand,CancellationToken,Task>? control,CancellationToken ct){if(track==null)Interlocked.Increment(ref Unloads);CurrentId=track?.Id;Control=control;return Task.CompletedTask;}
        public Task<Cratebase.Core.Abstractions.RemotePlaybackState> ReadAsync(CancellationToken ct){if(DenyReads)throw new UnauthorizedAccessException("Fixture access revoked");if(Volatile.Read(ref FailingReads)>0){Interlocked.Decrement(ref FailingReads);Interlocked.Increment(ref FailedReads);throw new IOException("Fixture temporary status failure");}return Task.FromResult(VisualState??new Cratebase.Core.Abstractions.RemotePlaybackState(null,false,0,0,Volume,[],0));}
        public Task LoadAsync(IReadOnlyList<Track> queue,int index,long position,bool playing,CancellationToken ct)=>Task.CompletedTask;
        public Task CommandAsync(Cratebase.Core.Abstractions.RemotePlaybackCommand command,CancellationToken ct){if(command.Action=="volume")Volume=command.Volume??Volume;return Task.CompletedTask;}
    }
    private static void Check(bool condition,string message){if(!condition)throw new Exception(message);Console.WriteLine("PASS: "+message);}
}

