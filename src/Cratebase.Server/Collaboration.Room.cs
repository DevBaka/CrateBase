using System.Collections.Concurrent;
using System.Text.Json;
using Cratebase.Core.Models;
using Microsoft.AspNetCore.Http;
namespace Cratebase.Server;

public sealed record CollabRoomEntry(Guid Id,long TrackId,string AddedBy,string Title="",string Artist="",string? ContentHash=null,bool Automatic=false);
public sealed record CollabRoomState(long Revision,CollabRoomEntry[] Queue,int Index,bool Playing,double PositionMs,DateTime ServerUtc,string ChangedBy,CollabTrack? Track,string PlaybackMode="order",RoomMixInfo? Mix=null,string MixStyle="off",bool HostPlaybackAvailable=false,bool HostPlayback=false,bool LinkDownloadsAvailable=false,Guid? HistorySessionId=null,ShufflePreferences? ShufflePreferences=null,string? MixStatus=null,long? RootId=null,string? ContinuousAudioKey=null,double? AudioPositionMs=null,CollabTrack? NextTrack=null);
public sealed record CollabRoomCommand(string Action,long Revision,Guid Operation,long? TrackId=null,Guid? EntryId=null,double? PositionMs=null,string? PlaybackMode=null,string? MixStyle=null,RoomMixMarkers? Markers=null,long? ExpectedNextTrackId=null,string? OutputDevice=null,ShufflePreferences? ShufflePreferences=null,LiveDjSettings? DjSettings=null,string? ExpectedMixKey=null,Guid? ClientId=null,string? ActorName=null);

public sealed partial class Collaboration
{
    // Playback snapshots preserve source position; offline time does not advance the session.
    private sealed class Room
    {
        public ObservedTransition? LastTransition;
        public Task<PreparedSessionResume>? ResumeTask;public CancellationTokenSource? ResumeCancel;
        public bool ResumeChecked;public DateTime ResumeSavedUtc;public RoomBeatAnchor? BeatAnchor;public string? MixError;public string MixStyle="off";public RoomMixMarkers? Markers;public long MixNext;public string? MixKey;public Task<RoomMixResult>? MixJob;public CancellationTokenSource? MixCancel;public bool MixActive;
        public Guid? ContinuityEntry;public Guid? MixSelectionEntry;public readonly List<Track> RejectedMixTracks=[];public string? MixSelectionNote;public DateTime MixStartedUtc;public string? PendingPreviewKey;
        public Guid AudioSessionId=Guid.NewGuid();public double AudioOffsetMs;
        public LiveDjSettings DjSettings=new();public DateTime Started=DateTime.UtcNow;public string? ApprovedMixKey;
        public double EarliestMixStart;
        public Task<long?>? AdvisorTask;public CancellationTokenSource? AdvisorCancel;public long AdvisorTrack;public RoomSource? AdvisorSource;
        public string Mode="order";public RoomSource? Source;public ShufflePreferences Preferences=new();public Guid? HistorySessionId;public Guid? LoggedHistoryEntry;
        public Track? LastAudible;public Guid? LastAudibleEntry,ExplicitPlayEntry;public readonly List<Track> RecentAudible=[];
        public Guid? LoggedIncomingHistoryEntry;
        public bool SeekSinceIncoming;
        public long Revision=1;public List<CollabRoomEntry> Queue=[];public int Index=-1;public bool Playing;
        public double PositionMs;public DateTime Updated=DateTime.UtcNow;public string ChangedBy="";
        public Dictionary<Guid,DateTime> Operations=[];
        public double Position(DateTime now)=>PositionMs+(Playing?(now-Updated).TotalMilliseconds:0);
    }
    private const int PendingRoomLimit=200;
    private static int PendingRoomCount(Room room)=>room.Index<0?0:Math.Max(0,room.Queue.Count-room.Index-1);
    private void TrimRoomHistory(long root,Room room)
    {
        // The durable listening history is separate; retain only a small window for Previous.
        var remove=Math.Max(0,(room.Index<0?room.Queue.Count:room.Index)-20);
        if(remove>0){room.Queue.RemoveRange(0,remove);if(room.Index>=0)room.Index-=remove;room.Revision++;}
        PruneRoomSources(root,room);
    }
    private readonly ConcurrentDictionary<long,Room> rooms=new();private readonly SemaphoreSlim roomGate=new(1,1);
    private async Task HandleRoomAsync(HttpContext context,CollabGrant grant,PlaylistNode[] scope,StreamCache cache,ServerSettings settings)
    {
        if(!grant.Rights.Stream||!grant.Rights.ListenTogether)throw new UnauthorizedAccessException("Einladung erlaubt kein gemeinsames Hören.");
        var ct=context.RequestAborted;CollabRoomCommand? command=null;
        if(HttpMethods.IsPost(context.Request.Method))command=await context.Request.ReadFromJsonAsync<CollabRoomCommand>(ct)??throw new ArgumentException("Raumaktion fehlt.");
        else if(!HttpMethods.IsGet(context.Request.Method)){context.Response.StatusCode=405;return;}
        if(command?.Action=="approve-mix"&&command.ExpectedMixKey is {} previewKey)
            await MaterializeApprovedMix(grant,scope,previewKey,cache,settings,ct);
        var groupState=await ReadAsync(ct);var group=groupState.Collections.FirstOrDefault(c=>c.RootId==grant.RootId&&c.Shared);
        if(group!=null&&groupState.GroupOwners.TryGetValue(group.Id,out var owner)&&owner!=groupState.HostId)
        {
            var connection=await SharedRoomOwnerAsync(grant.RootId,ct)??throw new InvalidOperationException("Gemeinsamer Hörraum-Besitzer nicht mit Hörraum-Zugang verbunden.");
            using var client=new CollaborationClient(this,tracks,roots,playlists);
            if(command?.Action=="markers")command=command with{TrackId=command.TrackId is {} current?PeerSourceId(connection,current):null,ExpectedNextTrackId=command.ExpectedNextTrackId is {} next?PeerSourceId(connection,next):null};
            if(command?.Action is "play" or "enqueue")
            {
                if(command.TrackId is not {} localId)throw new ArgumentException("Track fehlt.");await ListeningTrack(localId,grant,scope,ct);
                var remoteRoom=await client.RoomAsync(connection,ct);
                await PlayMirroredSelectionAsync(new(localId,new(new(LibraryTargetKind.Collection,"Hörraum-Auswahl")),command.PlaybackMode??remoteRoom.PlaybackMode,command.MixStyle),grant,ct,command.Action,command);
                command=null;
            }
            var shared=command==null?await client.RoomAsync(connection,ct):await client.RoomCommandAsync(connection,command,ct);
            var usePlaybackCache=false;
            if(shared.Track is {} audible)
            {
                var existing=groupState.SharedFiles.GetValueOrDefault(group.Id.ToString("N")+":"+audible.ContentHash);
                var localCopy=existing>0?await tracks.GetByIdAsync(existing,ct):null;
                var existingRoot=localCopy==null?null:(await roots.GetAllAsync(ct)).FirstOrDefault(r=>r.Id==localCopy.LibraryRootId);
                usePlaybackCache=existingRoot==null||!File.Exists(LibraryServer.ContainedPath(existingRoot.Path,localCopy!.RelativePath));
                if(usePlaybackCache)await PreparePeerAudioAsync(connection,audible,ct);
            }
            long LocalId(long remote,string? hash){var own=hash==null?0:groupState.SharedFiles.GetValueOrDefault(group.Id.ToString("N")+":"+hash);return PeerPresentationId(connection,remote,own>0&&!(usePlaybackCache&&remote==shared.Track?.Id)?own:0);}
            // Analysis candidates can change repeatedly. Prefetch the accepted
            // mix partner, ordinary next song, or the final near-end fallback.
            if(shared.Mix!=null||shared.MixStyle=="off"||shared.Track?.DurationMs-shared.PositionMs<30000)WarmPeerNext(connection,shared.NextTrack);
            Track? cachedNext=null;
            if(shared.NextTrack is {} nextRemote&&peerAudioTracks.TryGetValue((connection.Id,nextRemote.Id),out var nextId))
            {
                cachedNext=await tracks.GetByIdAsync(nextId,ct);
                if(cachedNext!=null)await RegisterPeerPlaybackScopeAsync(cachedNext,grant,ct);
            }
            var queue=shared.Queue.Select(e=>e with{TrackId=LocalId(e.TrackId,e.ContentHash)}).ToArray();
            var playing=shared.Track is {} incoming?LocalId(incoming.Id,incoming.ContentHash):0;
            var local=playing>0?await tracks.GetByIdAsync(playing,ct):null;
            if(local!=null&&peerAudioTracks.Values.Contains(local.Id))await RegisterPeerPlaybackScopeAsync(local,grant,ct);
            if(shared.Mix is {} remoteMix)try{await PreparePeerMixAsync(grant.RootId,connection,remoteMix,ct);}catch(Exception ex) when(ex is HttpRequestException or IOException or KeyNotFoundException){/* Keep original audio available if the remote mix has just expired. */}
            await context.Response.WriteAsJsonAsync(shared with{RootId=grant.RootId,Queue=queue,Track=local==null?null:SharedDto(local,groupState),Mix=shared.Mix is {} m?m with{TrackId=LocalId(m.TrackId,null),NextTrackId=LocalId(m.NextTrackId,null)}:null,ContinuousAudioKey=null,NextTrack=cachedNext==null?null:SharedDto(cachedNext,groupState)},ct);return;
        }
        await roomGate.WaitAsync(ct);
        try
        {
            var current=await ReadAsync(ct);if(RoomGrant(current,grant.Id)==null){context.Response.StatusCode=401;return;}
            var room=rooms.GetOrAdd(grant.RootId,_=>new());if(command?.Action is "play" or "clear"){CancelSessionResume(room);room.ResumeChecked=true;}
            else try{await RestoreRoomResume(grant.RootId,room,grant,ct);}catch(SessionResumePendingException ex){await context.Response.WriteAsJsonAsync(new CollabRoomState(room.Revision,[], -1,false,0,DateTime.UtcNow,"Wiederverbinden",null,MixStatus:ex.Message,RootId:grant.RootId),ct);return;}if(room.Revision==1&&room.Queue.Count==0){var savedMode=await state.ReadAsync("room-playback-mode:"+grant.RootId,ct);if(savedMode is "off" or "order" or "shuffle" or "dj")room.Mode=savedMode;var savedStyle=await state.ReadAsync("room-automix-style:"+grant.RootId,ct);if(savedStyle is "off" or "short" or "smooth" or "genre")room.MixStyle=savedStyle;var savedDj=await state.ReadAsync("room-dj-settings:"+grant.RootId,ct);if(savedDj!=null){try{var config=JsonSerializer.Deserialize<LiveDjSettings>(savedDj);config?.Validate();room.DjSettings=config??new();}catch(Exception ex) when(ex is JsonException or ArgumentException){room.DjSettings=new();}}}var now=DateTime.UtcNow;
            Track? track=null;
            async Task<Track?> CurrentTrack()
            {
                while(room.Index>=0&&room.Index<room.Queue.Count)
                {
                    try{var selected=await RoomDuration(await ListeningTrack(room.Queue[room.Index].TrackId,grant,scope,ct),settings,ct);
                        if(room.Queue[room.Index].Id!=room.LastAudibleEntry&&room.Queue[room.Index].Id!=room.ExplicitPlayEntry&&PlaybackIdentity.Same(room.LastAudible,selected)){room.Queue.RemoveAt(room.Index);room.PositionMs=0;room.Updated=now;room.Revision++;continue;}
                        room.Source?.Played.Add(selected.Id);if(room.MixJob?.IsCompletedSuccessfully==true&&room.MixJob.Result.Info.TrackId!=selected.Id)room.MixActive=false;return selected;}
                    catch(KeyNotFoundException){room.Queue.RemoveAt(room.Index);room.PositionMs=0;room.Updated=now;room.Revision++;}
                }
                var next=await ContinueRoomAsync(room,grant,ct);
                if(next!=null){
                    room.Queue.Add(new(Guid.NewGuid(),next.Id,"Automatisch",next.DisplayTitle,next.DisplayArtist,current.FileHashes.GetValueOrDefault(next.Id),Automatic:true));room.Index=room.Queue.Count-1;room.Revision++;return next;}
                room.Index=-1;room.Playing=false;room.PositionMs=0;return null;
            }
            track=await CurrentTrack();
            double EffectiveDuration()=>room.MixActive&&room.MixJob?.IsCompletedSuccessfully==true?room.MixJob.Result.Info.Markers.EndMs:track?.DurationMs??0;
            while(room.Playing&&track is {DurationMs:>0}&&room.Position(now)>=EffectiveDuration())
            {
                var audioAtNow=room.AudioOffsetMs+room.Position(now);
                var endedEntry=room.Index>=0&&room.Index<room.Queue.Count?room.Queue[room.Index]:null;var endedTrack=track;
                ObserveTransition(grant.RootId,room,now,true);
                var remainder=room.Position(now)-EffectiveDuration();var mix=room.MixActive&&room.MixJob?.IsCompletedSuccessfully==true?room.MixJob.Result.Info:null;room.MixActive=false;room.MixKey=null;room.Markers=null;if(mix?.BeatSyncVerified==true)room.BeatAnchor=new(mix.NextTrackId,mix.GridBMs,mix.BpmB);room.Index++;room.PositionMs=remainder+(mix==null?0:mix.Markers.IncomingMs+(mix.Markers.EndMs-mix.Markers.StartMs)*mix.Tempo);room.Updated=now;room.Revision++;track=await CurrentTrack();room.AudioOffsetMs=audioAtNow-room.Position(now);
                if(endedEntry!=null&&track!=null&&track.Id!=endedTrack.Id&&room.LastTransition?.OccurrenceId!=endedEntry.Id)
                    room.LastTransition=new(endedEntry.Id,grant.RootId,now,endedTrack.Id,track.Id,endedTrack.DisplayTitle,endedTrack.DisplayArtist,track.DisplayTitle,track.DisplayArtist,room.Source?.Label??"Warteschlange",room.Mode,endedTrack.DurationMs,null,null,room.MixSelectionNote??"Automatischer Trackwechsel ohne Mix",true);
            }
            TrimRoomHistory(grant.RootId,room);
            if(command!=null)
            {
                if(command.Operation==Guid.Empty)throw new ArgumentException("Operations-ID fehlt.");
                if(!room.Operations.ContainsKey(command.Operation))
                {
                    if(command.Revision!=room.Revision){if(command.Action=="approve-mix")room.PendingPreviewKey=null;context.Response.StatusCode=409;return;}
                    var position=room.Position(now);var action=command.Action;var actor=RoomActor(grant,command);
                    command.DjSettings?.Validate();
                    if(action=="dj-settings"&&command.DjSettings==null)throw new ArgumentException("DJ-Einstellungen fehlen.");
                    if(action=="approve-mix"&&(room.MixJob?.IsCompletedSuccessfully!=true||command.ExpectedMixKey==null||command.ExpectedMixKey!=room.MixJob!.Result.Info.Key))throw new ArgumentException("Vorschlag geändert; aktuellen Übergang erneut prüfen.");
                    var audibleMix=room.MixActive&&room.MixJob?.IsCompletedSuccessfully==true&&position>=room.MixJob.Result.Info.Markers.StartMs;
                    if(audibleMix&&(action is "automix" or "markers"||action=="remove"&&room.Index+1<room.Queue.Count&&room.Queue[room.Index+1].Id==command.EntryId))throw new ArgumentException("Der Übergang läuft bereits. Änderungen nach dem Basswechsel/Handoff vornehmen; Pause, Seek und Nächster bleiben verfügbar.");
                    // Validate everything before changing room state.
                    Track? requested=null;
                    if(action is "enqueue" or "play")
                    {
                        if(command.TrackId is not {} id)throw new ArgumentException("Track auswählen.");requested=await ListeningTrack(id,grant,scope,ct);
                        if(action=="enqueue"&&room.Index>=0&&room.Queue.Skip(room.Index+1).Count(e=>!e.Automatic)>=PendingRoomLimit)throw new ArgumentException("Warteschlange voll (200 noch ausstehende Tracks). Jetzt abspielen bleibt möglich.");
                        var sourceRoot=(await roots.GetAllAsync(ct)).FirstOrDefault(r=>r.Id==requested.LibraryRootId);
                        if(sourceRoot==null||!File.Exists(LibraryServer.ContainedPath(sourceRoot.Path,requested.RelativePath)))throw new ArgumentException("Track beim Besitzer nicht erreichbar.");
                    }
                    if(action=="output"&&(command.OutputDevice is not ("browser" or "desktop")||command.OutputDevice=="desktop"&&!settings.AllowHostRoomPlayback))throw new ArgumentException("Desktop-Wiedergabe muss in den Server-Einstellungen erlaubt sein.");
                    if(action=="automix"&&command.MixStyle is not ("off" or "short" or "smooth" or "genre"))throw new ArgumentException("Ungültiger Automix-Stil.");
                    if(action=="play"&&command.MixStyle!=null&&command.MixStyle is not("off" or "short" or "smooth" or "genre"))throw new ArgumentException("Ungültiger Automix-Stil.");
                    if(action=="markers"){if(track==null||room.Index+1>=room.Queue.Count||command.Markers==null||command.TrackId!=track.Id||command.ExpectedNextTrackId!=room.Queue[room.Index+1].TrackId)throw new ArgumentException("Zwei Tracks und Marker benötigt.");var incoming=await ListeningTrack(room.Queue[room.Index+1].TrackId,grant,scope,ct);RoomMixRenderer.Validate(command.Markers,track,incoming,track.Bpm is >0&&incoming.Bpm is >0?track.Bpm.Value/incoming.Bpm.Value:1);if(command.Markers.StartMs<room.Position(now)+5000)throw new ArgumentException("Marker mindestens fünf Sekunden vor der aktuellen Position setzen oder den Track neu starten.");}
                    command.ShufflePreferences?.Validate();if(command.PlaybackMode!=null&&command.PlaybackMode is not ("off" or "order" or "shuffle" or "dj"))throw new ArgumentException("Ungültiger Wiedergabemodus.");
                    if(action=="mode"&&command.PlaybackMode is not ("off" or "order" or "shuffle" or "dj"))throw new ArgumentException("Ungültiger Wiedergabemodus.");
                    if(action=="seek"&&(command.PositionMs is not {} seek||!double.IsFinite(seek)||seek<0||track==null||track.DurationMs<=0||seek>=EffectiveDuration()))throw new ArgumentException("Ungültige Abspielposition.");
                    var remove=action=="remove"?room.Queue.FindIndex(e=>e.Id==command.EntryId):-1;
                    if(action=="remove"&&remove<0)throw new ArgumentException("Warteschlangeneintrag fehlt.");
                    var removesCurrent=action=="remove"&&remove==room.Index;
                    switch(action)
                    {
                        case "dj-settings":room.DjSettings=command.DjSettings!;room.AdvisorCancel?.Cancel();room.AdvisorTask=null;await state.WriteAsync("room-dj-settings:"+grant.RootId,JsonSerializer.Serialize(room.DjSettings),ct);break;
                        case "approve-mix":room.ApprovedMixKey=room.MixJob!.Result.Info.Key;room.PendingPreviewKey=null;break;
                        case "enqueue":
                            if(room.Index<0)room.Started=now;
                            if(PendingRoomCount(room)>=PendingRoomLimit)for(var i=room.Queue.Count-1;i>room.Index;i--)if(room.Queue[i].Automatic)room.Queue.RemoveAt(i);
                            var insertion=room.Queue.FindIndex(Math.Max(0,room.Index+1),e=>e.Automatic);
                            if(insertion<0)insertion=room.Queue.Count;
                            if(audibleMix)insertion=Math.Max(insertion,room.Index+2);
                            room.Queue.Insert(insertion,new(Guid.NewGuid(),requested!.Id,actor,requested.DisplayTitle,requested.DisplayArtist,current.FileHashes.GetValueOrDefault(requested.Id)));
                            if(room.Index<0){room.Index=insertion;position=0;room.Playing=true;room.MixActive=false;room.MixKey=null;room.Markers=null;}
                            break;
                        case "play":
                            if(command.MixStyle!=null){room.MixStyle=command.MixStyle;await state.WriteAsync("room-automix-style:"+grant.RootId,room.MixStyle,ct);}
                            if(room.Index<0)room.Started=now;
                            if(PlaybackIdentity.Same(track,requested))
                            {
                                if(context.Items["room-source"] is RoomSource sameSource){
                                    room.Source?.ShuffleCancel?.Cancel();room.Source=sameSource;
                                    for(var i=room.Queue.Count-1;i>room.Index+(audibleMix?1:0);i--)if(room.Queue[i].Automatic)room.Queue.RemoveAt(i);
                                    if(!audibleMix){room.MixCancel?.Cancel();room.MixJob=null;room.MixKey=null;room.MixActive=false;room.Markers=null;}
                                }
                                if(command.PlaybackMode!=null)room.Mode=command.PlaybackMode;room.Playing=true;break;
                            }
                            if(command.ShufflePreferences!=null)room.Preferences=command.ShufflePreferences;if(command.PlaybackMode!=null)room.Mode=command.PlaybackMode;
                            room.Source?.ShuffleCancel?.Cancel();room.MixActive=false;room.MixKey=null;room.Markers=null;room.Source=context.Items["room-source"] as RoomSource;
                            // Starting now must never be blocked by the pending limit or skip manual requests.
                            if(room.Index<0)room.Queue.Clear();
                            else
                            {
                                for(var i=room.Queue.Count-1;i>room.Index;i--)if(room.Queue[i].Automatic)room.Queue.RemoveAt(i);
                                var queuedOccurrence=room.Queue.FindIndex(room.Index+1,e=>e.TrackId==requested!.Id);
                                if(queuedOccurrence>=0)room.Queue.RemoveAt(queuedOccurrence);
                            }
                            var playIndex=room.Index+1;
                            room.Queue.Insert(playIndex,new(Guid.NewGuid(),requested!.Id,actor,requested.DisplayTitle,requested.DisplayArtist,current.FileHashes.GetValueOrDefault(requested.Id)));
                            room.Index=playIndex;room.ExplicitPlayEntry=room.Queue[playIndex].Id;room.Playing=true;position=0;break;
                        case "output":HostRoomRoot=command.OutputDevice=="desktop"?grant.RootId:null;break;
                        case "automix":room.ContinuityEntry=null;if(command.PlaybackMode!=null)room.Mode=command.PlaybackMode;await state.WriteAsync("room-automix-style:"+grant.RootId,command.MixStyle!,ct);room.MixStyle=command.MixStyle!;room.MixActive=false;room.MixKey=null;room.Markers=null;room.MixCancel?.Cancel();room.MixJob=null;break;
                        case "markers":room.ContinuityEntry=null;room.Markers=command.Markers;room.MixActive=false;room.MixKey=null;break;
                        case "mode":room.Mode=command.PlaybackMode!;if(command.ShufflePreferences!=null&&room.Preferences!=command.ShufflePreferences){
                            room.Preferences=command.ShufflePreferences;
                            // Rebuild only inaudible automatic suggestions; explicit requests remain playable.
                            var pinned=audibleMix&&room.Index+1<room.Queue.Count?room.Queue[room.Index+1].Id:(Guid?)null;
                            for(var i=room.Queue.Count-1;i>room.Index;i--)if(room.Queue[i].Automatic&&room.Queue[i].Id!=pinned)room.Queue.RemoveAt(i);
                            if(!audibleMix){room.MixCancel?.Cancel();room.MixJob=null;room.MixKey=null;room.Markers=null;room.MixActive=false;room.ContinuityEntry=null;}
                        }if(room.Source!=null){room.Source.Exhausted=false;room.Source.ShuffleCancel?.Cancel();room.Source.ShuffleTask=null;}break;
                        case "pause":room.Playing=false;break;
                        case "resume":if(track!=null)room.Playing=true;break;
                        case "seek":position=command.PositionMs!.Value;room.SeekSinceIncoming=true;break;
                        case "next":room.Index++;position=0;room.MixActive=false;room.MixKey=null;room.Markers=null;break;
                        case "previous":room.MixActive=false;room.MixKey=null;room.Markers=null;room.Index=Math.Max(0,room.Index-1);position=0;break;
                        case "remove":room.Queue.RemoveAt(remove);if(remove<room.Index)room.Index--;else if(remove==room.Index)position=0;break;
                        case "clear":if(discoverySessions.TryGetValue(grant.RootId,out var discovery))discovery.Cancel?.Cancel();room.LastTransition=null;room.ContinuityEntry=null;room.AdvisorCancel?.Cancel();room.AdvisorTask=null;room.LastAudible=null;room.LastAudibleEntry=null;room.HistorySessionId=null;room.LoggedHistoryEntry=null;room.Source?.ShuffleCancel?.Cancel();room.MixActive=false;room.MixKey=null;room.MixCancel?.Cancel();room.MixJob=null;room.Source=null;room.Queue.Clear();room.Index=-1;room.Playing=false;position=0;break;
                        default:throw new ArgumentException("Unbekannte Raumaktion.");
                    }
                    if((action is "mode" or "automix")&&command.PlaybackMode!=null)await state.WriteAsync("room-playback-mode:"+grant.RootId,command.PlaybackMode,ct);
                    room.PositionMs=position;room.Updated=now;room.ChangedBy=actor;room.Revision++;
                    if(action is "seek" or "next" or "previous" or "clear"||removesCurrent||action=="play"&&!PlaybackIdentity.Same(track,requested)){room.AudioSessionId=Guid.NewGuid();room.AudioOffsetMs=-position;}
                    if(room.Operations.Count>=512)foreach(var old in room.Operations.OrderBy(p=>p.Value).Take(256).ToArray())room.Operations.Remove(old.Key);
                    room.Operations[command.Operation]=now;track=await CurrentTrack();
                }
            }
            TrimRoomHistory(grant.RootId,room);
            await StartRoomShufflePreparationAsync(room,ct);
            if(room.Playing&&track!=null&&room.Index>=0&&room.Index<room.Queue.Count&&room.LoggedHistoryEntry!=room.Queue[room.Index].Id)
            {
                room.LastAudible=track;room.LastAudibleEntry=room.Queue[room.Index].Id;RememberAudible(room,track);
                var history=new Cratebase.Core.Services.ListeningSessionStore(state,playlists,tracks);
                room.HistorySessionId??=(await history.CreateAsync("Hörraum · "+(current.Collections.FirstOrDefault(c=>c.RootId==grant.RootId)?.Name??grant.Label),room.Source==null?"Manuelle Warteschlange":room.Source.Label,grant.RootId,ct)).Id;
                await history.AppendAsync(room.HistorySessionId.Value,room.Queue[room.Index].Id,track,ct);room.LoggedHistoryEntry=room.Queue[room.Index].Id;
            }
            room.MixError=null;try{await PrepareRoomMix(room,track,grant,scope,settings,cache,ct);}catch(Exception ex) when(ex is IOException or KeyNotFoundException or ArgumentException){room.MixActive=false;room.MixError=ex.Message;}
            ObserveTransition(grant.RootId,room,now);
            if(room.Playing&&room.MixActive&&room.MixJob?.IsCompletedSuccessfully==true&&room.HistorySessionId is {} historyId&&room.Position(now)>=room.MixJob.Result.Info.Markers.StartMs&&room.Index+1<room.Queue.Count&&room.LoggedIncomingHistoryEntry!=room.Queue[room.Index+1].Id)
            {
                var entry=room.Queue[room.Index+1];var incoming=await ListeningTrack(entry.TrackId,grant,scope,ct);var heardAt=room.SeekSinceIncoming?now:now-TimeSpan.FromMilliseconds(Math.Max(0,room.Position(now)-room.MixJob.Result.Info.Markers.StartMs));
                await new Cratebase.Core.Services.ListeningSessionStore(state,playlists,tracks).AppendAsync(historyId,entry.Id,incoming,ct,heardAt);room.LoggedIncomingHistoryEntry=entry.Id;room.SeekSinceIncoming=false;RememberAudible(room,incoming);
            }
            var needsReview=room.MixJob?.IsCompletedSuccessfully==true&&(room.MixJob.Result.Info.RequiresReview||room.DjSettings.ReviewWarnings&&room.MixJob.Result.Info.Warnings?.Length>0)&&room.ApprovedMixKey!=room.MixJob.Result.Info.Key;
            var mixStatus=room.MixStyle=="off"?"Automix aus":room.MixError??(room.MixJob?.IsFaulted==true?"Keine Überblendung: "+room.MixJob.Exception!.GetBaseException().Message:room.MixActive?"Überblendung bereit":needsReview?room.DjSettings.RunsAutonomously&&room.Mode=="dj"?"DJ-Automatik: ungeeigneter langer Mix; Alternative oder kurzer Ausweichübergang wird vorbereitet":"Keine automatische Überblendung: Sync/Übergang muss geprüft und freigegeben werden":room.MixJob?.IsCompletedSuccessfully==true?"Analyse zu spät fertig – nächster Start nutzt sie":room.MixJob!=null?"Übergang wird analysiert und vorbereitet":track==null&&room.Source?.Exhausted==true?"Keine weiteren passenden erreichbaren Tracks in der gewählten Quelle.":"Nächsten Track einreihen oder automatisch weiter aktivieren");
            if(room.DjSettings.UseLocalAi)mixStatus+=" · "+(room.AdvisorTask?.IsFaulted==true?room.AdvisorTask.Exception!.GetBaseException().Message:room.AdvisorTask?.IsCanceled==true?"KI abgebrochen; Metadaten-Auswahl aktiv":room.AdvisorTask?.IsCompletedSuccessfully==true?"KI-Auswahl geprüft":room.AdvisorTask!=null?"KI-Vorauswahl läuft; Musik läuft weiter":"KI für nächsten Track aktiviert");
            if(room.MixSelectionNote!=null)mixStatus+=" · "+room.MixSelectionNote;
            CollabTrack? nextDto=null;
            if(room.Index>=0&&room.Index+1<room.Queue.Count)
                try{nextDto=SharedDto(await ListeningTrack(room.Queue[room.Index+1].TrackId,grant,scope,ct),current);}catch(KeyNotFoundException){}
            // Source resolution and preparation can take time; publish position and timestamp from the same fresh clock sample.
            now=DateTime.UtcNow;
            await SaveRoomResume(grant.RootId,room,command!=null);
            await context.Response.WriteAsJsonAsync(new CollabRoomState(room.Revision,room.Queue.ToArray(),room.Index,room.Playing,room.Position(now),now,room.ChangedBy,track==null?null:SharedDto(track,current) with{DurationMs=checked((int)EffectiveDuration())},room.Mode,room.MixActive&&room.MixJob?.IsCompletedSuccessfully==true?room.MixJob.Result.Info:null,room.MixStyle,settings.AllowHostRoomPlayback,HostRoomRoot==grant.RootId,settings.AllowListeningDownloads&&grant.Rights.QueueLinks,room.HistorySessionId,room.Preferences,mixStatus,grant.RootId,settings.ContinuousRoomAudioEnabled&&room.MixStyle!="off"?room.AudioSessionId.ToString("N"):null,room.AudioOffsetMs+room.Position(now),nextDto),ct);
        }
        finally{roomGate.Release();}
    }
}

