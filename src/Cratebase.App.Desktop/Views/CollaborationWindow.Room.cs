using System.Text.Json;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Threading;
using Cratebase.Audio;
using Cratebase.Core.Abstractions;
using Cratebase.Core.Models;
using Cratebase.Server;
namespace Cratebase.App.Desktop.Views;

public sealed partial class CollaborationWindow
{
    private readonly DispatcherTimer roomTimer=new(){Interval=TimeSpan.FromSeconds(1)};
    private CollabRoomState? roomState;private CollabConnection? roomPeer;private bool roomBusy,roomFollowing;
    private LibVlcAudioPlayer? roomAudio;private CollabRangeStream? roomStream;private Guid? playingEntry;
    private CancellationTokenSource? roomLifetime;private long lastSeek;private bool roomNeedsInitialPosition;private long lastRoomSampleStamp;
    private readonly TextBlock roomStatus=new(){Text="Freigabe im Freunde-Tab auswählen, dann Hörraum beitreten.",TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    private readonly ListBox roomQueue=new(){MinHeight=200};
    private readonly Slider roomPosition=new(){Minimum=0,Maximum=1};
    private readonly Slider roomVolume=new(){Minimum=0,Maximum=100,Value=80,Width=180};
    private readonly ComboBox roomQuality=new(){ItemsSource=new[]{96,160,256,320},SelectedItem=160,Width=90};
    private Control BuildRoom()
    {
        var panel=Stack();
        panel.Children.Add(new TextBlock{Text="1 · Einladung unter Freunde annehmen   2 · Raum beitreten   3 · Bei Bedarf eigene Musikordner freigeben",TextWrapping=Avalonia.Media.TextWrapping.Wrap});panel.Children.Add(new TextBlock{Text="Ein Hörraum pro Freigabe. Mit freigegebenem Hörraum-Recht können alle auswählen, pausieren und weiterschalten. Jeder hört einen eigenen komprimierten Stream; Lautstärke und persönliche Bewertungen bleiben individuell.",TextWrapping=Avalonia.Media.TextWrapping.Wrap});
        panel.Children.Add(Line(Do("Hörraum beitreten / folgen",JoinRoom),Do("Raum verlassen",()=>{LeaveRoom();return Task.CompletedTask;}),new TextBlock{Text="kbit/s"},roomQuality,new TextBlock{Text="Eigene Lautstärke"},roomVolume));
        panel.Children.Add(Line(Do("Eigenen Musikordner zur Session freigeben …",async()=>{if(roomPeer==null||prepareSharing==null)throw new InvalidOperationException("Zuerst einem Raum beitreten.");var folders=await StorageProvider.OpenFolderPickerAsync(new(){Title="Ordner für aktuelle Session freigeben",AllowMultiple=false});if(folders.Count==0)return;await store.PublishLocalSessionSourcesAsync(await store.LocalSessionRootAsync(roomPeer,Token),await prepareSharing(Token),folders[0].Path.LocalPath,Token,new Progress<ScanProgress>(p=>status.Text=$"Index: {p.FilesSeen} Dateien · {p.FilesAdded} neu"));await client.RefreshSessionSourcesNowAsync(roomPeer,Token);status.Text="Ordner für Teilnehmer zum Streamen und Kopieren freigegeben.";}),Do("Eigene Session-Freigaben beenden",async()=>{if(roomPeer==null)return;await store.RemoveLocalSessionSourcesAsync(await store.LocalSessionRootAsync(roomPeer,Token),Token);await client.RefreshSessionSourcesNowAsync(roomPeer,Token);}))); 
        roomVolume.ValueChanged+=(_,_)=>{if(roomAudio!=null)roomAudio.Volume=(float)(roomVolume.Value/100);};
        roomQuality.SelectionChanged+=(_,_)=>{playingEntry=null;};
        panel.Children.Add(roomStatus);panel.Children.Add(roomPosition);
        panel.Children.Add(Line(Do("Zurück",()=>SendRoomCommand("previous")),Do("Play/Pause im Raum",()=>SendRoomCommand(roomState?.Playing==true?"pause":"resume")),Do("Weiter",()=>SendRoomCommand("next")),Do("Raum an Reglerposition setzen",()=>SendRoomCommand("seek",position:roomPosition.Value)),Do("Nur für mich pausieren",()=>{roomFollowing=false;roomAudio?.Pause();return Task.CompletedTask;})));
        panel.Children.Add(Line(Do("Browser-Auswahl jetzt spielen",()=>SendRoomCommand("play",(table.SelectedItem as CollabTrack)?.Id)),Do("Browser-Auswahl in Warteschlange",()=>SendRoomCommand("enqueue",(table.SelectedItem as CollabTrack)?.Id)),Do("Markierten Eintrag entfernen",()=>SendRoomCommand("remove",entry:(roomQueue.SelectedItem as CollabRoomEntry)?.Id)),Do("Aktuellen Track bewerten",async()=>{if(roomState?.Track is {} track){await SelectReview(track);ShowReviews();}} )));
        var roomTags=new WrapPanel();foreach(var field in TrackMetadata.Fields.Where(f=>f.Kind==MetadataKind.Boolean)){var key=field.Key;roomTags.Children.Add(Do(field.Key=="club"?"Club":field.Label,()=>ToggleRoomTag(key)));}panel.Children.Add(roomTags);panel.Children.Add(roomSharedTargets);
        panel.Children.Add(Line(Do("Aktuellen Track lokal einsortieren",ImportRoomTrack),Do("Aktuellen Track zur Club Collection",ImportRoomClub)));
        roomQueue.ItemTemplate=new FuncDataTemplate<CollabRoomEntry>((e,_)=>new TextBlock{Text=e==null?"":$"{e.Artist} – {e.Title} · gewählt von {e.AddedBy}"});panel.Children.Add(roomQueue);
        panel.Children.Add(new TextBlock{Text="Freigegebene Quellen der Teilnehmer erscheinen automatisch im Freunde-Browser und im Web. Nur ausgewählte Musikordner werden zusätzlich geteilt; beim Verlassen enden die Session-Freigaben. Der freigebende PC muss online und erreichbar bleiben. Eigene Notizen und Aktivitäten findest du im separaten Community-Fenster.",TextWrapping=Avalonia.Media.TextWrapping.Wrap});
        roomTimer.Tick+=async(_,_)=>{if(roomPeer!=null&&!roomBusy)await PollRoom();};
        return new ScrollViewer{Content=panel};
    }
    private async Task JoinRoom()
    {
        if(peer==null)throw new ArgumentException("Zuerst Freigabe im Freunde-Browser auswählen.");
        if(roomPeer?.Id!=peer.Id){LeaveRoom();roomPeer=peer;roomLifetime=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);}
        if(prepareSharing!=null){var root=await store.LocalSessionRootAsync(peer,Token);await store.PublishLocalSessionSourcesAsync(root,await prepareSharing(Token),ct:Token);}
        StopAudio();roomFollowing=true;roomTimer.Start();await PollRoom();
    }
    private void LeaveRoom()
    {
        var departed=roomPeer;if(departed!=null)_=RevokeDeparted();
        async Task RevokeDeparted(){try{await store.RemoveLocalSessionSourcesAsync(await store.LocalSessionRootAsync(departed!));}catch(Exception){}}
        roomTimer.Stop();roomFollowing=false;roomPeer=null;roomLifetime?.Cancel();roomAudio?.Stop();roomAudio?.Dispose();roomAudio=null;roomStream?.Dispose();roomStream=null;roomLifetime?.Dispose();roomLifetime=null;playingEntry=null;roomState=null;
    }
    private async Task PollRoom()
    {
        if(roomBusy||roomPeer==null||roomLifetime==null)return;roomBusy=true;
        var selected=roomPeer;var ct=roomLifetime.Token;var watch=Stopwatch.StartNew();
        try
        {
            var state=await client.RoomAsync(selected,ct);if(roomPeer?.Id!=selected.Id)return;
            var allPeers=(await store.ReadAsync(ct)).Connections.Concat(store.AvailableSessionPeers).DistinctBy(p=>p.Id).ToArray();
            if(!(connections.ItemsSource?.Cast<CollabConnection>().Select(p=>p.Id)??[]).SequenceEqual(allPeers.Select(p=>p.Id))){suppress=true;connections.ItemsSource=allPeers;connections.SelectedItem=allPeers.FirstOrDefault(p=>p.Id==peer?.Id);suppress=false;}

            try{await client.UpdatePresenceAsync(selected,roomFollowing&&roomAudio?.State==PlaybackState.Playing,ct);}catch(IOException){}
            var previousState=roomState;var sampleStamp=Stopwatch.GetTimestamp();var sampleElapsed=lastRoomSampleStamp==0?0:Stopwatch.GetElapsedTime(lastRoomSampleStamp,sampleStamp).TotalMilliseconds;
            var explicitSeek=previousState!=null&&previousState.Track?.Id==state.Track?.Id&&Math.Abs(state.PositionMs-(previousState.PositionMs+(previousState.Playing?sampleElapsed:0)))>2500;
            lastRoomSampleStamp=sampleStamp;roomState=state;var previous=(roomQueue.SelectedItem as CollabRoomEntry)?.Id;roomQueue.ItemsSource=state.Queue;roomQueue.SelectedItem=state.Queue.FirstOrDefault(e=>e.Id==previous);
            roomPosition.Maximum=Math.Max(1,state.Track?.DurationMs??1);
            var expected=Math.Min(roomPosition.Maximum,Math.Max(0,state.PositionMs+(state.Playing?watch.Elapsed.TotalMilliseconds/2:0)));
            if(!roomPosition.IsPointerOver)roomPosition.Value=expected;
            roomStatus.Text=$"{state.Track?.Artist} – {state.Track?.Title} · {TimeSpan.FromMilliseconds(expected):mm\\:ss} · {(state.Playing?"Spielt":"Pausiert")} · letzte Steuerung: {state.ChangedBy} · {(roomFollowing?"Du folgst dem Raum":"Nur für dich pausiert")}";
            if(!roomFollowing)return;
            var entry=state.Index>=0&&state.Index<state.Queue.Length?state.Queue[state.Index].Id:(Guid?)null;
            if(entry==null||state.Track==null){StopRoomAudio();return;}
            if(playingEntry!=entry)
            {
                StopRoomAudio();var stream=await CollabRangeStream.OpenAsync(client,selected,state.Track.Id,(int)(roomQuality.SelectedItem??160),ct);
                if(ct.IsCancellationRequested||roomPeer?.Id!=selected.Id){stream.Dispose();return;}
                pauseLibrary();roomStream=stream;roomAudio=new LibVlcAudioPlayer();roomAudio.LoadStream(stream);roomAudio.Volume=0;roomNeedsInitialPosition=true;roomAudio.Play();playingEntry=entry;
                lastSeek=Stopwatch.GetTimestamp();
                // VLC learns the MP3 duration asynchronously; the next poll performs the position correction.
            }
            if(roomAudio!=null)
            {
                if(roomNeedsInitialPosition&&roomAudio.Duration.TotalMilliseconds>0)
                {roomAudio.Seek(TimeSpan.FromMilliseconds(expected));roomAudio.Volume=(float)(roomVolume.Value/100);roomNeedsInitialPosition=false;lastSeek=Stopwatch.GetTimestamp();}
                if(roomAudio.Duration.TotalMilliseconds>0&&(explicitSeek||Stopwatch.GetElapsedTime(lastSeek).TotalSeconds>30)&&Math.Abs(roomAudio.Position.TotalMilliseconds-expected)>(explicitSeek?1200:8000))
                {roomAudio.Seek(TimeSpan.FromMilliseconds(expected));lastSeek=Stopwatch.GetTimestamp();}
                if(state.Playing&&roomAudio.State==PlaybackState.Paused)roomAudio.Play();
                else if(!state.Playing&&roomAudio.State==PlaybackState.Playing)roomAudio.Pause();
            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        catch(Exception ex)
        {if(roomPeer?.Id==selected.Id){StopRoomAudio();roomStatus.Text="Hörraum unterbrochen; erneuter Versuch erfolgt automatisch. "+ex.Message;}}
        finally{roomBusy=false;}
    }
    private void StopRoomAudio(){roomAudio?.Stop();roomAudio?.Dispose();roomAudio=null;roomStream?.Dispose();roomStream=null;playingEntry=null;}
    private async Task SendRoomCommand(string action,long? track=null,double? position=null,Guid? entry=null)
    {
        if(peer==null)throw new ArgumentException("Freigabe auswählen.");
        if(peer.SessionSourceId is {} source&&roomPeer!=null&&action is "play" or "enqueue")
        {if(track==null||roomState==null)throw new ArgumentException("Track im Browser auswählen.");roomState=await client.SessionQueueAsync(roomPeer,new(source,track.Value,action,roomState.Revision,Guid.NewGuid(),nodeId,search.Text),Token);await PollRoom();return;}
        if(roomPeer?.Id!=peer.Id)await JoinRoom();
        if(roomState==null)throw new InvalidOperationException("Hörraum noch nicht erreichbar.");
        if(action is "play" or "enqueue"&&track==null)throw new ArgumentException("Track im Browser auswählen.");
        await client.RoomCommandAsync(peer,new(action,roomState.Revision,Guid.NewGuid(),track,entry,position),Token);await PollRoom();
    }
    private async Task ImportRoomTrack()
    {
        if(peer==null||catalog==null||roomState?.Track is not {} track)return;
        if(localDestinations.SelectedItem is not LocalChoice destination)throw new ArgumentException("Lokale Zielplaylist im Freunde-Tab auswählen.");
        var directory=await DownloadDirectory();if(directory==null)return;var chosen=await SelectImportTags(track);
        var local=await client.ImportTrackAsync(peer,catalog,chosen,directory,Token,true);await playlists.AddTracksAsync(destination.Id,[local.Id],Token);await ShareCollectionActivity(track,destination.Name);await changed();status.Text="Raum-Track mit gewählter Tag-Ansicht übernommen.";
    }
    private async Task ImportRoomClub()
    {
        if(peer==null||catalog==null||roomState?.Track is not {} track)return;var directory=await DownloadDirectory();if(directory==null)return;
        var chosen=await SelectImportTags(track);var local=await client.ImportTrackAsync(peer,catalog,chosen with{Club=true},directory,Token,true);await store.QueryFlagAsync(local.Id,"club",true,Token);await ShareCollectionActivity(track,"Club Collection");await changed();
    }
    private async Task ToggleRoomTag(string flag)
    {
        if(roomPeer==null||roomState?.Track is not {} track)return;var roomCatalog=roomPeer.Cached??await client.CatalogAsync(roomPeer,Token);var state=await store.ReadAsync(Token);
        var tags=state.PersonalTags.GetValueOrDefault(Collaboration.TrackIdentity(roomCatalog.HostId,track.Id))??new();var property=typeof(CollabPersonalTags).GetProperties().FirstOrDefault(p=>string.Equals(p.Name,flag,StringComparison.OrdinalIgnoreCase))??throw new ArgumentException("Unbekannter Tag.");
        var source=typeof(CollabTrack).GetProperty(property.Name)!;var value=!(property.GetValue(tags) as bool? ??(bool)source.GetValue(track)!);
        var values=System.Text.Json.JsonSerializer.SerializeToNode(tags)!.AsObject();var jsonName=property.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonPropertyNameAttribute),false).Cast<System.Text.Json.Serialization.JsonPropertyNameAttribute>().FirstOrDefault()?.Name??property.Name;values[jsonName]=value;tags=values.Deserialize<CollabPersonalTags>()!;
        await client.PublishReviewAsync(roomPeer,track.Id,tags,Token);await client.SavePersonalAsync(roomCatalog.HostId,track,tags,Token,roomPeer);
        await changed();status.Text="Eigene Markierung gespeichert und als Session-Review veröffentlicht.";
    }
}
