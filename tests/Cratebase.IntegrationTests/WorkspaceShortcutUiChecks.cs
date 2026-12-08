using Avalonia;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cratebase.App.Desktop.Services;
using Cratebase.App.Desktop.ViewModels;
using Cratebase.App.Desktop.Views;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Core.Models;
using Track=Cratebase.Core.Models.Track;

internal static class WorkspaceShortcutUiChecks
{
    public static void Run(WorkspaceWindow window,WorkspacePlayer player,TrackRepository tracks,LibraryRootRepository roots,PlaylistRepository playlists,WorkspaceStateStore state,string directory)
    {
        var keyboardButton=window.GetLogicalDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Tasten"));
        Until(()=>keyboardButton.IsEnabled);
        var buttons=window.GetLogicalDescendants().OfType<ToggleButton>().Where(b=>b.Content is string s&&new[]{"Club","Extended","Intro","OK","Chill","Trash","Melodic","Abriss","Banger","Kinky","Good Vibes","Depressed","Remixes/Bootleg","Party","Classic","Dark","Uplifting","Oldschool"}.Contains(s)).ToArray();
        Check(Grid.GetColumn(buttons.Single(b=>Equals(b.Content,"Chill")))==Grid.GetColumn(buttons.Single(b=>Equals(b.Content,"OK")))+1,"Chill sits directly beside OK");
        Check(buttons.Select(b=>b.Content).SequenceEqual(new[]{"Club","Extended","Intro","OK","Chill","Trash","Melodic","Abriss","Banger","Kinky","Good Vibes","Depressed","Remixes/Bootleg","Party","Classic","Dark","Uplifting","Oldschool"}),"Player exposes Club, Extended/Intro and Banger/Trash controls");
        Check(Grid.GetRow(buttons.Single(b=>Equals(b.Content,"Intro")))==0&&Grid.GetRow(buttons.Single(b=>Equals(b.Content,"Banger")))==2,"Player uses the requested three-column tag rows");
        var playerPanel=window.GetLogicalDescendants().OfType<Grid>().Single(g=>g.Name=="WorkspacePlayerPanel");
        foreach(var size in new[]{new Avalonia.Size(1050,680),new Avalonia.Size(1400,820)})
        {
            window.Width=size.Width;window.Height=size.Height;window.Measure(size);window.Arrange(new Avalonia.Rect(size));Dispatcher.UIThread.RunJobs();
            var sessionButton=window.GetLogicalDescendants().OfType<Button>().Single(b=>b.Name=="ListeningSessionMode");
            var transport=(StackPanel)sessionButton.Parent!;var volume=transport.Children.OfType<Slider>().Single();
            var sessionPoint=sessionButton.TranslatePoint(new Avalonia.Point(0,0),playerPanel);var volumePoint=volume.TranslatePoint(new Avalonia.Point(0,0),playerPanel);
            Check(sessionPoint.HasValue&&volumePoint.HasValue&&sessionPoint.Value.Y>=volumePoint.Value.Y+volume.Bounds.Height&&sessionPoint.Value.Y+sessionButton.Bounds.Height<=playerPanel.Bounds.Height+.5,"Session selector stays below volume and inside the desktop player");
            foreach(var tagButton in buttons)
            {
                var point=tagButton.TranslatePoint(new Avalonia.Point(0,0),playerPanel);
                Check(point.HasValue&&point.Value.Y>=0&&point.Value.Y+tagButton.Bounds.Height<=playerPanel.Bounds.Height+.5&&tagButton.Bounds.Height>=24,$"{tagButton.Content} remains inside the player at {size.Width}×{size.Height}");
            }
        }
        var playbackMode=window.GetLogicalDescendants().OfType<Button>().Single(b=>b.Name=="PlaybackOrderMode");Click(playbackMode);Until(()=>player.ShuffleEnabled);
        Check(playbackMode.Content?.ToString()?.Contains("Zufällig")==true,"Desktop player exposes a direct sequential/shuffle switch");Click(playbackMode);Until(()=>!player.ShuffleEnabled);
        var favoritesExpander=window.GetLogicalDescendants().OfType<Expander>().Single(e=>e.Name=="FavoritesExpander");
        favoritesExpander.IsExpanded=false;Check(!favoritesExpander.IsExpanded,"Favorite slots can collapse independently of the player and track panes");favoritesExpander.IsExpanded=true;
        Check(buttons.All(b=>!b.IsEnabled),"Player tag buttons stay disabled without a loaded track");
        var root=Pump(roots.AddOrGetAsync(directory,"Test audio"));
        var track=new Track {LibraryRootId=root.Id,RelativePath="player.wav",Title="Player track",Format="wav"};
        track.Id=Pump(tracks.UpsertAsync(track));File.WriteAllBytes(Path.Combine(directory,track.RelativePath),[0]);
        Pump(player.PlayAsync(track,[track]));
        Check(buttons.All(b=>b.IsEnabled&&b.IsChecked!=true),"Loading a track enables its actual player tag states");
        var panes=(TrackPaneViewModel[])Field("_panes").GetValue(window)!;
        var priorSource=panes[0].Source;panes[0].SetFilters([new("title",MetadataOperator.Equals,"No matching title")]);Until(()=>!panes[0].Busy);
        var nestedPath=Path.Combine("folder_under","nested","track.wav");Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(directory,nestedPath))!);File.WriteAllBytes(Path.Combine(directory,nestedPath),[0]);
        var nested=new Track{LibraryRootId=root.Id,RelativePath=nestedPath,Title="Nested folder song",Format="wav"};nested.Id=Pump(tracks.UpsertAsync(nested));
        Pump(panes[0].OpenAsync(new(LibraryTargetKind.Directory,"Folder",Path:Path.Combine(directory,"folder_under"))));
        Check(panes[0].Options.Filters.Count==0&&panes[0].Tracks.Any(t=>t.Id==nested.Id),"Opening a parent folder finds Windows subfolder paths without inheriting another collection's filters");
        Pump(panes[0].OpenAsync(priorSource));Check(panes[0].Options.Filters.Single().Value=="No matching title","Returning to a source restores its own metadata filters");panes[0].SetFilters([]);Until(()=>!panes[0].Busy);
        Pump(panes[0].OpenAsync(new(LibraryTargetKind.Playlist,"Other playlist",-999)));
        foreach(var button in buttons){Click(button);if(Equals(button.Content,"Remixes/Bootleg")){var menu=(Flyout)Field("_playerTagMenu").GetValue(window)!;Click(((StackPanel)menu.Content!).Children.OfType<Button>().Single(b=>Equals(b.Content,"Schlager / Ballermann")));}}
        var love=window.GetLogicalDescendants().OfType<ToggleButton>().Single(b=>Equals(b.Content,"Love"));Click(love);var loveMenu=(Flyout)Field("_playerTagMenu").GetValue(window)!;Click(((StackPanel)loveMenu.Content!).Children.OfType<Button>().Single(b=>Equals(b.Content,"Sad")));try{Until(()=>track.Love&&track.Sadlove);}catch(Exception ex){throw new Exception("Love="+track.Love+" Sad="+track.Sadlove+" Status="+string.Join(" | ",window.GetLogicalDescendants().OfType<TextBlock>().Select(t=>t.Text).Where(t=>t!=null)),ex);}Check(!track.Happylove,"Love menu saves the selected Sad subtype without selecting Happy");
        var customs=window.GetLogicalDescendants().OfType<ToggleButton>().Where(b=>b.Content?.ToString()?.StartsWith("Eigener Tag ")==true).ToArray();Check(customs.Length==6,"Six custom tags are available inside the expandable section");
        Until(()=>track.ClubReady&&track.Extended&&track.Intro&&track.Trash&&track.Banger&&track.Chill&&track.Ok&&track.Melodic&&track.Abriss&&track.Kinky&&track.GoodVibes&&track.Depressed&&track.RemixBootleg&&track.Party&&track.Classic&&track.Dark&&track.Uplifting&&track.Oldschool);
        var stored=Pump(tracks.GetByIdAsync(track.Id))!;
        Check(stored.Remixschlager&&!stored.Remixmetal&&!stored.Remixothers,"Desktop remix dropdown persists Schlager / Ballermann as its exclusive subtype");
        Check(stored.ClubReady&&stored.Extended&&stored.Intro&&stored.Trash&&stored.Banger&&stored.Chill&&stored.Ok&&stored.Melodic&&stored.Abriss&&stored.Kinky&&stored.GoodVibes&&stored.Depressed&&stored.RemixBootleg&&stored.Party&&stored.Classic&&stored.Dark&&stored.Uplifting&&stored.Oldschool&&buttons.All(b=>b.IsChecked==true),"Player buttons persist all marks while a different browser source is open");
        Pump((Task)typeof(WorkspaceWindow).GetMethod("RefreshCommunityTargetsAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null)!);
        Check(!window.GetLogicalDescendants().OfType<ToggleButton>().Any(b=>Equals(b.Content,"Hetzers")||Equals(b.Content,"Shared Collection")),"Default shared collection needs no manual player button");
        Until(()=>Directory.GetFiles(Path.Combine(directory,"Hetzers"),"*.wav",SearchOption.AllDirectories).Length==1);
        Check(File.Exists(Path.Combine(directory,"player.wav")),"Tagging automatically shares a copy while preserving the personal original");
        var collab=System.Text.Json.JsonSerializer.Deserialize<Cratebase.Server.CollabState>(Pump(state.ReadAsync(Cratebase.Server.Collaboration.StateKey))!)!;var copyId=collab.SharedFiles.Values.Single();
        var server=(Cratebase.Server.LibraryServer)Field("_server").GetValue(window)!;
        Pump(server.Collaboration!.ChangeAsync(s=>s.SharedReviews.Add(new(s.Collections.Single().RootId,Guid.NewGuid(),"Friend",copyId,new(Trash:true,Banger:true),DateTime.UtcNow))));
        Pump((Task)typeof(WorkspaceWindow).GetMethod("RefreshCommunityTargetsAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null)!);
        Check(track.PeerTrashNote.Contains("Friend")&&track.PeerBangerNote.Contains("Friend")&&buttons.Single(b=>Equals(b.Content,"Banger")).BorderThickness.Left==2,"Other participants' marks tint the player controls without changing the current track's own checkboxes");
        // Keep the existing club-export fixture limited to its original selected track.
        Pump(((Cratebase.Core.Abstractions.ILibraryQuery)Field("_query").GetValue(window)!).SetClubReadyAsync([copyId],false));
        var settings=(KeyboardSettings)Field("_keyboard").GetValue(window)!;
        var chord=new ShortcutBinding {Key=Key.F9,Modifiers=KeyModifiers.Control,Action=ShortcutAction.ClubToggle};settings.ActiveProfile.Bindings.Add(chord);
        window.Activate();buttons[0].Focus();
        Down(window,chord);Until(()=>!track.ClubReady);Down(window,chord);Dispatcher.UIThread.RunJobs();
        Check(!track.ClubReady,"Holding a focused shortcut triggers only once");
        Up(window,chord);Down(window,chord);Until(()=>track.ClubReady);Up(window,chord);
        Check(track.ClubReady,"Releasing a shortcut allows the next physical press");
        var text=window.GetVisualDescendants().OfType<TextBox>().First(t=>t.IsVisible&&t.IsEnabled);
        text.Focus();Down(window,chord);Dispatcher.UIThread.RunJobs();Up(window,chord);
        Check(track.ClubReady,"Focused shortcuts do not toggle tags while typing in a text box");
        var playlist=Pump(playlists.CreateAsync("Keyboard target",PlaylistNodeType.Playlist,null));
        var favorites=(FavoriteProfileSettings)Field("_favorites").GetValue(window)!;
        favorites.Profiles[0].Targets[0]=new(LibraryTargetKind.Playlist,"Keyboard target",playlist.Id);
        var slotChord=new ShortcutBinding {Key=Key.F11,Modifiers=KeyModifiers.Control,Action=ShortcutAction.FavoriteSlot,Slot=0};settings.ActiveProfile.Bindings.Add(slotChord);
        buttons[0].Focus();Down(window,slotChord);Up(window,slotChord);
        Until(()=>Pump(tracks.SearchAsync(null,[playlist.Id],true,100,0)).Any(t=>t.Id==track.Id));
        Check(Pump(tracks.SearchAsync(null,[playlist.Id],true,100,0)).Count==1,"Keyboard favorite action adds the player track through the shared target workflow");
        Click(keyboardButton);
        Window? dialog=null;Until(()=> {dialog=window.OwnedWindows.FirstOrDefault(w=>w.IsVisible&&w.Title!.StartsWith("Tastatur"));return dialog!=null;});
        var content=dialog!;
        Click(content.GetLogicalDescendants().OfType<Button>().First(b=>Equals(b.Content,"+ Belegung")));
        Click(content.GetLogicalDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Taste festlegen …")));
        Down(content,new ShortcutBinding {Key=Key.F10,Modifiers=KeyModifiers.Control});
        Check(content.GetLogicalDescendants().OfType<Button>().Any(b=>Equals(b.Content,new KeyGesture(Key.F10,KeyModifiers.Control).ToString())),"Keyboard dialog learns a pressed chord");
        Click(content.GetLogicalDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Speichern")));
        Until(()=>!content.IsVisible);
        var saved=Pump(state.ReadAsync("keyboard-shortcuts-v1"))!;
        Check(System.Text.Json.JsonSerializer.Deserialize<KeyboardSettings>(saved)!.ActiveProfile.Bindings.Any(b=>b.Key==Key.F10),"Learned shortcuts are saved persistently");
        var mode=window.GetLogicalDescendants().OfType<ComboBox>().Single(c=>c.ItemsSource is string[] modes&&modes.Contains("Medientasten: Tags"));
        mode.SelectedIndex=1;
        Until(()=>System.Text.Json.JsonSerializer.Deserialize<KeyboardSettings>(Pump(state.ReadAsync("keyboard-shortcuts-v1"))!)!.ActiveProfile.MediaKeysTagMode);
        Check(((KeyboardSettings)Field("_keyboard").GetValue(window)!).ActiveProfile.MediaKeysTagMode,"Media-key mode selector persists the active profile mode");
        var missing=new Track {LibraryRootId=root.Id,RelativePath="not-here.wav",Title="Missing UI track"};missing.Id=Pump(tracks.UpsertAsync(missing));
        player.FollowRoom(track,Path.Combine(directory,track.RelativePath),1000,true,(_,_)=>Task.CompletedTask);
        var startShared=typeof(WorkspaceWindow).GetMethod("StartLibraryPlaybackAsync",BindingFlags.Instance|BindingFlags.NonPublic)!;
        Pump((Task)startShared.Invoke(window,new object[]{missing,new[]{missing,track},panes[0].Source})!);
        Check(Pump(tracks.GetByIdAsync(missing.Id))!.MissingSinceUtc!=null&&player.FollowingRoom&&player.CurrentTrack?.Id==track.Id,"Missing shared-room selections are marked without stopping the current player or crashing the window");
        var status=window.GetLogicalDescendants().OfType<TextBlock>().FirstOrDefault(t=>t.Text?.Contains("nicht gestartet: Datei nicht erreichbar")==true);
        Check(status?.Text?.Contains(missing.DisplayTitle)==true&&Pump(tracks.GetByIdAsync(track.Id))!.MissingSinceUtc==null,"An explicit missing selection names that exact track and does not fall through to a reachable later row");
        var safe=typeof(WorkspaceWindow).GetMethod("Safe",BindingFlags.Instance|BindingFlags.NonPublic)!;
        Pump((Task)safe.Invoke(window,new object[]{new Func<Task>(()=>(Task)startShared.Invoke(window,new object[]{track,new[]{track},panes[0].Source})!)})!);
        Check(player.FollowingRoom,"Shared playback server errors are contained by the same guard used by the double-click handler");
        player.FollowRoom(null,null,0,false,null);
        Pump(player.PlayAsync(missing,[missing,track]));
        Pump(panes[0].OpenAsync(new(LibraryTargetKind.UnreachableFiles,"Datei nicht erreichbar")));
        Check(panes[0].Tracks.Single().Id==missing.Id&&panes[0].Tracks[0].FileAvailability=="Datei nicht erreichbar","Missing-file browser source lists the skipped track with its persistent status tag");
        File.WriteAllBytes(Path.Combine(directory,missing.RelativePath),[0]);Pump(player.PlayAsync(missing,[missing,track]));
        Until(()=>panes[0].Total==0);
        Check(panes[0].Tracks.Count==0,"The open missing-file view refreshes automatically when playback verifies a restored file");
        Click(window.GetLogicalDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Club exportieren")));
        Window? export=null;Until(()=> {export=window.OwnedWindows.FirstOrDefault(w=>w.IsVisible&&w.Title=="Club Collection · Dateien und NML exportieren");return export!=null;});
        var target=Path.Combine(directory,"UiExport");
        var destination=export!.GetLogicalDescendants().OfType<TextBox>().First(t=>t.Text?.EndsWith("ClubCollection")==true);
        Check(destination.Text==Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Music","ClubCollection"),"Full export defaults to the requested Music/ClubCollection folder");
        destination.Text=target;
        TextBox? genreFolder=null;Until(()=> {genreFolder=export!.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t=>t.PlaceholderText=="Genre/Untergenre");return genreFolder!=null;});
        genreFolder!.Text="Techno/Hard Techno";
        Click(export!.GetLogicalDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Export starten")));
        Window? complete=null;Until(()=> {complete=window.OwnedWindows.FirstOrDefault(w=>w.IsVisible&&w.Title=="Club-Export abgeschlossen");return complete!=null;});
        Click(complete!.GetLogicalDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Schließen")));
        Until(()=>Field("_job").GetValue(window)==null);
        var layout=System.Text.Json.JsonSerializer.Deserialize<WorkspaceSettings>(Pump(state.ReadAsync("workspace-layout"))!)!;
        Check(layout.ClubExportDirectory==target&&layout.ClubExportFolders.Values.Contains("Techno/Hard Techno"),"Export dialog saves the changed destination and edited genre mapping");
        Check(File.Exists(Path.Combine(target,Cratebase.Import.ClubMediaExporter.NmlName))&&Directory.GetFiles(Path.Combine(target,"Techno","Hard Techno")).Length==1,"Export dialog completes an audio-and-NML package in the chosen folder");
        Pump(new DesktopAutomixPreference(false).SaveAsync(state));Field("_active").SetValue(window,0);
        Pump(panes[0].OpenAsync(new(LibraryTargetKind.Collection,"Gesamte Collection")));panes[0].Search="";panes[0].SetFilters([]);Until(()=>!panes[0].Busy);
        var stale=new Track{LibraryRootId=root.Id,RelativePath="old-version.wav",Title="Selected version",Artist="Fixture artist",DurationMs=180000,Format="wav"};stale.Id=Pump(tracks.UpsertAsync(stale));
        var recovered=new Track{LibraryRootId=root.Id,RelativePath="found-version.wav",Title=stale.Title,Artist=stale.Artist,DurationMs=180000,Format="wav"};File.WriteAllBytes(Path.Combine(directory,recovered.RelativePath),[0]);recovered.Id=Pump(tracks.UpsertAsync(recovered));
        Pump((Task)startShared.Invoke(window,new object[]{stale,new[]{stale,track},panes[0].Source})!);
        Check(player.CurrentTrack?.Id==recovered.Id&&player.CurrentTrack.Title==stale.Title,"Explicit playback recovers the uniquely matching reachable version instead of playing a different later row");
        Check(Pump(tracks.GetByIdAsync(stale.Id))!.RelativePath==stale.RelativePath&&window.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains("wiedergefunden")==true),"Recovered playback names the alternate path and leaves the stale catalog entry intact");
    }
    private static FieldInfo Field(string name)=>typeof(WorkspaceWindow).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!;
    private static void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Down(Control control,ShortcutBinding binding)=>control.RaiseEvent(new KeyEventArgs {RoutedEvent=InputElement.KeyDownEvent,Key=binding.Key,KeyModifiers=binding.Modifiers});
    private static void Up(Control control,ShortcutBinding binding)=>control.RaiseEvent(new KeyEventArgs {RoutedEvent=InputElement.KeyUpEvent,Key=binding.Key,KeyModifiers=binding.Modifiers});
    private static T Pump<T>(Task<T> task){Until(()=>task.IsCompleted);return task.GetAwaiter().GetResult();}
    private static void Pump(Task task){Until(()=>task.IsCompleted);task.GetAwaiter().GetResult();}
    private static void Until(Func<bool> condition)
    {var deadline=DateTime.UtcNow.AddSeconds(8);while(!condition()){if(DateTime.UtcNow>deadline)throw new TimeoutException("Workspace keyboard UI timed out");Dispatcher.UIThread.RunJobs();Thread.Sleep(10);}Dispatcher.UIThread.RunJobs();}
    private static void Check(bool condition,string text){if(!condition)throw new Exception(text);Console.WriteLine("PASS: "+text);}
}
