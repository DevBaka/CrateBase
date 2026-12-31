using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input.Platform;
using Cratebase.Server;
namespace Cratebase.App.Desktop.Views;

public sealed class ConnectionSetupWindow:Window
{
    private readonly LibraryServer server;
    private readonly Action<ServerSettings> hostSaved;
    private readonly CancellationTokenSource lifetime=new();
    private readonly ComboBox role=new(){Name="PcSetupRole",ItemsSource=new[]{"Anderer PC ist erreichbar · diesen Host zum Verbinden nutzen","Diesen PC als erreichbaren Host einrichten"},SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly TextBox name=new(){Name="PcSetupName",PlaceholderText="Dein Anzeigename, z. B. Baka oder MrsHetzer",MaxLength=64};
    private readonly TextBox address=new(){Name="PcSetupAddress",PlaceholderText="http://mein-host:5874/web/"};
    private readonly TextBox invitation=new(){Name="PcSetupInvitation",PlaceholderText="Freigabelink vom Host hier einfügen",AcceptsReturn=true,MinHeight=80,TextWrapping=TextWrapping.Wrap};
    private readonly TextBlock help=new(){TextWrapping=TextWrapping.Wrap};
    private readonly StackPanel sourceList=new(){Spacing=4};
    private readonly Dictionary<string,CheckBox> selections=new();
    private readonly TextBlock status=new(){Name="PcSetupStatus",TextWrapping=TextWrapping.Wrap};
    private readonly TextBox output=new(){Name="PcSetupResultLink",IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=65,IsVisible=false};
    private readonly Button test=new(){Content="Verbindung testen",Name="PcSetupTest"};
    private readonly Button finish=new(){Content="Verbinden und ausgewählte Quellen teilen",Name="PcSetupFinish"};
    private readonly TextBlock indexStatus=new(){Name="PcSetupIndexStatus",TextWrapping=TextWrapping.Wrap};
    private readonly TextBox collectionPath=new(){Name="PcSetupCollectionPath"};
    private readonly Button ownProfile=new(){Name="PcSetupOwnProfile",Content="Eigene Geräte · persönliche Tags synchronisieren …"};
    private readonly NumericUpDown upload=new(){Name="PcSetupUploadLimit",Minimum=16,Maximum=65536,Value=64,Increment=16};
    private readonly NumericUpDown download=new(){Name="PcSetupDownloadLimit",Minimum=16,Maximum=65536,Value=128,Increment=16};
    private readonly CheckBox automaticCopies=new(){Name="PcSetupAutomaticCopies",Content="Collection-Dateien nach und nach im Hintergrund kopieren",IsChecked=true};
    private readonly Avalonia.Threading.DispatcherTimer indexTimer=new(){Interval=TimeSpan.FromSeconds(1)};
    private bool busy,closed;
    public ConnectionSetupWindow(LibraryServer server,string? publicAddress=null,Action<ServerSettings>? hostSaved=null,Func<Task>? changed=null)
    {
        this.server=server;this.hostSaved=hostSaved??(_=>{});Title="Cratebase · Zwei PCs verbinden";Width=800;Height=800;MinWidth=650;MinHeight=540;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var form=new StackPanel{Spacing=10,Margin=new Thickness(20)};
        form.Children.Add(new TextBlock{Text="PCs verbinden",FontSize=26,FontWeight=FontWeight.Bold});
        ownProfile.Click+=(_,_)=>new OwnProfileWindow(server).Show(this);form.Children.Add(ownProfile);
        var limits=new StackPanel{Spacing=6};limits.Children.Add(new TextBlock{Text="Hintergrund-Upload maximal (KiB/s)"});limits.Children.Add(upload);limits.Children.Add(new TextBlock{Text="Hintergrund-Download maximal (KiB/s)"});limits.Children.Add(download);limits.Children.Add(automaticCopies);
        limits.Children.Add(new TextBlock{Text="Gilt gemeinsam für Hintergrundkopien und Kataloge dieses PCs. Minimum 16 KiB/s. Audiostreams, Vorladen und Steuerung sind priorisiert und kommen hinzu – bei 320 kbit/s etwa 40 KiB/s pro Hörer plus Vorlauf. Das ist keine Gesamtbegrenzung des Netzwerkadapters.",TextWrapping=TextWrapping.Wrap});
        async Task SaveLimits(){await server.EnsureNativeClientAsync(lifetime.Token);await server.Collaboration!.SetTransferLimitsAsync(new((int)(upload.Value??64),(int)(download.Value??128),automaticCopies.IsChecked==true),lifetime.Token);}
        var saveLimits=new Button{Content="Drosselung jetzt speichern",Name="PcSetupSaveLimits"};saveLimits.Click+=async(_,_)=>await Work(async()=>{await SaveLimits();status.Text="Hintergrund-Drosselung gespeichert. Laufende Musik bleibt priorisiert.";});limits.Children.Add(saveLimits);form.Children.Add(new Expander{Header="Datenverbrauch · Upload / Download drosseln",Content=limits,IsExpanded=true});
        form.Children.Add(new TextBlock{Text="1 · Verbindungsweg und eigener Anzeigename",FontSize=16,FontWeight=FontWeight.SemiBold});form.Children.Add(role);form.Children.Add(name);form.Children.Add(help);form.Children.Add(address);form.Children.Add(invitation);
        form.Children.Add(new TextBlock{Text="2 · Meine Musik für die Verbindung freigeben",FontSize=16,FontWeight=FontWeight.SemiBold});
        form.Children.Add(new TextBlock{Text="Nur angehakte Ordner und Collections werden freigegeben. Musikordner werden direkt gestreamt und mit ihrer Ordnerstruktur angezeigt; nicht automatisch komplett kopiert. Die Shared Collection wird über die bestehende Collection-Synchronisierung verbunden.",TextWrapping=TextWrapping.Wrap});
        form.Children.Add(new ScrollViewer{Content=sourceList,MaxHeight=235,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled});
        var add=new Button{Content="Musikordner auswählen · sofort freigebbar …"};add.Click+=async(_,_)=>await Work(async()=>{
            var picked=await StorageProvider.OpenFolderPickerAsync(new(){Title="Eigenen Musikordner zum Freigeben auswählen",AllowMultiple=false});if(picked.Count==0)return;status.Text="Musikordner wird hinzugefügt …";
            await server.AddPcShareFolderAsync(picked[0].Path.LocalPath,ct:lifetime.Token);await LoadChoices();var key="folder:"+Path.TrimEndingDirectorySeparator(Path.GetFullPath(picked[0].Path.LocalPath)).ToUpperInvariant();if(selections.TryGetValue(key,out var box))box.IsChecked=true;status.Text="Ordner ausgewählt. Vorhandene Tracks sind sofort nutzbar; neue Dateien werden unabhängig von diesem Fenster im Hintergrund ergänzt.";
        });form.Children.Add(add);
        var pauseIndex=new Button{Content="Hintergrundindex pausieren",Name="PcSetupPauseIndex"};pauseIndex.Click+=(_,_)=>server.PausePcFolderIndexes();form.Children.Add(indexStatus);form.Children.Add(pauseIndex);
        indexTimer.Tick+=(_,_)=>indexStatus.Text=string.Join("\n",server.PcFolderIndexes.Select(s=>$"{s.Path}: {s.Stage} · {s.Progress.FilesSeen:N0} geprüft · {s.Progress.FilesAdded:N0} neu · {s.Progress.FilesUnchanged:N0} unverändert"+(s.Error==null?"":" · "+s.Error)));
        form.Children.Add(new TextBlock{Text="3 · Collection-Dateien auf diesem PC speichern",FontSize=16,FontWeight=FontWeight.SemiBold});form.Children.Add(collectionPath);
        form.Children.Add(new TextBlock{Text="Ziel für gezielt übernommene/getaggte Songs. Ordnerfreigaben werden nicht vollständig heruntergeladen. Bei Änderung werden bereits verwaltete Collection-Dateien mit ihren Zuordnungen verschoben; Original-Musikordner bleiben erhalten.",TextWrapping=TextWrapping.Wrap});
        var chooseStorage=new Button{Content="Collection-Speicherort auswählen …",Name="PcSetupChooseStorage"};chooseStorage.Click+=async(_,_)=>{var chosen=await StorageProvider.OpenFolderPickerAsync(new(){Title="Collection-Dateispeicher auf diesem PC",AllowMultiple=false});if(chosen.Count>0)collectionPath.Text=chosen[0].Path.LocalPath;};form.Children.Add(chooseStorage);
        var organize=new Button{Content="Bestehende Collection-Dateien jetzt in diese Ablage einsortieren",Name="PcSetupOrganizeStorage"};organize.Click+=async(_,_)=>await Work(async()=>{var report=new Progress<CollectionStorageProgress>(p=>status.Text=$"Ablage: {p.Completed}/{p.Total} · {p.Message}");await server.Collaboration!.MoveStorageAsync(collectionPath.Text??"",report,lifetime.Token,keepEmptyDirectories:true);status.Text="Ablage nach Genre und Artist geordnet; Zuordnungen erhalten.";if(changed!=null)await changed();});form.Children.Add(organize);
        var actions=new WrapPanel();actions.Children.Add(test);actions.Children.Add(finish);form.Children.Add(new TextBlock{Text="4 · Prüfen und verbinden",FontSize=16,FontWeight=FontWeight.SemiBold});form.Children.Add(actions);form.Children.Add(status);form.Children.Add(output);
        var copy=new Button{Content="Freigabelink kopieren",Name="PcSetupCopy",IsVisible=false};copy.Click+=async(_,_)=>{if(Clipboard!=null)await Clipboard.SetTextAsync(output.Text??"");};form.Children.Add(copy);Content=new ScrollViewer{Content=form};
        address.Text=string.IsNullOrWhiteSpace(publicAddress)?"http://mein-host:5874/":publicAddress;
        role.SelectionChanged+=(_,_)=>Mode();Mode();
        test.Click+=async(_,_)=>await Work(async()=>{
            if(role.SelectedIndex==1){LibraryServer.NormalizePcAddress(address.Text??"");status.Text="Adresse ist gültig. Zum Aktivieren „Host einrichten & Freigabelink erstellen“ wählen. Die Router-Portfreigabe bleibt beim Host; der andere PC benötigt keine.";return;}
            status.Text="Host und Einladung werden geprüft …";var catalog=await server.TestPcInvitationAsync(invitation.Text??"",lifetime.Token);status.Text=$"Host erreichbar: {catalog.OwnerName??catalog.Name} · {catalog.Nodes.Length} Ordner/Playlists · "+(catalog.Rights.Stream?"Streamen erlaubt":"Kein Streaming-Recht");
            if(OwnProfileWindow.NamesSuggestOwnDevice(name.Text??"",catalog.OwnerName??""))ownProfile.Content="Ähnlicher Name erkannt · Meine eigenen Tags koppeln …";
        });
        finish.Click+=async(_,_)=>await Work(async()=>{
            await SaveLimits();
            var store=server.Collaboration??throw new InvalidOperationException("Lokaler Client nicht bereit.");var saved=await store.ReadAsync(lifetime.Token);var destination=collectionPath.Text??"";
            if(!Path.IsPathFullyQualified(destination))throw new ArgumentException("Bitte einen absoluten Collection-Speicherort auswählen.");
            var active=saved.CollectionStorageDirectory??Collaboration.DefaultCollectionDirectory("");
            if(!Path.TrimEndingDirectorySeparator(Path.GetFullPath(active)).Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination)),StringComparison.OrdinalIgnoreCase)){status.Text="Collection-Dateispeicher wird vorbereitet/verschoben …";await store.MoveStorageAsync(destination,ct:lifetime.Token);}
            var chosen=selections.Where(p=>p.Value.IsChecked==true).Select(p=>p.Key).ToArray();status.Text=role.SelectedIndex==1?"Host und ausgewählte Freigaben werden eingerichtet …":"Verbinde Host, Rückkanal und ausgewählte Quellen …";
            var result=role.SelectedIndex==1?await server.CreatePcHostAsync(address.Text??"",name.Text??"",chosen,lifetime.Token):await server.JoinPcHostAsync(invitation.Text??"",name.Text??"",chosen,lifetime.Token,collectionDirectory:destination);
            if(result.HostSettings!=null)this.hostSaved(result.HostSettings);status.Text=result.Message;output.Text=result.Invitation;output.IsVisible=copy.IsVisible=result.Invitation!=null;
            if(changed!=null)await changed();
        });
        Opened+=async(_,_)=>{indexTimer.Start();await Work(async()=>{await server.EnsureNativeClientAsync(lifetime.Token);if(server.Collaboration is {} store){await store.InitializeIdentityAsync(lifetime.Token);name.Text=store.ParticipantName;var state=await store.ReadAsync(lifetime.Token);upload.Value=state.TransferLimits.UploadKiB;download.Value=state.TransferLimits.DownloadKiB;automaticCopies.IsChecked=state.TransferLimits.AutomaticCopies;collectionPath.Text=state.CollectionStorageDirectory??Collaboration.DefaultCollectionDirectory("");if(state.Connections.Any(p=>p.Cached!=null&&OwnProfileWindow.NamesSuggestOwnDevice(store.ParticipantName,p.Cached.OwnerName??"")))ownProfile.Content="Ähnlicher Name erkannt · Meine eigenen Tags koppeln …";}await LoadChoices();});};
        Closed+=(_,_)=>{closed=true;indexTimer.Stop();lifetime.Cancel();};
    }
    public void SetInvitation(string link){invitation.Text=link;role.SelectedIndex=0;}
    private void Mode()
    {
        var host=role.SelectedIndex==1;address.IsVisible=host;invitation.IsVisible=!host;test.Content=host?"Adresse prüfen":"Verbindung testen";finish.Content=host?"Host einrichten & Freigabelink erstellen":"Verbinden und ausgewählte Quellen teilen";
        help.Text=host?"Diesen Weg auf dem PC mit erreichbarer Domain und freigegebenem Port wählen. Den erzeugten Freigabelink am anderen PC einfügen.":"Diesen Weg auf dem zweiten PC wählen. Ein Freigabelink aus dem Assistenten des Hosts enthält den Zugang. Die Serveradresse allein genügt dafür nicht. Dieser PC braucht keine eigene Portfreigabe.";
    }
    private async Task LoadChoices()
    {
        var before=selections.ToDictionary(p=>p.Key,p=>p.Value.IsChecked==true);selections.Clear();sourceList.Children.Clear();
        foreach(var choice in await server.PcShareChoicesAsync(lifetime.Token)){var box=new CheckBox{Content=choice.Label,IsChecked=before.TryGetValue(choice.Key,out var value)?value:choice.Suggested};selections[choice.Key]=box;sourceList.Children.Add(box);}
    }
    private async Task Work(Func<Task> action)
    {
        if(busy||closed)return;busy=true;test.IsEnabled=finish.IsEnabled=role.IsEnabled=false;
        try{await action();}catch(OperationCanceledException){}catch(Exception ex){if(!closed)status.Text=ex.Message;}finally{busy=false;if(!closed)test.IsEnabled=finish.IsEnabled=role.IsEnabled=true;}
    }
}
