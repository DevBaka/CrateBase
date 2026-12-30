using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Threading;
using Cratebase.Core.Models;
using Cratebase.Server;

namespace Cratebase.App.Desktop.Views;

public sealed partial class WorkspaceWindow
{
    private readonly Grid[] _paneHosts=new Grid[2];
    private readonly Control[] _localPaneContents=new Control[2];
    private readonly RemoteLibraryPane?[] _remotePanes=new RemoteLibraryPane?[2];
    private readonly DispatcherTimer _peerBrowserTimer=new(){Interval=TimeSpan.FromSeconds(15)};
    private bool _peerBrowserBusy;

    private async Task RefreshRemoteBrowsers()
    {
        if(_closing||_server?.Collaboration is not {} store)return;
        var state=await store.ReadAsync();
        var peers=state.Connections.AsEnumerable().Reverse().Concat(store.AvailableSessionPeers).DistinctBy(p=>p.Id).Where(p=>p.Cached!=null).ToArray();
        Update(_playlistEntries,false);Update(_folderEntries,true);
        foreach(var pane in _remotePanes)
            if(pane!=null&&!peers.Any(p=>p.Id==pane.PeerId))pane.Disconnect();
        void Update(System.Collections.ObjectModel.ObservableCollection<BrowserEntry> entries,bool folders)
        {
            var old=entries.Where(e=>e.RemotePeer!=null).ToArray();
            var desired=peers.Where(p=>(p.Cached!.SourceKind=="folder")==folders)
                .OrderByDescending(p=>p.Cached!.Rights.Stream).ThenByDescending(p=>p.Cached!.Rights.Download)
                .DistinctBy(p=>(p.Cached!.HostId,p.Cached.RootId)).OrderBy(p=>p.Name).ThenBy(p=>p.Cached!.Name).ToArray();
            var signature=string.Join("|",desired.Select(Signature));
            var previous=string.Join("|",old.Select(e=>Signature(e.RemotePeer!)));
            static string Signature(CollabConnection p)=>$"{p.Id}:{p.Name}:{p.Cached!.Name}:{p.Cached.Revision}:{p.Cached.SourceKind}:{p.Cached.Rights}:{p.Cached.OwnerName}:{p.Cached.SourcePathLabel}";
            if(signature==previous)return;
            static IEnumerable<BrowserEntry> Walk(BrowserEntry e)=>new[]{e}.Concat(e.Children.SelectMany(Walk));
            var expanded=old.SelectMany(Walk).ToDictionary(e=>(e.RemotePeer!.Cached!.HostId,e.RemotePeer.Cached.RootId,e.RemoteNode),e=>e.Expanded);
            foreach(var entry in old)entries.Remove(entry);
            foreach(var peer in desired)
            {
                var root=BuildRemoteBrowserRoot(peer);foreach(var entry in Walk(root))if(expanded.TryGetValue((peer.Cached!.HostId,peer.Cached.RootId,entry.RemoteNode),out var value))entry.Expanded=value;entries.Add(root);
            }
        }
    }
    private static BrowserEntry RemoteEntry(CollabConnection peer,long id,string name,bool folder)=>
        new(new(folder?LibraryTargetKind.PlaylistFolder:LibraryTargetKind.Playlist,name))
        {RemotePeer=peer,RemoteNode=id,Loaded=true};
    public static BrowserEntry BuildRemoteBrowserRoot(CollabConnection peer)
    {
        var catalog=peer.Cached??throw new ArgumentException("Freigabekatalog fehlt.");
        var owner=string.IsNullOrWhiteSpace(catalog.OwnerName)?peer.Name:catalog.OwnerName;
        var root=RemoteEntry(peer,catalog.RootId,(catalog.SourceKind=="folder"&&!string.IsNullOrWhiteSpace(catalog.SourcePathLabel)?catalog.SourcePathLabel:catalog.Name)+" · Remote "+owner,true);
        root.Expanded=true;
        var sourceNodes=catalog.Nodes.DistinctBy(n=>n.Id).ToDictionary(n=>n.Id);
        var nodes=catalog.Nodes.Where(n=>n.Id!=catalog.RootId).DistinctBy(n=>n.Id)
            .ToDictionary(n=>n.Id,n=>RemoteEntry(peer,n.Id,n.Name,n.Folder));
        foreach(var n in catalog.Nodes.Where(n=>n.Id!=catalog.RootId).DistinctBy(n=>n.Id))
        {
            var ancestor=n;var seen=new HashSet<long>();
            while(ancestor.ParentId is {} parent&&parent!=catalog.RootId)
            {
                if(!seen.Add(parent)||seen.Count>256)throw new IOException("Ungültige Freigabe-Hierarchie.");
                ancestor=sourceNodes.GetValueOrDefault(parent)??throw new IOException("Freigabe-Ordner fehlt.");
            }
            if(n.ParentId is {} id&&nodes.TryGetValue(id,out var group))group.Children.Add(nodes[n.Id]);else root.Children.Add(nodes[n.Id]);
        }
        return root;
    }

    private void StartPeerBrowserRefresh()
    {
        _player.PropertyChanged+=(_,e)=>
        {
            if(e.PropertyName==nameof(_player.PlaybackStatus)&&_player.PlaybackStatus==Cratebase.Core.Abstractions.PlaybackState.Playing)foreach(var pane in _remotePanes.Where(p=>p?.UsesWorkspacePlayer!=true))pane?.StopAudio();
            if(e.PropertyName==nameof(_player.Volume))foreach(var pane in _remotePanes)pane?.SetVolume(_player.Volume/100);
        };
        _peerBrowserTimer.Tick+=async(_,_)=>
        {
            if(_peerBrowserBusy||_closing)return;_peerBrowserBusy=true;
            try{await RefreshRemoteBrowsers();}catch(Exception ex){Status("Freigaben: "+ex.Message);}finally{_peerBrowserBusy=false;}
        };
        _peerBrowserTimer.Start();
    }
    private async Task OpenRemoteBrowser(BrowserEntry entry,int index)
    {
        if(_server?.Collaboration is not {} store||entry.RemotePeer is not {} peer)return;
        Activate(index);Interlocked.Increment(ref _paneOpenEpoch[index]);
        _tables[index].SelectedItems.Clear();
        if(_remotePanes[index] is {} previous){previous.Dispose();_paneHosts[index].Children.Remove(previous);}
        var pane=new RemoteLibraryPane(new(store,_tracks,_roots,_playlists),peer,entry.RemoteNode,
            async()=>
            {
                for(var i=0;i<_remotePanes.Length;i++)if(i!=index)_remotePanes[i]?.StopAudio();
                // A personal preview must never pause the room for everybody.
                if(_player.FollowingRoom&&_server!=null){await _server.ReleaseAudioDeviceAsync("desktop");_player.FollowRoom(null,null,0,false,null);await _state.WriteAsync("listening-shared-v1","false");}
                else _player.PauseCommand.Execute(null);
            },()=>_player.Volume/100,store,RefreshPlayerFlags,
            async(track,offset,filter,forceSolo,ct)=>
            {
                for(var i=0;i<_remotePanes.Length;i++)if(i!=index)_remotePanes[i]?.StopAudio();
                if(!forceSolo&&(_player.FollowingRoom||store.DesktopRoomRoot.HasValue||await _state.ReadAsync("listening-shared-v1")=="true"))
                {
                    Status("Remote-Song wird im gemeinsamen Raum vorbereitet …");
                    await _server.PlayRemoteSourceAsync(peer,track.Id,entry.RemoteNode,filter,offset,ct);
                    Status("Remote-Song im gemeinsamen Raum gestartet: "+track.Title);return;
                }
                Status("Remote-Audio wird geladen …");
                var local=await store.PreparePeerAudioAsync(peer,track,ct);ct.ThrowIfCancellationRequested();
                if(_player.FollowingRoom||store.DesktopRoomRoot.HasValue){await _server.ReleaseAudioDeviceAsync("desktop",ct);_player.FollowRoom(null,null,0,false,null);}
                await _state.WriteAsync("listening-shared-v1","false",ct);
                _player.StopAutoShuffle();await _player.PlayAsync(local,[local]);
                ct.ThrowIfCancellationRequested();
                Status("Solo · "+track.Artist+" – "+track.Title);
            },()=>_player.PlaybackStatus==Cratebase.Core.Abstractions.PlaybackState.Playing,()=>_player.VisualPositionMs,()=>_player.ToggleCommand.Execute(null),()=>_player.StopCommand.Execute(null),Status);
        _remotePanes[index]=pane;_localPaneContents[index].IsVisible=false;_paneHosts[index].Children.Add(pane);
        await pane.RefreshAsync();
    }
    private void ShowLocalBrowser(int index)
    {
        if(_remotePanes[index] is {} pane){pane.Dispose();_paneHosts[index].Children.Remove(pane);_remotePanes[index]=null;}
        _localPaneContents[index].IsVisible=true;
    }
    private void StopRemoteBrowserAudio(){foreach(var pane in _remotePanes)pane?.StopAudio();}
    private void DisposeRemoteBrowsers(){_peerBrowserTimer.Stop();foreach(var pane in _remotePanes)pane?.Dispose();}
}

// Remote IDs never enter the editable local TrackPane or its tag/delete commands.
public sealed partial class RemoteLibraryPane : Grid,IDisposable
{
    private readonly CollaborationClient client;
    private CollabConnection peer;
    private readonly long node;
    private readonly Func<Task> beforePlay;
    private readonly Func<double> volume;
    private readonly Collaboration? taggingStore;private readonly Action tagContextChanged;
    private readonly CancellationTokenSource lifetime=new();
    private CancellationTokenSource? loading;
    private readonly System.Collections.ObjectModel.ObservableCollection<CollabTrack> rows=new();
    private readonly TextBox search=new(){PlaceholderText="Freigabe durchsuchen …",MinWidth=160};
    private readonly TextBlock status=new(){TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    private readonly DataGrid table=new(){AutoGenerateColumns=false,IsReadOnly=true,SelectionMode=DataGridSelectionMode.Single};
    private Cratebase.Audio.LibVlcAudioPlayer? audio;
    private CollabRangeStream? stream;
    private CancellationTokenSource? playing;
    private long playSerial;
    private readonly Func<CollabTrack,int,string?,bool,CancellationToken,Task>? playOnWorkspace;
    private readonly Func<bool>? workspacePlaying;private readonly Func<double>? workspacePosition;private readonly Action? workspaceToggle,workspaceStop;private readonly Action<string>? reportError;
    public bool UsesWorkspacePlayer=>playOnWorkspace!=null&&taggingSource!=null;
    private int total;
    public Guid PeerId=>peer.Id;
    public long NodeId=>node;
    public RemoteLibraryPane(CollaborationClient client,CollabConnection peer,long node,Func<Task> beforePlay,Func<double> volume,Collaboration? taggingStore=null,Action? tagContextChanged=null,
        Func<CollabTrack,int,string?,bool,CancellationToken,Task>? playOnWorkspace=null,Func<bool>? workspacePlaying=null,Func<double>? workspacePosition=null,Action? workspaceToggle=null,Action? workspaceStop=null,Action<string>? reportError=null)
    {
        this.client=client;this.peer=peer;this.node=node;this.beforePlay=beforePlay;this.volume=volume;this.taggingStore=taggingStore;this.tagContextChanged=tagContextChanged??(()=>{});
        this.playOnWorkspace=playOnWorkspace;this.workspacePlaying=workspacePlaying;this.workspacePosition=workspacePosition;this.workspaceToggle=workspaceToggle;this.workspaceStop=workspaceStop;this.reportError=reportError;
        RowDefinitions=new("Auto,Auto,*,Auto");Margin=new Thickness(10);
        Children.Add(new TextBlock{Text="Freigabe · "+peer.Name+" · "+peer.Cached?.Name,FontSize=18});
        var tools=new StackPanel{Orientation=Avalonia.Layout.Orientation.Horizontal,Spacing=6,Margin=new Thickness(0,8)};
        tools.Children.Add(search);tools.Children.Add(Btn("Suchen",()=>RefreshAsync()));
        tools.Children.Add(Btn("Solo abspielen",()=>PlayAsync(true)));tools.Children.Add(Btn("Pause / Weiter",()=>{ToggleRemotePlayback();return Task.CompletedTask;}));
        tools.Children.Add(Btn("Stopp",()=>{if(UsesWorkspacePlayer)workspaceStop?.Invoke();StopAudio();return Task.CompletedTask;}));
        Grid.SetRow(tools,1);Children.Add(tools);
        foreach(var (label,path) in new[]{("Titel","Title"),("Artist","Artist"),("BPM","Bpm"),("Key","MusicalKey"),("Genre","Genre"),("Subgenre","SubGenre")})
            table.Columns.Add(new DataGridTextColumn{Header=label,Binding=new Binding(path),Width=new DataGridLength(label=="Titel"?3:label=="Artist"?2:1,DataGridLengthUnitType.Star)});
        table.ItemsSource=rows;table.DoubleTapped+=async(_,_)=>await Run(()=>PlayAsync());
        search.KeyDown+=async(_,e)=>{if(e.Key==Avalonia.Input.Key.Enter){e.Handled=true;await Run(()=>RefreshAsync());}};
        Grid.SetRow(table,2);Children.Add(table);
        var footer=new StackPanel{Spacing=5};footer.Children.Add(status);footer.Children.Add(Btn("Weitere laden",()=>RefreshAsync(true)));Grid.SetRow(footer,3);Children.Add(footer);
    }
    private Button Btn(string label,Func<Task> action){var button=new Button{Content=label};button.Click+=async(_,_)=>await Run(action);return button;}
    private async Task Run(Func<Task> action){try{await action();}catch(OperationCanceledException){}catch(Exception ex){status.Text="Remote-Wiedergabe fehlgeschlagen: "+ex.Message;reportError?.Invoke(status.Text);}}
    public async Task RefreshAsync(bool more=false)
    {
        loading?.Cancel();using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);loading=request;
        try
        {
            status.Text="Lade freigegebene Titel …";
            var catalog=await client.CatalogAsync(peer,request.Token);request.Token.ThrowIfCancellationRequested();
            more=more&&peer.Cached?.Revision==catalog.Revision;
            await client.RefreshAsync(peer,catalog,request.Token);peer=peer with{Cached=catalog};
            var offset=more?rows.Count:0;
            var page=await client.PageAsync(peer,node,offset,search.Text,request.Token,revision:catalog.Revision);
            request.Token.ThrowIfCancellationRequested();if(!more)rows.Clear();foreach(var track in page.Tracks)rows.Add(track);
            total=page.Total;status.Text=$"{rows.Count:N0} / {total:N0} Titel · Stream von {peer.Name} · Doppelklick nutzt die aktuelle Session; ‚Solo abspielen‘ nur diesen PC";
        }
        catch(OperationCanceledException){}
        catch(Exception ex){status.Text="Freigabe nicht erreichbar: "+ex.Message;}
        finally{if(ReferenceEquals(loading,request))loading=null;}
    }
    private Task PlayAsync(bool forceSolo=false)
    {
        integrationOffset=null;
        return table.SelectedItem is CollabTrack track?PlaySourceAsync(track,forceSolo):Task.CompletedTask;
    }
    private async Task PlaySourceAsync(CollabTrack track,bool forceSolo=false)
    {
        if(peer.Cached?.Rights.Stream!=true)throw new UnauthorizedAccessException("Diese Quelle ist nur zum Ansehen freigegeben.");
        StopAudio();var serial=playSerial;
        if(playOnWorkspace!=null)
        {
            using var operation=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);playing=operation;
            try
            {
                status.Text="Remote-Audio wird vorbereitet …";await PrepareTagging(track);operation.Token.ThrowIfCancellationRequested();
                await playOnWorkspace(track,integrationOffset??rows.ToList().FindIndex(t=>t.Id==track.Id),integrationSearch??search.Text,forceSolo,operation.Token);
                if(serial==playSerial)status.Text="Remote-Song geladen · "+track.Artist+" – "+track.Title;
            }
            catch{if(serial==playSerial){taggingSource=null;TaggingTrack=null;tagContextChanged();}throw;}
            finally{if(ReferenceEquals(playing,operation))playing=null;}
            return;
        }
        await beforePlay();if(serial!=playSerial)return;
        using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);playing=request;
        CollabRangeStream? input=null;
        try{input=await CollabRangeStream.OpenAsync(client,peer,track.Id,320,request.Token);request.Token.ThrowIfCancellationRequested();audio=new();audio.LoadStream(input);stream=input;audio.Volume=(float)volume();await PrepareTagging(track);audio.Play();status.Text="Solo von "+peer.Name+": "+track.Artist+" – "+track.Title;}
        catch{input?.Dispose();if(ReferenceEquals(playing,request))StopAudio();throw;}
        finally{if(ReferenceEquals(playing,request))playing=null;}
    }
    public void SetVolume(double value){if(audio!=null)audio.Volume=(float)value;}
    public bool Playing=>UsesWorkspacePlayer?workspacePlaying?.Invoke()==true:audio?.State==Cratebase.Core.Abstractions.PlaybackState.Playing;
    public void StopAudio(){playSerial++;playing?.Cancel();audio?.Stop();audio?.Dispose();audio=null;stream?.Dispose();stream=null;taggingSource=null;TaggingTrack=null;LocalCopyId=null;tagContextChanged();}
    public void Disconnect(){loading?.Cancel();StopAudio();rows.Clear();IsEnabled=false;status.Text="Freigabe wurde beendet.";}
    public void Dispose(){lifetime.Cancel();loading?.Cancel();StopAudio();client.Dispose();}
}
