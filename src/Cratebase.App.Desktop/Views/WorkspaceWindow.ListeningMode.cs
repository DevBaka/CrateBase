using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Cratebase.Server;
namespace Cratebase.App.Desktop.Views;
public sealed partial class WorkspaceWindow
{
    private Button? listeningModeButton;
    private CheckBox? listeningPublic;
    private Window? listeningDialog;
    private void AddListeningModeControls(StackPanel panel)
    {
        listeningModeButton=new Button{Name="ListeningSessionMode",Content="Session: Solo ▾",FontSize=11,HorizontalAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(5,5)};
        listeningPublic=new CheckBox{Name="ListeningVisibility",Content="Öffentlich sichtbar",IsChecked=true,FontSize=11};
        ToolTip.SetTip(listeningPublic,"Aus: keine Teilnehmer-Präsenz und keine eigenen Titel veröffentlichen. Der gemeinsame Raum bleibt für seine Teilnehmer sichtbar.");
        listeningModeButton.Click+=async(_,_)=>await Safe(OpenListeningSessionMenuAsync);
        listeningPublic.IsCheckedChanged+=async(_,_)=>await Safe(async()=>{await _state.WriteAsync("listening-public-v1",listeningPublic.IsChecked==true?"true":"false");_server?.Collaboration?.SetPublicPresence(listeningPublic.IsChecked==true);});
        Opened+=async(_,_)=>await Safe(async()=>{listeningPublic.IsChecked=await _state.ReadAsync("listening-public-v1")!="false";_server?.Collaboration?.SetPublicPresence(listeningPublic.IsChecked==true);});
        var modeButton=new Button{Name="PlaybackOrderMode",Content="↔ Der Reihe nach",FontSize=11,HorizontalAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(5,5)};
        ToolTip.SetTip(modeButton,"Der Reihe nach → Zufällig → DJ-Automatik. DJ-Automatik wählt passende Folgetracks nach BPM/Key. Automix/Übergänge sind unabhängig davon: Bei aktivem Automix erscheinen beide Spuren auch bei Reihenfolge oder Zufall.");
        modeButton.Click+=async(_,_)=>await Safe(async()=>{
            modeButton.IsEnabled=false;try{
                var pref=await DesktopAutomixPreference.ReadAsync(_state);
                if(_player.FollowingRoom&&_server?.Collaboration?.DesktopRoomRoot is {} root)
                {
                    var room=await _server.ReadListeningRoomAsync(root);var next=DesktopAutomixPreference.NextMode(room.PlaybackMode);
                    await _server.ReadListeningRoomAsync(root,new("mode",room.Revision,Guid.NewGuid(),PlaybackMode:next));
                    await (pref with{Root=root,Mode=next}).SaveAsync(_state);modeButton.Content=DesktopAutomixPreference.Label(next);
                }
                else
                {
                    var next=DesktopAutomixPreference.NextMode(pref.Enabled?pref.Mode:_settings.ShufflePlayback?"shuffle":"order");
                    if(next=="dj")
                    {
                        if(_server?.Collaboration==null)throw new InvalidOperationException("Für die DJ-Automatik zuerst den lokalen Server aktivieren.");
                        var choice=(await _server.Collaboration.ListeningRoomsAsync()).FirstOrDefault(r=>r.RootId==pref.Root)??(await _server.Collaboration.ListeningRoomsAsync()).FirstOrDefault();
                        if(choice==null)throw new InvalidOperationException("Zuerst einen Hörraum einrichten.");
                        pref=pref with{Enabled=true,Root=choice.RootId};
                    }
                    await (pref with{Mode=next}).SaveAsync(_state);_settings.ShufflePlayback=next=="shuffle";_player.ShuffleEnabled=_settings.ShufflePlayback;
                    modeButton.Content=DesktopAutomixPreference.Label(next);await SaveSettings();
                }
            }finally{modeButton.IsEnabled=true;}
        });
        panel.Children.Add(modeButton);
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};var busy=false;
        timer.Tick+=async(_,_)=>{if(busy||_closing)return;busy=true;try{if(_player.FollowingRoom&&_server?.Collaboration?.DesktopRoomRoot is {} activeRoot){var state=await _server.ReadListeningRoomAsync(activeRoot);modeButton.Content=DesktopAutomixPreference.Label(state.PlaybackMode);}else{var pref=await DesktopAutomixPreference.ReadAsync(_state);modeButton.Content=DesktopAutomixPreference.Label(pref.Enabled?pref.Mode:_settings.ShufflePlayback?"shuffle":"order");}var choices=_server?.Collaboration==null?[]:await _server.Collaboration.ListeningRoomsAsync();listeningModeButton.Content=_server?.Collaboration?.DesktopRoomRoot!=null?(_player.FollowingRoom?"Shared Session ▾":"Shared Session · verbinde … ▾"):$"Solo · {choices.Length} Raum/Räume ▾";}catch(Exception){listeningModeButton.Content="Solo / offline ▾";}finally{busy=false;}};timer.Start();Closed+=(_,_)=>timer.Stop();
        panel.Children.Add(listeningModeButton);panel.Children.Add(listeningPublic);
        var failed=Button("Übergang fehlgeschlagen",ReportTransitionAsync);failed.Name="ReportFailedTransition";failed.FontSize=10;failed.Padding=new Avalonia.Thickness(5,4);failed.HorizontalAlignment=HorizontalAlignment.Stretch;ToolTip.SetTip(failed,"Aktuellen gestarteten oder zuletzt gehörten Übergang festhalten und bewerten");panel.Children.Add(failed);
    }
    private sealed record DeviceChoice(string Id,string Name){public override string ToString()=>Name;}
    private async Task OpenListeningSessionMenuAsync()
    {
        if(listeningDialog!=null){listeningDialog.Activate();return;}
        if(_server?.Collaboration is not {} store){Status("Hörraum-Verwaltung nicht verfügbar.");return;}
        var dialog=listeningDialog=Dialog("Session · gemeinsam hören oder solo",700,740);
        var panel=new StackPanel{Margin=new Thickness(16),Spacing=9};var status=new TextBlock{TextWrapping=Avalonia.Media.TextWrapping.Wrap};
        var rooms=new ComboBox{ItemsSource=await store.ListeningRoomsAsync(),HorizontalAlignment=HorizontalAlignment.Stretch};
        rooms.SelectedItem=rooms.ItemsSource.Cast<ListeningRoomChoice>().FirstOrDefault(r=>r.RootId==store.DesktopRoomRoot)??rooms.ItemsSource.Cast<ListeningRoomChoice>().FirstOrDefault();
        panel.Children.Add(new TextBlock{Text="Hörraum auswählen. Solo trennt nur diesen Player; andere Teilnehmer hören weiter.",TextWrapping=Avalonia.Media.TextWrapping.Wrap});panel.Children.Add(rooms);
        var deviceList=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch};
        var deviceStatus=new TextBlock{TextWrapping=Avalonia.Media.TextWrapping.Wrap};
        var outputVolume=new Slider{Minimum=0,Maximum=100};var updatingVolume=false;
        outputVolume.ValueChanged+=async(_,_)=>{if(!updatingVolume&&deviceList.SelectedItem is DeviceChoice choice)await Safe(async()=>await _server.SetAudioDeviceVolumeAsync(new(choice.Id,outputVolume.Value)));};
        var devicePanel=new StackPanel{Spacing=6};devicePanel.Children.Add(deviceList);
        devicePanel.Children.Add(Button("Ton auf ausgewähltem Gerät ausgeben",async()=>{if(deviceList.SelectedItem is DeviceChoice choice&&rooms.SelectedItem is ListeningRoomChoice target)await _server.SelectAudioDeviceAsync(new(choice.Id,target.RootId));}));
        devicePanel.Children.Add(new TextBlock{Text="Lautstärke des ausgewählten Geräts"});devicePanel.Children.Add(outputVolume);
        devicePanel.Children.Add(Button("Browser mit meinen Geräten verbinden · Code anzeigen",()=>{deviceStatus.Text="Einmalcode (5 Minuten): "+_server.CreateOutputPairingCode()+" · Im Web unter Meine Geräte eingeben. Nur eigene Browser verbinden.";return Task.CompletedTask;}));devicePanel.Children.Add(deviceStatus);
        panel.Children.Add(new Expander{Header="Meine Audiogeräte · Ausgabe & Lautstärke",Content=devicePanel,IsExpanded=true});
        panel.Children.Add(Button("Meine eigenen PCs · Tags für Mini-Player / WoW koppeln …",()=>{new OwnProfileWindow(_server).Show(dialog);return Task.CompletedTask;}));
        var sharing=new StackPanel{Spacing=6};sharing.Children.Add(new TextBlock{Text="Nur ausgewählte Quellen werden den Teilnehmern dieser Session zum Streamen und gezielten Kopieren freigegeben.",TextWrapping=Avalonia.Media.TextWrapping.Wrap});
        sharing.Children.Add(Button("Eigene Musikordner zusätzlich freigeben …",async()=>{if(rooms.SelectedItem is not ListeningRoomChoice target)return;var paths=await dialog.StorageProvider.OpenFolderPickerAsync(new(){Title="Musikordner für aktuelle Session freigeben",AllowMultiple=false});if(paths.Count==0)return;var path=paths[0].Path.LocalPath;status.Text="Musikordner wird indiziert …";await _server.ShareSessionSourcesAsync(target.RootId,path,progress:new Progress<Cratebase.Core.Abstractions.ScanProgress>(p=>status.Text=$"Index: {p.FilesSeen} Dateien · {p.FilesAdded} neu"));status.Text="Session-Freigabe aktiv: "+path;}));
        sharing.Children.Add(Button("Meine Session-Freigaben beenden",async()=>{if(rooms.SelectedItem is ListeningRoomChoice target)await store.RemoveLocalSessionSourcesAsync(target.RootId);status.Text="Eigene Session-Freigaben widerrufen.";}));
        panel.Children.Add(new Expander{Header="Eigene Collection & Musikordner freigeben",Content=sharing});
        var actions=new WrapPanel();panel.Children.Add(actions);
        actions.Children.Add(Button("Ausgewähltem Raum beitreten",async()=>{if(rooms.SelectedItem is not ListeningRoomChoice room)return;var pref=await DesktopAutomixPreference.ReadAsync(_state);await (pref with{Root=room.RootId}).SaveAsync(_state);await _state.WriteAsync("listening-shared-v1","true");await _server.SelectAudioDeviceAsync(new("desktop",room.RootId));await _server.ShareSessionSourcesAsync(room.RootId);status.Text="Dieser Desktop hört „"+room.Name+"“.";}));
        actions.Children.Add(Button("Solo / allein / offline · Raum verlassen",async()=>{var pref=await DesktopAutomixPreference.ReadAsync(_state);await (pref with{Enabled=false}).SaveAsync(_state);await _state.WriteAsync("listening-shared-v1","false");await _server.ReleaseAudioDeviceAsync("desktop");_player.FollowRoom(null,null,0,false,null);status.Text="Eigene Session. Der gemeinsame Raum läuft für andere weiter.";}));
        var now=new TextBlock{TextWrapping=Avalonia.Media.TextWrapping.Wrap};panel.Children.Add(now);panel.Children.Add(status);
        async Task Command(string action,Guid? entry=null){if(rooms.SelectedItem is ListeningRoomChoice room)await _server.ReadListeningRoomAsync(room.RootId,new(action,0,Guid.NewGuid(),EntryId:entry));}
        var transport=new WrapPanel();transport.Children.Add(Button("Zurück",()=>Command("previous")));transport.Children.Add(Button("Play / Pause",()=>Command("toggle")));transport.Children.Add(Button("Nächster",()=>Command("next")));panel.Children.Add(transport);
        var participants=new StackPanel{Spacing=4};panel.Children.Add(new Expander{Header="Teilnehmer / wer hört mit?",Content=participants,IsExpanded=true});
        var queue=new StackPanel{Spacing=4};panel.Children.Add(new Expander{Header="Warteschlange",Content=new ScrollViewer{Content=queue,MaxHeight=230},IsExpanded=false});
        var link=new TextBox{PlaceholderText="YouTube / SoundCloud / Bandcamp-Link"};var downloadStatus=new TextBlock{TextWrapping=Avalonia.Media.TextWrapping.Wrap};var links=new StackPanel{Spacing=6};links.Children.Add(link);
        var linkActions=new WrapPanel();links.Children.Add(linkActions);linkActions.Children.Add(Button("Laden & einreihen",async()=>{if(rooms.SelectedItem is ListeningRoomChoice room){await _server.ListeningLinkAsync(room.RootId,link.Text??"");downloadStatus.Text="Download gestartet.";}}));linkActions.Children.Add(Button("Abbrechen",async()=>{if(rooms.SelectedItem is ListeningRoomChoice room)await _server.ListeningLinkAsync(room.RootId,cancel:true);}));links.Children.Add(downloadStatus);panel.Children.Add(new Expander{Header="Link hinzufügen / YouTube",Content=links});
        var refreshing=false;using var lifetime=new CancellationTokenSource();
        async Task Refresh()
        {
            if(refreshing||rooms.SelectedItem is not ListeningRoomChoice room||lifetime.IsCancellationRequested)return;refreshing=true;
            try
            {
                var devices=await _server.ReadAudioDevicesAsync(ct:lifetime.Token);var oldDevice=(deviceList.SelectedItem as DeviceChoice)?.Id??devices.SelectedId??"desktop";
                deviceList.ItemsSource=devices.Devices.Select(d=>new DeviceChoice(d.Id,d.Name+(d.Online?"":" · offline"))).ToArray();deviceList.SelectedItem=deviceList.ItemsSource.Cast<DeviceChoice>().FirstOrDefault(d=>d.Id==oldDevice);
                if(devices.Devices.FirstOrDefault(d=>d.Id==oldDevice) is {} selectedDevice&&!outputVolume.IsPointerOver){updatingVolume=true;outputVolume.Value=selectedDevice.Volume;updatingVolume=false;}
                var state=await _server.ReadListeningRoomAsync(room.RootId,ct:lifetime.Token);
                now.Text=state.Track==null?"Noch kein Track im Raum":state.Track.Artist+" · "+state.Track.Title+(state.Playing?" · spielt":" · pausiert");
                var people=await store.DesktopParticipantsAsync(room.RootId,lifetime.Token);participants.Children.Clear();
                foreach(var person in people)participants.Children.Add(new TextBlock{Text=(person.Status=="unconfirmed"?"◌ Wiedergabe unbestätigt":person.Session=="own"?"Eigene Session":person.Listening?"● Hört mit":"○ Verbunden · hört hier nicht mit")+" · "+person.Name+" · "+person.Device,TextWrapping=Avalonia.Media.TextWrapping.Wrap});
                if(people.Length==0)participants.Children.Add(new TextBlock{Text="Keine öffentlich sichtbaren Teilnehmer."});
                queue.Children.Clear();foreach(var entry in state.Queue.Skip(Math.Max(0,state.Index))){var row=new DockPanel();var captured=entry.Id;var remove=Button("Entfernen",()=>Command("remove",captured));DockPanel.SetDock(remove,Dock.Right);row.Children.Add(remove);row.Children.Add(new TextBlock{Text=entry.Artist+" · "+entry.Title,TextWrapping=Avalonia.Media.TextWrapping.Wrap});queue.Children.Add(row);}
                try{var job=await _server.ListeningLinkAsync(room.RootId,ct:lifetime.Token);downloadStatus.Text=job.GetProperty("state").GetString();}catch(UnauthorizedAccessException){downloadStatus.Text="Link-Downloads unter Server freigeben.";}
            }catch(OperationCanceledException){}catch(Exception ex){status.Text=ex.Message;}finally{refreshing=false;}
        }
        var poll=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};poll.Tick+=async(_,_)=>await Refresh();rooms.SelectionChanged+=async(_,_)=>await Refresh();
        dialog.Content=new ScrollViewer{Content=panel};dialog.Closed+=(_,_)=>{poll.Stop();lifetime.Cancel();};
        var closed=new TaskCompletionSource();dialog.Closed+=(_,_)=>closed.TrySetResult();dialog.Show(this);poll.Start();await Refresh();try{await closed.Task;}finally{listeningDialog=null;}
    }
}
