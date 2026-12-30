using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.Styling;
using Cratebase.Audio;
using Cratebase.Core.Abstractions;
using Cratebase.Core.Models;
using Cratebase.Server;
namespace Cratebase.App.Desktop.Views;

/// <summary>Capabilities and remote browsing stay separate from local track IDs.</summary>
public sealed partial class CollaborationWindow : Window
{
    private readonly Collaboration store;
    private readonly CollaborationClient client;
    private readonly IPlaylistRepository playlists;
    private readonly ITrackRepository localTracks;
    private readonly ILibraryRootRepository localRoots;
    private readonly Func<IReadOnlyList<Track>> selection;
    private readonly Func<Task> changed;
    private readonly Action pauseLibrary;
    private readonly Func<bool> serverRunning;
    private readonly Func<CollabRelaySettings,Task>? configureRelay;
    private readonly Func<string> relayStatus;
    private readonly Func<CancellationToken,Task<CollabHostInfo>>? prepareSharing;
    private readonly Func<Task>? stopSharing;
    private readonly Func<CollabConnection,CancellationToken,Task<CollabHostInfo>>? prepareReverseSharing;
    private readonly CancellationTokenSource lifetime=new();
    private CancellationTokenSource? job;
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
    private readonly ComboBox sources=new(){MinWidth=300};
    private readonly ComboBox localCollections=new(){MinWidth=280};
    private readonly ComboBox grants=new(){MinWidth=300};
    private readonly ComboBox connections=new(){MinWidth=300};
    private readonly ComboBox destinations=new(){MinWidth=230};
    private readonly ComboBox moveDestinations=new(){MinWidth=230};
    private readonly ComboBox localDestinations=new(){MinWidth=230};
    private readonly TreeView tree=new();
    private readonly ObservableCollection<CollabTrack> rows=[];
    private readonly DataGrid table;
    private readonly TextBox search=new(){PlaceholderText="In der Freigabe suchen …",Width=240};
    private readonly TextBox editName=new(){PlaceholderText="Playlist-/Gruppenname",Width=220};
    private readonly TextBlock peerStatus=new(){TextWrapping=TextWrapping.Wrap};
    private readonly TextBox audit=new(){IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap};
    private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(30)};
    private CollabConnection? peer;
    private CollabCatalog? catalog;
    private long? nodeId;
    private int offset,total;
    private bool suppress;
    private LibVlcAudioPlayer? audio;
    private HttpResponseMessage? streaming;
    private Control? peerEdits,importActions;
    private readonly ListBox pendingList=new();
    private readonly TabControl workspaceTabs=new(){Name="CollabNavigation",TabStripPlacement=Dock.Left};
    private Window? communityWindow;
    private readonly Func<string> webAddress;
    private readonly Func<bool> webAllowHttp;
    private readonly TextBox incomingInvitation=new(){PlaceholderText="Einladungslink vom Freund einfügen",Width=520};
    private Func<Task>? acceptInvitation;private bool pendingAutoListen;
    public void SetInvitation(string link){var invitation=CollabPairing.Decode(link);incomingInvitation.Text=link;workspaceTabs.SelectedIndex=1;pendingAutoListen=invitation.AutoListen;if(IsVisible&&pendingAutoListen)Dispatcher.UIThread.Post(async()=>await Run(AcceptAndListen));}
    private async Task AcceptAndListen()
    {
        if(!pendingAutoListen||acceptInvitation==null)return;pendingAutoListen=false;await acceptInvitation();
        if(peer?.Cached?.HostId==(await store.ReadAsync(Token)).HostId)
        {
            var room=await client.RoomAsync(peer,Token);
            if(!room.HostPlaybackAvailable)throw new ArgumentException("Dies ist der Host-PC. Unter Server & Weboberfläche die Hörraum-Wiedergabe über Desktop erlauben, dann erneut öffnen.");
            await client.RoomCommandAsync(peer,new("output",room.Revision,Guid.NewGuid(),OutputDevice:"desktop"),Token);
            status.Text="Hörraum läuft über den Hauptplayer. Tracks über das Kontextmenü der Library einreihen.";
        }
        else await JoinRoom();workspaceTabs.SelectedIndex=2;
    }

    private bool offline;
    private Func<CollabRelaySettings>? relayValues;
    private Action<CollabRelaySettings>? setRelayValues;
    private bool relayLoaded;
    private sealed record LocalChoice(long Id,string Name){public override string ToString()=>Name;}
    private sealed class RemoteNode(CollabNode node)
    {public CollabNode Node {get;}=node;public string Name=>Node.Name;public bool Expanded{get;set;}public List<RemoteNode> Children {get;}=[];}
    public CollaborationWindow(Collaboration store,ITrackRepository tracks,ILibraryRootRepository roots,IPlaylistRepository playlists,
        Func<IReadOnlyList<Track>> selection,Func<Task> changed,Action pauseLibrary,Func<bool> serverRunning,Func<CollabRelaySettings,Task>? configureRelay=null,Func<string>? relayStatus=null,Func<CancellationToken,Task<CollabHostInfo>>? prepareSharing=null,Func<Task>? stopSharing=null,Func<string>? webAddress=null,Func<bool>? webAllowHttp=null,Func<Task>? setupConnection=null,Func<CollabConnection,CancellationToken,Task<CollabHostInfo>>? prepareReverseSharing=null)
    {
        this.store=store;this.playlists=playlists;this.selection=selection;this.changed=changed;this.pauseLibrary=pauseLibrary;this.serverRunning=serverRunning;
        localTracks=tracks;localRoots=roots;
        this.configureRelay=configureRelay;this.relayStatus=relayStatus??(()=>"Ausgeschaltet");
        this.webAddress=webAddress??(()=>"");this.webAllowHttp=webAllowHttp??(()=>false);
        this.prepareSharing=prepareSharing;this.stopSharing=stopSharing;this.prepareReverseSharing=prepareReverseSharing;
        client=new(store,tracks,roots,playlists);Title="Collections & Collab";Width=1230;Height=850;MinWidth=850;MinHeight=560;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var layout=new Grid{RowDefinitions=new("Auto,*,Auto,Auto"),Margin=new Thickness(12),RowSpacing=8};
        var heading=Line(new TextBlock{Text="Freigaben & Zusammenarbeit",FontSize=20,FontWeight=FontWeight.SemiBold},Do("Community · Reviews & Feed",()=>{ShowReviews();return Task.CompletedTask;}));if(setupConnection!=null)heading.Children.Add(Do("PCs verbinden · Assistent",setupConnection));layout.Children.Add(heading);
        var tabs=workspaceTabs;Grid.SetRow(tabs,1);layout.Children.Add(tabs);
        table=new DataGrid{ItemsSource=rows,AutoGenerateColumns=false,IsReadOnly=true,SelectionMode=DataGridSelectionMode.Extended,CanUserResizeColumns=true};
        foreach(var c in new[]{("Artist","Artist",170d),("Titel","Title",280d),("Genre","Genre",130d),("Subgenre","SubGenre",130d),("BPM","Bpm",65d),("Key","MusicalKey",65d),("Format","Format",65d),("Bitrate","BitrateKbps",70d)})
            table.Columns.Add(new DataGridTextColumn{Header=c.Item1,Binding=new Binding(c.Item2),Width=new DataGridLength(c.Item3)});
        foreach(var flag in new[]{"Club","Extended","Intro","Banger","Chill","Trash"})
        {
            if(flag is "Trash" or "Banger")table.Columns.Add(new DataGridTemplateColumn{Header=flag,Width=new DataGridLength(75),CellTemplate=new FuncDataTemplate<CollabTrack>((track,_)=>
            {
                var note=flag=="Trash"?track?.PeerTrashNote:track?.PeerBangerNote;var checkbox=new CheckBox{IsHitTestVisible=false,IsChecked=flag=="Trash"?track?.Trash:track?.Banger,BorderThickness=new Thickness(string.IsNullOrEmpty(note)?0:2),BorderBrush=Brush.Parse(flag=="Trash"?"#EF6470":"#FFCA57"),HorizontalAlignment=HorizontalAlignment.Center};var cell=new Border{Child=checkbox,Background=Brushes.Transparent};ToolTip.SetTip(cell,note);return cell;
            })});
            else table.Columns.Add(new DataGridCheckBoxColumn{Header=flag,Binding=new Binding(flag),IsReadOnly=true,Width=new DataGridLength(75)});
        }
        table.Columns.Add(new DataGridTextColumn{Header="Bewertung",Binding=new Binding("Rating"),Width=new DataGridLength(80)});
        table.Columns.Add(new DataGridTextColumn{Header="Kommentar",Binding=new Binding("Comment"),Width=new DataGridLength(220)});
        table.Columns.Add(new DataGridTextColumn{Header="Dateistatus",Binding=new Binding("Availability"),Width=new DataGridLength(190)});
        tabs.Items.Add(new TabItem{Header="Teilen & Einladungen",FontSize=14,Content=BuildLocal()});
        tabs.Items.Add(new TabItem{Header="Freunde & Musik",FontSize=14,Content=BuildPeers()});
        tabs.Items.Add(new TabItem{Header="Gemeinsam hören",FontSize=14,Content=BuildRoom()});
        var advancedPages=Stack();advancedPages.Children.Add(new TextBlock{Text="Nur bei Bedarf: Verbindungen konfigurieren, ausstehende Änderungen prüfen oder das Protokoll öffnen.",TextWrapping=TextWrapping.Wrap});
        advancedPages.Children.Add(new Expander{Header="Verbindung & Internet",Content=new Border{Child=BuildRelay(),Height=560},HorizontalAlignment=HorizontalAlignment.Stretch});
        advancedPages.Children.Add(new Expander{Header="Offline-Änderungen & Konflikte",Content=new Border{Child=BuildPending(),Height=380},HorizontalAlignment=HorizontalAlignment.Stretch});
        advancedPages.Children.Add(new Expander{Header="Änderungsprotokoll",Content=new Border{Child=audit,Height=260},HorizontalAlignment=HorizontalAlignment.Stretch});
        tabs.Items.Add(new TabItem{Header="Erweitert",FontSize=14,Content=new ScrollViewer{Content=advancedPages}});

        var stop=new Button{Content="Auftrag abbrechen"};stop.Click+=(_,_)=>job?.Cancel();Grid.SetRow(stop,2);layout.Children.Add(stop);
        Grid.SetRow(status,3);layout.Children.Add(status);Content=layout;
        connections.ItemTemplate=new FuncDataTemplate<CollabConnection>((p,_)=>new TextBlock{Text=p==null?"":p.Name+" · "+(p.Cached?.Name??"Quelle wird geladen")});
        grants.ItemTemplate=new FuncDataTemplate<CollabGrant>((g,_)=>new TextBlock{Text=g==null?"":$"{g.Label} · {GrantScopeName(g)} · {(g.Rights.Stream?"Streamen · ":"")}{(g.Rights.Download?"Kopieren · ":"")}bis {g.ExpiresUtc.ToLocalTime():d}"});
        connections.SelectionChanged+=async(_,_)=>{if(!suppress&&job==null&&connections.SelectedItem is CollabConnection selected){StopAudio();ResetPersonalView();peer=selected;catalog=null;nodeId=null;rows.Clear();tree.ItemsSource=null;if(peerEdits!=null)peerEdits.IsEnabled=false;if(importActions!=null)importActions.IsEnabled=false;await Run(RefreshPeer);}};
        table.SelectionChanged+=async(_,_)=>{if(!suppress&&job==null&&table.SelectedItem is CollabTrack selected)await Run(()=>SelectReview(selected));};
        timer.Tick+=async(_,_)=>{if(peer!=null&&job==null)await Run(async()=>{await RefreshPeer();if(!offline&&communityWindow?.IsVisible==true)await RefreshFeed();});};
        Opened+=async(_,_)=>{await Run(Reload);timer.Start();if(pendingAutoListen)await Run(AcceptAndListen);};
        Closing+=(_,_)=>{lifetime.Cancel();communityWindow?.Close();timer.Stop();LeaveRoom();job?.Cancel();StopAudio();client.Dispose();};
    }
    private void StopAudio(){streaming?.Dispose();streaming=null;audio?.Stop();audio?.Dispose();audio=null;}
    private static StackPanel Stack()=>new(){Spacing=9,Margin=new Thickness(12)};
    private static WrapPanel Line(params Control[] controls){var row=new WrapPanel{Orientation=Orientation.Horizontal};foreach(var c in controls){c.Margin=new Thickness(3);row.Children.Add(c);}return row;}
    private Button Do(string text,Func<Task> action)
    {var b=new Button{Content=text,Margin=new Thickness(3)};b.Click+=async(_,_)=>await Run(action);return b;}
    private async Task Run(Func<Task> action)
    {
        if(job!=null)return;var current=job=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        tree.IsEnabled=false;table.IsEnabled=false;connections.IsEnabled=false;
        try{await action();}catch(OperationCanceledException){if(!lifetime.IsCancellationRequested)status.Text="Abgebrochen. Fertige lokale Übernahmen bleiben erhalten.";}
        catch(Exception ex){if(!lifetime.IsCancellationRequested)status.Text=ex.Message;}
        finally{if(ReferenceEquals(job,current))job=null;current.Dispose();tree.IsEnabled=true;table.IsEnabled=true;connections.IsEnabled=true;}
    }
    private CancellationToken Token=>job?.Token??lifetime.Token;
    private Control BuildLocal()
    {
        var page=Stack();var panel=Stack();var management=Stack();management.Children.Add(new TextBlock{Text="Zusätzliche Collections werden als Playlist-Ordner mit ihren Playlisten in der gesamten Hauptbibliothek angelegt. Tracks können mehreren Collections angehören.",TextWrapping=TextWrapping.Wrap});
        var name=new TextBox{Name="CollabNewCollectionName",PlaceholderText="Name der neuen Collection",Width=300};
        management.Children.Add(Line(name,Do("Collection anlegen",async()=>{var created=await store.CreateAsync(name.Text??"",Token);await changed();await Reload();sources.SelectedItem=sources.ItemsSource!.Cast<LocalChoice>().FirstOrDefault(c=>c.Id==created.RootId);localCollections.SelectedItem=localCollections.ItemsSource!.Cast<LocalChoice>().FirstOrDefault(c=>c.Id==created.RootId);status.Text="Collection angelegt und zum Teilen ausgewählt. Tracks über den Collection-Button oder die Playlist Eingang einsortieren.";})));
        management.Children.Add(Line(localCollections,Do("Library-Auswahl in Eingang übernehmen",async()=>
        {
            if(localCollections.SelectedItem is not LocalChoice local)throw new ArgumentException("Collection auswählen.");
            var target=(await playlists.GetAllNodesAsync(Token)).FirstOrDefault(n=>n.ParentId==local.Id&&n.NodeType==PlaylistNodeType.Playlist&&n.Name=="Eingang")??await playlists.CreateAsync("Eingang",PlaylistNodeType.Playlist,local.Id,Token);
            await playlists.AddTracksAsync(target.Id,selection().Select(t=>t.Id).ToArray(),Token);await changed();status.Text="Track-Referenzen übernommen; Audiodateien bleiben an ihrem Ort.";
        })));
        page.Children.Add(new Expander{Header="Collections verwalten / neue Collection anlegen",Content=management,IsExpanded=false});
        panel.Children.Add(new TextBlock{Text="Gemeinsame Collection und zusätzliche Zugriffe wählen, dann Einladungslink erstellen. Dein Freund nimmt ihn unter Freunde an. Die Verbindung wird automatisch übers Internet oder lokal gesucht. Keine Domain nötig.",TextWrapping=TextWrapping.Wrap});
        panel.Children.Add(new TextBlock{Text="Gemeinsame Collection · lokale Kopien auf den gekoppelten PCs",FontWeight=FontWeight.SemiBold});panel.Children.Add(sources);
        var address=new TextBox{PlaceholderText="Nur bei Bedarf: eigene Adresse statt LAN-/VPN-Automatik",Width=540};
        var label=new TextBox{PlaceholderText="Für wen? (optional)",Width=230};var days=new NumericUpDown{Minimum=1,Maximum=365,Value=90,Width=80};
        panel.Children.Add(label);
        var advanced=Stack();advanced.Children.Add(address);advanced.Children.Add(Line(new TextBlock{Text="Einladung gültig für Tage"},days));
        advanced.Children.Add(new TextBlock{Text="Die App sucht verschlüsselte Verbindungen im LAN und über Internet-P2P. Strenge Router oder Firewalls können einen TURN-Ausweichweg oder VPN erfordern. Details findest du unter Erweitert → Verbindung & Internet.",TextWrapping=TextWrapping.Wrap});
        panel.Children.Add(new Expander{Header="Erweiterte Verbindungseinstellungen (optional)",Content=advanced,IsExpanded=false});
        var queueLinks=new CheckBox{Content="Link-Downloads auf Host erlauben",IsChecked=true};var libraryTags=new CheckBox{Content="Änderungen an Tags in Hauptbibliothek erlauben"};var stream=new CheckBox{Content="Streamen",IsChecked=true,IsEnabled=false};var download=new CheckBox{Content="Gemeinsame Dateien kopieren",IsChecked=true,IsEnabled=false};var edit=new CheckBox{Content="Gemeinsame Playlisten bearbeiten",IsChecked=true};var together=new CheckBox{Content="Gemeinsam hören / Raum steuern",IsChecked=true};
        panel.Children.Add(Line(stream,download,edit,together,libraryTags,queueLinks));
        var shared=new CheckBox{Content="Gemeinsame Collection: markierte Songs auf beide PCs kopieren",IsChecked=true};panel.Children.Add(shared);
        panel.Children.Add(new TextBlock{Text="Nur diese gemeinsame Collection wird automatisch kopiert. Andere Quellen werden ausschließlich über die Auswahl darunter freigegeben. Gemeinsamer Dateispeicher: Musik / Cratebase Collection. Collections und Playlisten bleiben getrennte Datenbank-Zuordnungen.",TextWrapping=TextWrapping.Wrap});
        shared.IsCheckedChanged+=(_,_)=>{var active=shared.IsChecked==true;sources.IsEnabled=active;edit.IsEnabled=active;together.IsEnabled=active;};
        panel.Children.Add(Line(Do("Gemeinsamen Dateispeicher verschieben",async()=>
        {
            var directory=await PickDirectory();if(directory==null)return;
            var result=await store.MoveStorageAsync(directory,ct:Token);status.Text="Gemeinsamer Dateispeicher: "+result.Directory;await changed();
        })));
        panel.Children.Add(BuildAccess());
        panel.Children.Add(new TextBlock{Text=Collaboration.RightsNotice,TextWrapping=TextWrapping.Wrap});
        var rights=new CheckBox{Content="Ich habe die nötigen Rechte für diese Freigabe geprüft."};panel.Children.Add(rights);
        var invite=new TextBox{Name="CollabInvitationCode",AcceptsReturn=true,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,MinHeight=90};
        panel.Children.Add(Line(Do("Neue Einladung anlegen",async()=>
        {
            var source=sources.SelectedItem as LocalChoice;
            if(shared.IsChecked==true&&source==null)throw new ArgumentException("Gemeinsame Collection auswählen oder gemeinsame Kopien deaktivieren und unten Quellen wählen.");
            if(rights.IsChecked!=true)throw new ArgumentException("Bitte zuerst bestätigen, dass du die nötigen Rechte zum Teilen hast.");
            var relay=(await store.ReadAsync(Token)).Relay;var relayEndpoint=relay.Enabled?CollabRelayAgent.ShareAddress(relay):null;
            string[] routes;
            if(!string.IsNullOrWhiteSpace(address.Text))routes=[CollaborationClient.NormalizeAddress(address.Text,true)];
            else if(prepareSharing!=null)routes=(await prepareSharing(Token)).Addresses;
            else if(relayEndpoint!=null)routes=[relayEndpoint];
            else throw new InvalidOperationException("Automatische Freigabe ist in dieser Sitzung nicht verfügbar.");
            routes=routes.Concat(relayEndpoint==null?[]:new[]{relayEndpoint}).Distinct().Take(16).ToArray();
            if(routes.Length==0)throw new InvalidOperationException("Kein aktives Netzwerk gefunden. Bitte zuerst mit LAN oder VPN verbinden und erneut versuchen.");
            CollabCollection? sharedCollection=null;
            if(shared.IsChecked==true)
            {
                sharedCollection=await store.EnableSharedAsync(source!.Id,ct:Token);status.Text="Bereite gemeinsame Kopien im Collection-Ordner vor …";await store.NormalizeSharedAsync(Token);
            }
            var recipient=string.IsNullOrWhiteSpace(label.Text)?"Freund":label.Text;var expires=DateTime.UtcNow.AddDays((double)(days.Value??90));
            var access=await CreateAccessInvitations(routes,relayEndpoint,recipient,expires);CollabInvitation primary;
            if(sharedCollection!=null)
            {
                var key=await store.InviteAsync(sharedCollection.RootId,recipient,new(true,true,edit.IsChecked==true,together.IsChecked==true,libraryTags.IsChecked==true,queueLinks.IsChecked==true),expires,true,Token,encrypted:true);
                var title=sharedCollection.Name+" · "+Environment.MachineName;
                primary=new(routes[0],key,relayEndpoint,true,routes,title[..Math.Min(200,title.Length)],sharedCollection.Id,sharedCollection.Name,Access:access,GranularAccess:true);
            }
            else{if(access.Length==0)throw new ArgumentException("Bitte mindestens eine Quelle zum Ansehen freigeben.");primary=access[0] with{Access=access.Skip(1).ToArray()};}
            invite.Text=CollabPairing.Encode(primary);await changed();await Reload();status.Text="Einladungscode bereit. Nur die ausdrücklich ausgewählten Quellen sind freigegeben. Cratebase auf diesem PC geöffnet lassen.";
        }),Do("Einladung kopieren",async()=>{if(Clipboard!=null)await Clipboard.SetTextAsync(invite.Text??"");}),Do("Web-Einladungslink kopieren",async()=>{CollabPairing.Decode(invite.Text??"");var link=LibraryServer.WebInvitationLink(webAddress(),invite.Text??"",webAllowHttp());if(Clipboard!=null)await Clipboard.SetTextAsync(link);status.Text="Web-Link kopiert. WebUI im Server aktivieren und Adresse/Portfreigabe einrichten. Der Einladungszugang steckt im Linkfragment; Link nur an berechtigte Freunde senden.";})));
        panel.Children.Add(invite);
        var existing=Stack();existing.Children.Add(new TextBlock{Text="Bestehende Einladungen bearbeiten",FontSize=19,FontWeight=FontWeight.SemiBold});existing.Children.Add(new TextBlock{Text="Einladung bzw. Freigabequelle auswählen und unten speichern. Der bisherige Link bleibt gültig; es wird kein neuer Zugang angelegt.",TextWrapping=TextWrapping.Wrap});existing.Children.Add(grants);existing.Children.Add(BuildGrantRights());existing.Children.Add(Do("Ausgewählte Einladung widerrufen",async()=>{if(grants.SelectedItem is CollabGrant grant){await store.RevokeAsync(grant.Id,Token);await Reload();status.Text="Einladung widerrufen. Neue Zugriffe werden abgewiesen; bereits übernommene Dateien bleiben beim Empfänger.";}}));page.Children.Add(existing);
        page.Children.Add(new Expander{Header="Neue Einladung anlegen · zusätzlicher Zugang",IsExpanded=false,Content=panel});
        panel.Children.Add(Line(Do("Direkte Freigaben ausschalten",async()=>{if(stopSharing!=null)await stopSharing();status.Text="Direkte LAN-/VPN-Freigaben ausgeschaltet. Neue Einladungscodes aktivieren sie wieder. Einen optionalen Relay separat deaktivieren.";})));
        panel.Children.Add(new TextBlock{Text="Direkt über LAN/VPN ohne VPS verbinden oder optional eigenen Relay nutzen. Neue Einladungen verschlüsseln Metadaten und Audio zusätzlich zwischen den Teilnehmern. LAN und Internet-P2P werden automatisch versucht; ein eigener Domain-Relay ist der Ausweichweg für blockierte Direktverbindungen.",TextWrapping=TextWrapping.Wrap});
        return new ScrollViewer{Content=page};
    }
    private Control BuildPeers()
    {
        var layout=new Grid{RowDefinitions=new("Auto,Auto,*,Auto,Auto"),RowSpacing=8,Margin=new Thickness(10)};
        var tools=Stack();tools.Margin=new Thickness(0);
        var name=new TextBox{PlaceholderText="Eigener Anzeigename (optional)",Width=220};var invitation=incomingInvitation;
        string? receiveDirectory=null;
        var http=new CheckBox{Content="Alte unverschlüsselte HTTP-Einladungen erlauben (nur im vertrauten VPN/LAN)"};
        tools.Children.Add(new TextBlock{Text="Einladungslink einfügen und annehmen. Cratebase sucht automatisch eine verschlüsselte Internet- oder lokale Verbindung.",TextWrapping=TextWrapping.Wrap});
        acceptInvitation=async()=>
        {
            var parsed=CollabPairing.Decode(invitation.Text??"");
            var connected=await client.ConnectAsync(name.Text??"",parsed,http.IsChecked==true||parsed.AutoListen&&new Uri(parsed.Address).Scheme=="http",Token);
            if(parsed.SharedId!=null)
            {
                if(prepareSharing==null)throw new InvalidOperationException("Für gemeinsame Kopien wird die automatische Gegenverbindung benötigt.");
                status.Text="Verbinde gemeinsame Collection und schreibgeschützte Libraries …";
                var host=prepareReverseSharing!=null?await prepareReverseSharing(connected,Token):await prepareSharing(Token);var returnAccess=await CreateAccessInvitations(host.Addresses,null,"Rückfreigabe",DateTime.UtcNow.AddDays(90),returnAccessRows.Values);
                await client.ConnectSharedAsync(connected,parsed with{GranularAccess=true},host,receiveDirectory,Token,returnAccess.Length==0?null:returnAccess);await changed();
            }
            else await client.ConnectLibraryAsync(connected,parsed,Token);
            LeaveRoom();StopAudio();ResetPersonalView();peer=connected;catalog=null;nodeId=null;rows.Clear();tree.ItemsSource=null;await Reload();await RefreshPeer();
        };
        tools.Children.Add(Line(invitation,Do("Einladung annehmen",acceptInvitation)));
        tools.Children.Add(new Expander{Header="Optionale Einstellungen / gemeinsamer Dateispeicher",Content=Line(name,http,Do("Gemeinsamen Dateispeicher verschieben",async()=>{var chosen=await PickDirectory();if(chosen==null)return;var moved=await store.MoveStorageAsync(chosen,ct:Token);receiveDirectory=moved.Directory;status.Text="Gemeinsamer Dateispeicher: "+moved.Directory;})),IsExpanded=false});
        tools.Children.Add(Line(connections,Do("Aktualisieren",RefreshPeer),Do("Verbindung entfernen",async()=>
        {
            if(peer==null)return;var id=peer.Id;LeaveRoom();StopAudio();ResetPersonalView();await store.ChangeAsync(s=>s.Connections.RemoveAll(p=>p.Id==id),Token);peer=null;catalog=null;rows.Clear();tree.ItemsSource=null;await Reload();
        }),search,Do("Suchen",async()=>{offset=0;await Page();})));
        tools.Children.Add(BuildReturnAccess());
        tools.Children.Add(BuildTagSelector());
        tools.Children.Add(peerSharedTargets);
        layout.Children.Add(tools);Grid.SetRow(peerStatus,1);layout.Children.Add(peerStatus);
        var browser=new Grid{ColumnDefinitions=new("250,*"),ColumnSpacing=8};
        tree.ItemTemplate=new FuncTreeDataTemplate<RemoteNode>((n,_)=>new TextBlock{Text=n?.Name},n=>n.Children);
        tree.Styles.Add(new Style(s=>s.OfType<TreeViewItem>()){Setters={new Setter(TreeViewItem.IsExpandedProperty,new Binding(nameof(RemoteNode.Expanded)){Mode=BindingMode.TwoWay})}});
        tree.SelectionChanged+=async(_,_)=>{if(!suppress&&tree.SelectedItem is RemoteNode selected){nodeId=selected.Node.Id;offset=0;await Run(Page);}};
        browser.Children.Add(tree);Grid.SetColumn(table,1);browser.Children.Add(table);Grid.SetRow(browser,2);layout.Children.Add(browser);
        var bitrate=new ComboBox{ItemsSource=new[]{96,160,256,320},SelectedItem=160,Width=90};
        var player=Line(Do("Vorherige Seite",async()=>{offset=Math.Max(0,offset-200);await Page();}),Do("Nächste Seite",async()=>{if(offset+200<total)offset+=200;await Page();}),new TextBlock{Text="kbit/s"},bitrate,
            Do("Stream vorhören",async()=>
            {
                if(peer==null||table.SelectedItem is not CollabTrack track)return;
                LeaveRoom();StopAudio();
                var response=await client.StreamAsync(peer,track.Id,(int)(bitrate.SelectedItem??160),Token);
                try {var input=await response.Content.ReadAsStreamAsync(Token);pauseLibrary();audio=new LibVlcAudioPlayer();audio.LoadStream(new CollabPlaybackStream(input,lifetime.Token,response.Content.Headers.ContentLength??long.MaxValue));audio.Volume=.8f;audio.Play();streaming=response;status.Text="Stream: "+track.Artist+" – "+track.Title;}
                catch{response.Dispose();throw;}
            }),Do("Play/Pause",()=>{if(audio?.State==PlaybackState.Playing)audio.Pause();else audio?.Play();return Task.CompletedTask;}),Do("Stopp",()=>{StopAudio();return Task.CompletedTask;}));
        var actions=Stack();actions.Margin=new Thickness(0);actions.Children.Add(player);
        actions.Children.Add(Line(downloadFolder,Do("Dateispeicher verschieben",ChooseDownloadFolder)));
        importActions=Line(localDestinations,Do("Gewählte Tracks lokal übernehmen",ImportSelected),Do("In Club Collection übernehmen",ImportClub),Do("Diesen Teilbaum als eigene Collection übernehmen",ImportTree));importActions.IsEnabled=false;actions.Children.Add(importActions);
        Grid.SetRow(actions,3);layout.Children.Add(actions);
        var edits=Stack();peerEdits=edits;edits.IsEnabled=false;edits.Margin=new Thickness(0);
        edits.Children.Add(Line(editName,Do("Neue Playlist",()=>Edit(new("create",ParentId:nodeId,Name:editName.Text))),Do("Neue Gruppe",()=>Edit(new("create",ParentId:nodeId,Name:editName.Text,Folder:true))),Do("Umbenennen",()=>Edit(new("rename",Id:nodeId,Name:editName.Text)))));
        edits.Children.Add(Line(destinations,Do("Tracks zur Zielplaylist",()=>Edit(new("add",Id:(destinations.SelectedItem as CollabNode)?.Id,TrackIds:table.SelectedItems.OfType<CollabTrack>().Select(t=>t.Id).ToArray()))),Do("Tracks aus dieser Playlist entfernen",()=>Edit(new("remove",Id:nodeId,TrackIds:table.SelectedItems.OfType<CollabTrack>().Select(t=>t.Id).ToArray())))));
        destinations.ItemTemplate=new FuncDataTemplate<CollabNode>((n,_)=>new TextBlock{Text=n==null?"":$"{n.Name} [#{n.Id}]"});
        moveDestinations.ItemTemplate=new FuncDataTemplate<CollabNode>((n,_)=>new TextBlock{Text=n==null?"":$"{n.Name} [#{n.Id}]"});
        edits.Children.Add(Line(moveDestinations,Do("Playlist/Gruppe hierhin verschieben",()=>Edit(new("move",Id:nodeId,ParentId:(moveDestinations.SelectedItem as CollabNode)?.Id)))));
        var confirmDelete=new CheckBox{Content="Löschen bestätigen"};
        edits.Children.Add(Line(confirmDelete,Do("Playlist/Gruppe löschen",async()=>{if(confirmDelete.IsChecked!=true)throw new ArgumentException("Löschen zuerst bestätigen.");await Edit(new("delete",Id:nodeId));confirmDelete.IsChecked=false;})));
        var editPanel=new Expander{Header="Gemeinsame Playlisten bearbeiten",Content=edits,IsExpanded=false,HorizontalAlignment=HorizontalAlignment.Stretch};Grid.SetRow(editPanel,4);layout.Children.Add(editPanel);return layout;
    }
    private Control BuildPending()
    {
        var panel=new Grid{RowDefinitions=new("Auto,*,Auto,Auto"),RowSpacing=10,Margin=new Thickness(12)};
        panel.Children.Add(new TextBlock{Text="Freigabe im Freunde-Tab wählen. Offline-Änderungen bleiben gespeichert und werden beim Wiederverbinden geprüft. Konflikte werden niemals automatisch überschrieben.",TextWrapping=TextWrapping.Wrap});
        pendingList.ItemTemplate=new FuncDataTemplate<CollabPending>((p,_)=>new TextBlock{Text=p==null?"":$"{p.CreatedUtc.ToLocalTime():g} · {p.Edit.Action} {p.Edit.Name} · {p.Status}\n{p.Error}",TextWrapping=TextWrapping.Wrap});Grid.SetRow(pendingList,1);panel.Children.Add(pendingList);
        var name=new TextBox{PlaceholderText="Optional neuer Name für eine Erstellung/Umbenennung",Width=400};var reviewed=new CheckBox{Content="Aktuellen Stand geprüft"};
        var review=Line(name,reviewed);Grid.SetRow(review,2);panel.Children.Add(review);
        var actions=Line(Do("Synchronisieren",RefreshPeer),Do("Änderung verwerfen",async()=>
        {if(peer!=null&&pendingList.SelectedItem is CollabPending p){await client.DiscardAsync(peer,p,Token);await RenderCached();RefreshPending();status.Text="Vorgemerkte Änderung verworfen.";}}),Do("Konflikt neu vormerken",async()=>
        {
            if(peer==null||pendingList.SelectedItem is not CollabPending p)return;
            if(reviewed.IsChecked!=true)throw new ArgumentException("Bitte aktuellen Stand prüfen und bestätigen.");
            await client.RebaseAsync(peer,p,name.Text,Token);reviewed.IsChecked=false;await RenderCached();RefreshPending();status.Text="Neu vorgemerkt. Bei der nächsten Verbindung wird der aktuelle Stand erneut geprüft.";
        }));Grid.SetRow(actions,3);panel.Children.Add(actions);return panel;
    }
    private Control BuildRelay()
    {
        var panel=Stack();panel.Children.Add(BuildInternet());panel.Children.Add(new TextBlock{Text="Optional für Selbsthosting: eigener HTTPS-Relay. Dies ist zusätzlich zur automatischen Internet-Verbindung; für den normalen Link nicht erforderlich. Neue verschlüsselte Einladungen schützen Audio, Metadaten und Reviews auch vor dem Relay.",TextWrapping=TextWrapping.Wrap});
        var enabled=new CheckBox{Content="Ausgehende Relay-Verbindung aktivieren"};var address=new TextBox{PlaceholderText="https://relay.example:8785"};
        var device=new TextBox{PlaceholderText="Geräte-ID aus --add-device"};var key=new TextBox{PlaceholderText="Separater Relay-Geräteschlüssel",PasswordChar='●'};
        var allow=new CheckBox{Content="HTTP nur für vertrautes LAN/VPN bewusst erlauben"};var workers=new NumericUpDown{Minimum=1,Maximum=8,Value=4};var endpoint=new TextBox{IsReadOnly=true};var current=new TextBlock();
        foreach(var c in new Control[]{enabled,address,device,key,allow,new TextBlock{Text="Parallele Verbindungen"},workers,new TextBlock{Text="Freigabeadresse für Einladungen"},endpoint,current})panel.Children.Add(c);
        relayValues=()=>new(enabled.IsChecked==true,address.Text??"",Guid.TryParse(device.Text,out var id)?id:Guid.Empty,key.Text??"",allow.IsChecked==true,(int)(workers.Value??4));
        setRelayValues=s=>{enabled.IsChecked=s.Enabled;address.Text=s.Address;device.Text=s.DeviceId==Guid.Empty?"":s.DeviceId.ToString();key.Text=s.DeviceKey;allow.IsChecked=s.AllowHttp;workers.Value=s.Workers;if(s.DeviceId!=Guid.Empty&&s.Address.Length>0)endpoint.Text=CollabRelayAgent.ShareAddress(s);};
        panel.Children.Add(Line(Do("Speichern / verbinden",async()=>
        {
            if(configureRelay==null)throw new InvalidOperationException("Relay-Konfiguration in dieser Sitzung nicht verfügbar.");
            var values=relayValues();await configureRelay(values);endpoint.Text=values.Enabled?CollabRelayAgent.ShareAddress(values):"";current.Text=relayStatus();status.Text="Relay-Einstellungen gespeichert. Zum Freigeben diese Adresse im Einladungsdialog verwenden.";
        }),Do("Status prüfen",()=>{current.Text=relayStatus();return Task.CompletedTask;}),Do("Freigabeadresse kopieren",async()=>{if(Clipboard!=null)await Clipboard.SetTextAsync(endpoint.Text??"");})));
        panel.Children.Add(new TextBlock{Text="Zentraler Domain-Host: Nur dort einen eingehenden HTTPS-Port bereitstellen. Andere PCs verbinden sich ausgehend und benötigen keine eigene Portfreigabe. Relay starten: start-collab-relay.bat. Neues Gerät am Relay anlegen: start-collab-relay.bat --add-device Name. Für getrennte Geräte jeweils eigene Geräte-Zugangsdaten verwenden. Der Einladungs-Schlüssel bleibt davon getrennt.",TextWrapping=TextWrapping.Wrap});return new ScrollViewer{Content=panel};
    }
    private void RefreshPending(){pendingList.ItemsSource=peer==null?Array.Empty<CollabPending>():client.Pending(peer).Where(p=>p.Status is "pending" or "conflict").ToArray();}
    private async Task Reload()
    {
        var state=await store.ReadAsync(Token);var nodes=await playlists.GetAllNodesAsync(Token);
        grantNames=nodes.ToDictionary(n=>n.Id,n=>n.Name);
        if(!internetLoaded){setInternetValues?.Invoke(state);internetLoaded=true;}
        await RefreshAccessRows(state);
        FillSharedTargets(state);
        downloadFolder.Text=state.CollectionStorageDirectory??Collaboration.DefaultCollectionDirectory("");
        if(!relayLoaded){setRelayValues?.Invoke(state.Relay);relayLoaded=true;}RefreshPending();
        suppress=true;try
        {
            var selectedSource=(sources.SelectedItem as LocalChoice)?.Id;var selectedCollection=(localCollections.SelectedItem as LocalChoice)?.Id;
            var local=nodes.Select(n=>new LocalChoice(n.Id,$"{n.Name} [#{n.Id}]")).ToArray();
            var own=state.Collections.Where(c=>nodes.Any(n=>n.Id==c.RootId)).Select(c=>new LocalChoice(c.RootId,nodes.First(n=>n.Id==c.RootId).Name)).ToArray();localCollections.ItemsSource=own;localCollections.SelectedItem=own.FirstOrDefault(c=>c.Id==selectedCollection)??own.FirstOrDefault();
            sources.ItemsSource=own;sources.SelectedItem=own.FirstOrDefault(c=>c.Id==selectedSource)??own.FirstOrDefault();
            localDestinations.ItemsSource=local.Where(c=>nodes.Any(n=>n.Id==c.Id&&n.NodeType==PlaylistNodeType.Playlist)).ToArray();localDestinations.SelectedIndex=localDestinations.ItemCount>0?0:-1;
            var selectedGrant=(grants.SelectedItem as CollabGrant)?.Id;grants.ItemsSource=state.Grants;grants.SelectedItem=state.Grants.FirstOrDefault(g=>g.Id==selectedGrant)??state.Grants.FirstOrDefault();
            var allPeers=state.Connections.Concat(store.AvailableSessionPeers).DistinctBy(p=>p.Id).ToArray();connections.ItemsSource=allPeers;connections.SelectedItem=allPeers.FirstOrDefault(p=>p.Id==peer?.Id);if(connections.SelectedItem is CollabConnection updated)peer=updated;
            audit.Text=string.Join(Environment.NewLine,state.Audit.AsEnumerable().Reverse().Select(e=>$"{e.At.ToLocalTime():g} · {e.Actor} · {e.Action} · #{e.NodeId}"));
        }finally{suppress=false;}
    }
    private async Task RefreshPeer()
    {
        if(peer==null)return;
        if(client.CachedCatalog(peer) is {} available){offline=true;await RenderCached();}
        try{await client.ReconcileAsync(peer,new Progress<string>(text=>status.Text="Synchronisierung: "+text),Token);await client.SyncMirrorsAsync(peer,Token);await client.FlushReviewsAsync(peer,Token);await client.RefreshSharedReviewsAsync(peer,Token);offline=false;}
        catch(Exception ex) when(ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {if(Token.IsCancellationRequested)throw;if(client.CachedCatalog(peer)==null)throw;offline=true;status.Text="Peer nicht erreichbar / Zugriff nicht möglich. Offline-Katalog: "+ex.Message;}
        await RenderCached();RefreshPending();
    }
    private async Task RenderCached()
    {
        if(peer==null||client.CachedCatalog(peer) is not {} updated)return;
        var same=catalog?.Revision==updated.Revision&&catalog.HostId==updated.HostId&&catalog.RootId==updated.RootId;
        same&=catalog?.Nodes.SequenceEqual(updated.Nodes)==true;
        catalog=updated;
        if(peerEdits!=null)peerEdits.IsEnabled=catalog.Rights.EditPlaylists;
        if(importActions!=null)importActions.IsEnabled=catalog.Rights.Download&&!offline;
        if(!same)
        {
        suppress=true;try
        {
            var map=catalog.Nodes.ToDictionary(n=>n.Id,n=>new RemoteNode(n));var top=new List<RemoteNode>();
            if(map.TryGetValue(catalog.RootId,out var rootNode))rootNode.Expanded=true;
            foreach(var n in catalog.Nodes)if(n.ParentId is {} parent&&map.TryGetValue(parent,out var p))p.Children.Add(map[n.Id]);else top.Add(map[n.Id]);
            tree.ItemsSource=top;destinations.ItemsSource=catalog.Nodes.Where(n=>!n.Folder).ToArray();destinations.SelectedIndex=destinations.ItemCount>0?0:-1;
            moveDestinations.ItemsSource=catalog.Nodes.Where(n=>n.Folder).ToArray();moveDestinations.SelectedIndex=moveDestinations.ItemCount>0?0:-1;
            if(!catalog.Nodes.Any(n=>n.Id==nodeId))nodeId=catalog.RootId;
        }finally{suppress=false;}
        }
        static string Yes(bool value)=>value?"ja":"nein";
        peerStatus.Text=$"{peer.Name} · {catalog.Name} · {(offline?"Offline-Katalog":"Verbunden")} · Stream: {Yes(catalog.Rights.Stream)} · Übernahme: {Yes(catalog.Rights.Download)} · Bearbeiten: {Yes(catalog.Rights.EditPlaylists)} · {client.Pending(peer).Count(p=>p.Status=="pending")} vorgemerkt / {client.Pending(peer).Count(p=>p.Status=="conflict")} Konflikte";
        if((await store.ReadAsync(Token)).MirrorErrors.TryGetValue(peer.Id,out var copyError))peerStatus.Text+=" · "+copyError;
        if((await store.ReadAsync(Token)).MirrorErrors.TryGetValue(Guid.Empty,out var localCopyError))peerStatus.Text+=" · "+localCopyError;
        await Page();
    }
    private async Task Page()
    {
        if(peer==null||nodeId==null||catalog==null)return;var selected=table.SelectedItems.OfType<CollabTrack>().Select(t=>t.Id).ToHashSet();var local=await store.ReadAsync(Token);
        var prefix=catalog.HostId.ToString("N")+":";var own=local.PersonalTags.Where(p=>p.Key.StartsWith(prefix,StringComparison.Ordinal)).ToArray();var list=personalListFilter.SelectedItem as string;
        var ids=list!=null&&list!="Alle Tracks"?own.Where(p=>p.Value.Lists?.Contains(list)==true).Select(p=>long.Parse(p.Key[prefix.Length..])).ToArray():null;
        var result=client.CachedPage(peer,nodeId.Value,offset,search.Text,ids);rawRows=result.Tracks.ToDictionary(t=>t.Id);await client.RefreshLocalTagsAsync(local,catalog.HostId,result.Tracks.Select(t=>t.Id).ToArray(),Token);suppress=true;
        try{personalListFilter.ItemsSource=new[]{"Alle Tracks"}.Concat(own.SelectMany(p=>p.Value.Lists??[]).Distinct().Order()).ToArray();personalListFilter.SelectedItem=list??"Alle Tracks";rows.Clear();foreach(var track in result.Tracks){var view=SelectedTags(track,local);rows.Add(view);if(selected.Contains(track.Id))table.SelectedItems.Add(view);}}finally{suppress=false;}total=result.Total;
        status.Text=$"{total:N0} Tracks · Seite {offset/200+1} · {(offline?"Offline-Katalog; Änderungen werden vorgemerkt":"Synchronisierter Katalog")}.";await Task.CompletedTask;
    }
    private async Task Edit(CollabEdit edit)
    {
        if(peer==null||catalog==null)return;
        var chosen=edit.Action=="add"?table.SelectedItems.OfType<CollabTrack>().Where(t=>edit.TrackIds?.Contains(t.Id)==true).ToArray():[];
        await client.QueueAsync(peer,edit,Token);
        foreach(var track in chosen)
        {
            var selectedTags=await SelectImportTags(rawRows.GetValueOrDefault(track.Id)??track);
            var state=await store.ReadAsync(Token);var existing=state.PersonalTags.GetValueOrDefault(Collaboration.TrackIdentity(catalog.HostId,track.Id));
            var tags=new CollabPersonalTags(selectedTags.Club,selectedTags.Extended,selectedTags.Intro,selectedTags.Trash,selectedTags.Genre,selectedTags.SubGenre,selectedTags.Comment,selectedTags.Rating,existing?.Lists,existing?.Review);
            await client.SavePersonalAsync(catalog.HostId,selectedTags,tags,Token,peer);
            // Playlist membership references the owner's audio. Copy selected tags as our
            // authored review instead of overwriting the owner's global metadata.
            if(!offline)await client.PublishReviewAsync(peer,track.Id,tags with{Review=null,Lists=null},Token);
        }
        if(!offline)await RefreshPeer();else await RenderCached();await Reload();RefreshPending();status.Text=offline?"Änderung offline vorgemerkt. Gewählte Tags sind persönlich gespeichert; Veröffentlichung bei Bedarf unter Reviews & Feed.":"Änderung geprüft; übernommene Tags bleiben deinem Autor zugeordnet. Offene Vorgänge stehen unter Offline-Änderungen.";
    }
    private async Task<string?> PickDirectory()
    {return (await StorageProvider.OpenFolderPickerAsync(new(){Title="Zielordner für freigegebene Originaldateien",AllowMultiple=false})).FirstOrDefault()?.TryGetLocalPath();}
    private async Task ImportSelected()
    {
        if(peer==null||catalog==null)return;if(localDestinations.SelectedItem is not LocalChoice destination)throw new ArgumentException("Lokale Zielplaylist auswählen.");
        var selected=table.SelectedItems.OfType<CollabTrack>().ToArray();if(selected.Length==0)return;var directory=await DownloadDirectory();if(directory==null)return;
        var count=0;foreach(var remote in selected){status.Text=$"Übernahme {++count}/{selected.Length}: {remote.Title}";var chosen=await SelectImportTags(rawRows.GetValueOrDefault(remote.Id)??remote);var local=await client.ImportTrackAsync(peer,catalog,chosen,directory,Token,applySelectedTags:true);await playlists.AddTracksAsync(destination.Id,[local.Id],Token);await ShareCollectionActivity(remote,destination.Name);}
        await changed();status.Text=$"{count} Tracks mit der gewählten Tag-Ansicht übernommen.";
    }
    private async Task ImportTree()
    {
        if(peer==null||catalog==null||nodeId==null)return;var directory=await DownloadDirectory();if(directory==null)return;
        var collection=await client.ImportTreeAsync(peer,catalog,nodeId.Value,directory,new Progress<string>(text=>status.Text="Übernahme: "+text),Token,SelectImportTags,t=>ShareCollectionActivity(t,"Collection-Übernahme"));
        var nml=Path.Combine(directory,$"Cratebase-Collab-{collection.Id:N}.nml");await new Cratebase.Import.TraktorNmlWriter(localTracks,localRoots,playlists).ExportCollectionAsync(nml,collection.RootId,Token);
        await changed();await Reload();status.Text="Teilbaum mit gewählten Tags übernommen; separate NML im Zielordner: "+nml;
    }
}
