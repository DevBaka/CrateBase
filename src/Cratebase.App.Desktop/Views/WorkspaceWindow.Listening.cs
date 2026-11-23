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
        if(_settings.ShufflePlayback){_soloPlaybackPool??=await AutoShufflePool.BuildAsync(_query,_soloPlaybackQuery,new ShufflePreferences(),ct);while(_soloPlaybackPool.Take() is {} id){var candidate=await _tracks.GetByIdAsync(id,ct);if(candidate!=null)return candidate;}return null;}
        return (await _query.QueryAsync(_soloPlaybackQuery with{Offset=_soloPlaybackOffset++,Limit=1},ct)).FirstOrDefault();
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
    private async Task StartLibraryPlaybackAsync(Track track,IReadOnlyList<Track> queue,LibraryTarget target)
    {
        if(_player.FollowingRoom&&_server!=null)
        {
            var pane=_panes.FirstOrDefault(p=>p.Source==target)??_panes[_active];
            var roots=await _roots.GetAllAsync();var first=queue.ToList().FindIndex(t=>t.Id==track.Id);
            var candidates=first>=0?queue.Skip(first):new[]{track};var skipped=0;
            foreach(var candidate in candidates)
            {
                try
                {
                    var root=roots.FirstOrDefault(r=>r.Id==candidate.LibraryRootId)??throw new DirectoryNotFoundException("Bibliotheksordner nicht erreichbar.");
                    await Task.Run(()=>{using var stream=new FileStream(Path.Combine(root.Path,candidate.RelativePath),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);});
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
                {
                    await _tracks.SetFileAvailabilityAsync(candidate.Id,false);candidate.MissingSinceUtc??=DateTime.UtcNow;skipped++;continue;
                }
                await _tracks.SetFileAvailabilityAsync(candidate.Id,true);candidate.MissingSinceUtc=null;
                await _server.PlayListeningSourceAsync(candidate.Id,new(target,pane.Search,pane.Sort,pane.Descending,Filters:pane.Options.Filters,SearchField:pane.SearchField));
                if(skipped>0)Status($"{skipped} Datei(en) nicht erreichbar · markiert und übersprungen.");return;
            }
            Status("Keine erreichbare Datei ab dieser Auswahl. Fehlende Dateien wurden markiert; der Hörraum läuft unverändert weiter.");return;
        }
        if(_listeningTarget!=target){_listeningTarget=target;_listeningSource=target.Name;_desktopListeningSession=(await ListeningHistory.CreateAsync(target.Name,target.Name)).Id;}
        _soloPlaybackQuery=new(target,_panes[_active].Search,_panes[_active].Sort,_panes[_active].Descending,Filters:_panes[_active].Options.Filters.ToArray(),SearchField:_panes[_active].SearchField);_soloPlaybackOffset=queue.Count;_soloPlaybackPool=null;
        _player.ShuffleEnabled=_settings.ShufflePlayback;await _player.PlayAsync(track,queue);_player.SetContinuation(ContinueSoloAsync);
    }
    private async Task AutoShuffleDialogAsync()
    {
        var target=_panes[_active].Source;var dialog=Dialog("Auto-Shuffle · "+target.Name,650,420);var panel=new StackPanel{Margin=new Thickness(16),Spacing=10};
        panel.Children.Add(new TextBlock{Text="Quelle: "+target.Name+" · Ordner und Playlist-Gruppen einschließlich Unterordnern",TextWrapping=Avalonia.Media.TextWrapping.Wrap});
        var include=new TextBox{PlaceholderText="Gewünscht: z. B. Techno, melodisch (mindestens ein Begriff)"};var exclude=new TextBox{PlaceholderText="Nicht gewünscht: z. B. Hardcore, Schlager"};var club=new CheckBox{Content="Nur Club-tauglich"};var trash=new CheckBox{Content="Trash ausschließen",IsChecked=true};panel.Children.Add(include);panel.Children.Add(exclude);panel.Children.Add(club);panel.Children.Add(trash);
        panel.Children.Add(new TextBlock{Text="Begriffe mit Komma trennen. Suche in Titel, Artist, Genre, Subgenre, Kommentaren und Pfad. Regelbasierte Auswahl, keine KI-Deutung. Keine Wiederholung innerhalb dieses Durchlaufs.",TextWrapping=Avalonia.Media.TextWrapping.Wrap});
        var status=new TextBlock{TextWrapping=Avalonia.Media.TextWrapping.Wrap};panel.Children.Add(status);using var lifetime=new CancellationTokenSource();dialog.Closed+=(_,_)=>lifetime.Cancel();var start=new Button{Content="Shuffle starten"};panel.Children.Add(start);var stop=new Button{Content="Auto-Shuffle beenden · aktueller Song läuft weiter"};stop.Click+=(_,_)=>{_player.StopAutoShuffle();dialog.Close();};panel.Children.Add(stop);
        start.Click+=async(_,_)=>{start.IsEnabled=false;try{var prefs=new ShufflePreferences(include.Text??"",exclude.Text??"",club.IsChecked==true,trash.IsChecked==true);var sourceQuery=new TrackQuery(target);var pool=await AutoShufflePool.BuildAsync(_query,sourceQuery,prefs,lifetime.Token,new Progress<int>(n=>status.Text=$"{n:N0} Tracks geprüft …"));var roots=(await _roots.GetAllAsync(lifetime.Token)).ToDictionary(r=>r.Id);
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
