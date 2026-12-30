using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Cratebase.Core.Models;
using Cratebase.Core.Services;
namespace Cratebase.App.Desktop.Views;
public sealed partial class WorkspaceWindow
{
    private TrackQuery? _soloPlaybackQuery;private int _soloPlaybackOffset;private AutoShufflePool? _soloPlaybackPool;
    private async Task<Track?> ContinueSoloAsync(CancellationToken ct)
    {
        if(_soloPlaybackQuery==null)return null;
        if(_settings.ShufflePlayback){_soloPlaybackPool??=await AutoShufflePool.BuildAsync(_query,_soloPlaybackQuery,new ShufflePreferences(ExcludeAcapellaInstrumental:_settings.ExcludeAcapellaInstrumental),ct);while(_soloPlaybackPool.Take() is {} id){var candidate=await _tracks.GetByIdAsync(id,ct);if(candidate!=null)return candidate;}return null;}
        while(true){var candidate=(await _query.QueryAsync(_soloPlaybackQuery with{Offset=_soloPlaybackOffset++,Limit=1},ct)).FirstOrDefault();if(candidate==null)return null;if(!_settings.ExcludeAcapellaInstrumental||!ShufflePreferences.IsIsolatedPart(candidate))return candidate;}
    }
    private Guid? _desktopListeningSession;private string _listeningSource="Desktop";private LibraryTarget? _listeningTarget;
    private ListeningSessionStore ListeningHistory=>new(_state,_playlists,_tracks);
    private Task _listeningWrite=Task.CompletedTask;
    private void OnListeningTrackStarted(Track track)
    {
        var previous=_listeningWrite;var session=_desktopListeningSession;var source=_listeningSource;
        _listeningWrite=WriteAsync();
        async Task WriteAsync(){await previous;await Safe(async()=>{if(session==null){session=_desktopListeningSession;if(session==null){var created=await ListeningHistory.CreateAsync("Desktop-Session",source);_desktopListeningSession=session=created.Id;}}await ListeningHistory.AppendAsync(session.Value,Guid.NewGuid(),track);});}
    }
    private CancellationTokenSource? _libraryPlayRequest;
    private Task StartLibraryPlaybackAsync(Track track,IReadOnlyList<Track> queue,LibraryTarget target)=>StartLibraryPlaybackWithQueryAsync(track,queue,target,null);
    private async Task StartLibraryPlaybackWithQueryAsync(Track track,IReadOnlyList<Track> queue,LibraryTarget target,TrackQuery? requestedQuery)
    {
        StopRemoteBrowserAudio();
        _libraryPlayRequest?.Cancel();using var request=new CancellationTokenSource();_libraryPlayRequest=request;
        try{await StartSelectedLibraryTrackAsync(track,queue,target,request.Token,requestedQuery);}
        catch(OperationCanceledException) when(request.IsCancellationRequested){}
        finally{if(ReferenceEquals(_libraryPlayRequest,request))_libraryPlayRequest=null;}
    }
    private async Task StartSelectedLibraryTrackAsync(Track track,IReadOnlyList<Track> queue,LibraryTarget target,CancellationToken ct,TrackQuery? requestedQuery=null)
    {
        var pane=_panes[_active].Source==target?_panes[_active]:_panes.FirstOrDefault(p=>p.Source==target)??_panes[_active];
        var source=requestedQuery??new TrackQuery(target,pane.Search,pane.Sort,pane.Descending,Filters:pane.Options.Filters.ToArray(),SearchField:pane.SearchField);
        // Explicit selection never falls through to an unrelated row. Automatic
        // continuation and DJ candidate rejection have their own skip behavior.
        var roots=await _roots.GetAllAsync(ct);string? selectedPath=null;string? recovery=null;long? resolvedFromId=null;
        try
        {
            var root=roots.FirstOrDefault(r=>r.Id==track.LibraryRootId)??throw new DirectoryNotFoundException("Bibliotheksordner nicht erreichbar.");
            selectedPath=Cratebase.Server.LibraryServer.ContainedPath(root.Path,track.RelativePath);
            await Task.Run(()=>{using var stream=new FileStream(selectedPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);},ct).WaitAsync(ct);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            ct.ThrowIfCancellationRequested();await _tracks.SetFileAvailabilityAsync(track.Id,false,ct);track.MissingSinceUtc??=DateTime.UtcNow;
            var original=track;
            var result=await new Cratebase.App.Desktop.Services.MissingTrackVersionResolver(_query,_roots).FindAsync(track,source,ct,true);
            ct.ThrowIfCancellationRequested();
            if(result.Track==null){Status($"„{track.DisplayTitle}“ nicht gestartet: Datei nicht erreichbar ({selectedPath??track.RelativePath}). Bisherige Wiedergabe läuft unverändert weiter. · "+result.Message);return;}
            resolvedFromId=original.Id;track=result.Track;queue=queue.Select(t=>t.Id==original.Id?track:t).ToArray();
            recovery=$"„{track.DisplayTitle}“ wiedergefunden · "+result.Message+" · Alter Collection-Pfad bleibt zur Bereinigung markiert.";
        }
        ct.ThrowIfCancellationRequested();await _tracks.SetFileAvailabilityAsync(track.Id,true,ct);track.MissingSinceUtc=null;
        var automix=await DesktopAutomixPreference.ReadAsync(_state);ct.ThrowIfCancellationRequested();
        if((_player.FollowingRoom||automix.Enabled&&automix.Root.HasValue)&&_server!=null)
        {
            if(automix.Enabled&&automix.Root is {} mixRoot)
            {
                var mode=automix.Mode;
                if(_player.FollowingRoom&&_server.Collaboration?.DesktopRoomRoot==mixRoot){var room=await _server.ReadListeningRoomAsync(mixRoot,ct:ct);if(room.PlaybackMode is "order" or "shuffle" or "dj")mode=room.PlaybackMode;}
                await _server.StartLiveSourceAsync(mixRoot,track.Id,source,automix.Style,ct,mode,resolvedFromId);
            }
            else await _server.PlayListeningSourceAsync(track.Id,source,ct,resolvedFromId);
            if(recovery!=null)Status(recovery);return;
        }
        if(_listeningTarget!=target){_listeningTarget=target;_listeningSource=target.Name;_desktopListeningSession=(await ListeningHistory.CreateAsync(target.Name,target.Name,ct:ct)).Id;}
        ct.ThrowIfCancellationRequested();_soloPlaybackQuery=source;_soloPlaybackOffset=(requestedQuery?.Offset??0)+queue.Count;_soloPlaybackPool=null;
        _player.ShuffleEnabled=_settings.ShufflePlayback;await _player.PlayAsync(track,_settings.ExcludeAcapellaInstrumental?queue.Where(t=>t.Id==track.Id||!ShufflePreferences.IsIsolatedPart(t)).ToArray():queue);_player.SetContinuation(ContinueSoloAsync);if(recovery!=null)Status(recovery);
    }
    private async Task AutoShuffleDialogAsync()
    {
        var target=_panes[_active].Source;var dialog=Dialog("Auto-Shuffle · "+target.Name,650,460);var panel=new StackPanel{Margin=new Thickness(16),Spacing=10};
        panel.Children.Add(new TextBlock{Text="Quelle: "+target.Name+" · Ordner und Playlist-Gruppen einschließlich Unterordnern",TextWrapping=Avalonia.Media.TextWrapping.Wrap});
        var include=new TextBox{PlaceholderText="Gewünscht: z. B. Techno, melodisch (mindestens ein Begriff)"};var exclude=new TextBox{PlaceholderText="Nicht gewünscht: z. B. Hardcore, Schlager"};var club=new CheckBox{Content="Nur Club-tauglich"};var trash=new CheckBox{Content="Trash ausschließen",IsChecked=true};panel.Children.Add(include);panel.Children.Add(exclude);panel.Children.Add(club);panel.Children.Add(trash);var parts=new CheckBox{Content="Acapella & Instrumental ausschließen",IsChecked=true};panel.Children.Add(parts);
        panel.Children.Add(new TextBlock{Text="Begriffe mit Komma trennen. Suche in Titel, Artist, Genre, Subgenre, Kommentaren und Pfad. Regelbasierte Auswahl, keine KI-Deutung. Keine Wiederholung innerhalb dieses Durchlaufs.",TextWrapping=Avalonia.Media.TextWrapping.Wrap});
        var status=new TextBlock{TextWrapping=Avalonia.Media.TextWrapping.Wrap};panel.Children.Add(status);using var lifetime=new CancellationTokenSource();dialog.Closed+=(_,_)=>lifetime.Cancel();var start=new Button{Content="Shuffle starten"};panel.Children.Add(start);var stop=new Button{Content="Auto-Shuffle beenden · aktueller Song läuft weiter"};stop.Click+=(_,_)=>{_player.StopAutoShuffle();dialog.Close();};panel.Children.Add(stop);
        start.Click+=async(_,_)=>{start.IsEnabled=false;try{var prefs=new ShufflePreferences(include.Text??"",exclude.Text??"",club.IsChecked==true,trash.IsChecked==true,parts.IsChecked==true);var sourceQuery=new TrackQuery(target);var pool=await AutoShufflePool.BuildAsync(_query,sourceQuery,prefs,lifetime.Token,new Progress<int>(n=>status.Text=$"{n:N0} Tracks geprüft …"));var roots=(await _roots.GetAllAsync(lifetime.Token)).ToDictionary(r=>r.Id);
            async Task<Track?> Next(CancellationToken ct){while(pool.Take() is {} id){ct.ThrowIfCancellationRequested();var track=await _tracks.GetByIdAsync(id,ct);if(track==null||!prefs.Matches(track)||!await _query.ContainsAsync(target,id,ct))continue;if(!roots.TryGetValue(track.LibraryRootId,out var root)||!File.Exists(Cratebase.Server.LibraryServer.ContainedPath(root.Path,track.RelativePath))){await _tracks.SetFileAvailabilityAsync(id,false,ct);continue;}return track;}return null;}
            var first=await Next(lifetime.Token)??throw new InvalidOperationException("Keine passenden erreichbaren Songs in dieser Quelle.");_listeningTarget=target;_listeningSource=target.Name;_desktopListeningSession=(await ListeningHistory.CreateAsync("Shuffle · "+target.Name,target.Name,ct:lifetime.Token)).Id;await _player.StartAutoShuffleAsync(first,Next);Status($"Auto-Shuffle · {target.Name} · noch {pool.Remaining:N0} Tracks · Hörhistorie wird gespeichert.");dialog.Close();
        }catch(OperationCanceledException){}catch(Exception ex){status.Text=ex.Message;start.IsEnabled=true;}};dialog.Content=panel;await dialog.ShowDialog(this);
    }
    private async Task ListeningHistoryDialogAsync()
    {
        var dialog=Dialog("Hörhistorie · Sessions",900,650);var panel=new DockPanel{Margin=new Thickness(14)};var top=new StackPanel{Spacing=8};DockPanel.SetDock(top,Dock.Top);panel.Children.Add(top);
        var sessions=new ComboBox{ItemsSource=(await ListeningHistory.ListAsync()).OrderByDescending(s=>s.StartedUtc).ToArray(),ItemTemplate=new Avalonia.Controls.Templates.FuncDataTemplate<ListeningSession>((s,_)=>new TextBlock{Text=s==null?"":$"{s.StartedUtc.ToLocalTime():g} · {s.Name} · {s.Count} Starts"})};top.Children.Add(sessions);
        var save=Button("Ausgewählte Session als Playlist speichern",async()=>{if(sessions.SelectedItem is not ListeningSession session)return;await ListeningHistory.SavePlaylistAsync(session.Id);await ReloadBrowsers();Status("Session unter Cratebase Sessions gespeichert · beim nächsten NML-Export für Traktor verfügbar.");});top.Children.Add(save);
        var grid=new DataGrid{AutoGenerateColumns=false,IsReadOnly=true,CanUserResizeColumns=true};foreach(var column in new[]{("Start (UTC)","StartedUtc",160d),("Artist","Artist",220d),("Titel","Title",400d)})grid.Columns.Add(new DataGridTextColumn{Header=column.Item1,Binding=new Binding(column.Item2),Width=new DataGridLength(column.Item3)});panel.Children.Add(grid);sessions.SelectionChanged+=async(_,_)=>{if(sessions.SelectedItem is ListeningSession session)grid.ItemsSource=(await ListeningHistory.ReadAsync(session.Id))?.Entries;};sessions.SelectedIndex=0;dialog.Content=panel;await dialog.ShowDialog(this);
    }
}
