using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Cratebase.Core.Models;
using Cratebase.Server;
namespace Cratebase.App.Desktop.Views;
public sealed partial class CollaborationWindow
{
    private readonly StackPanel accessPanel=new(){Spacing=5};
    private readonly Dictionary<string,AccessRow> accessRows=new();
    private readonly StackPanel returnAccessPanel=new(){Spacing=5};
    private readonly Dictionary<string,AccessRow> returnAccessRows=new();
    private Dictionary<long,string> grantNames=[];
    private string GrantScopeName(CollabGrant grant)=>grant.Source is {Kind:LibraryTargetKind.Directory} folder?"Musikordner · "+folder.Path:grant.Source?.Name??grantNames.GetValueOrDefault(grant.RootId,grant.RootId==0?"Gesamte Collection (ältere Freigabe)":"Collection");
    private Control BuildGrantRights()
    {
        var recipient=new TextBox{Name="ExistingInvitationLabel",PlaceholderText="Name / Empfänger dieser Einladung",Width=250};var links=new CheckBox{Content="Links auf Host herunterladen und einreihen erlauben"};var libraryTags=new CheckBox{Content="Tags in Hauptbibliothek übernehmen erlauben"};var stream=new CheckBox{Content="Streamen"};var copy=new CheckBox{Content="Kopieren"};var edit=new CheckBox{Content="Gemeinsame Playlisten bearbeiten"};var listen=new CheckBox{Content="Gemeinsam hören"};
        grants.SelectionChanged+=(_,_)=>{if(grants.SelectedItem is not CollabGrant grant)return;recipient.Text=grant.Label;stream.IsChecked=grant.Rights.Stream;copy.IsChecked=grant.Rights.Download;edit.IsChecked=grant.Rights.EditPlaylists;listen.IsChecked=grant.Rights.ListenTogether;libraryTags.IsChecked=grant.Rights.ApplyLibraryTags;links.IsChecked=grant.Rights.QueueLinks;};
        return new Expander{Header="Berechtigungen der ausgewählten Einladung",Content=Line(recipient,stream,copy,edit,listen,libraryTags,links,Do("Zugriffsrechte speichern",async()=>
        {if(grants.SelectedItem is not CollabGrant grant)throw new ArgumentException("Einladung auswählen.");await store.UpdateRightsAsync(grant.Id,new(stream.IsChecked==true,copy.IsChecked==true,edit.IsChecked==true,listen.IsChecked==true,libraryTags.IsChecked==true,links.IsChecked==true),Token,label:recipient.Text);await Reload();status.Text="Änderungen gespeichert. Bestehender Einladungslink bleibt gültig; kein neuer Zugang erstellt.";}),Do("Vorhandene Tags dieser Einladung in Hauptbibliothek übernehmen",async()=>{if(grants.SelectedItem is not CollabGrant grant)throw new ArgumentException("Einladung auswählen.");var count=await store.ApplyGrantReviewsAsync(grant.Id,Token);await changed();status.Text=count+" Track-Bewertungen in die Hauptbibliothek übernommen.";})),IsExpanded=false};
    }
    private sealed class AccessRow(LibraryTarget source,string label)
    {
        public LibraryTarget Source=source;
        public CheckBox Selected=new(){Content=label,HorizontalAlignment=HorizontalAlignment.Stretch};
        public CheckBox Stream=new(){Content="Streamen",IsChecked=true,IsEnabled=false};
        public CheckBox Download=new(){Content="Kopieren",IsEnabled=false};
    }
    private Control BuildAccess()
    {
        var panel=Stack();panel.Margin=new Thickness(0);panel.Children.Add(new TextBlock{Text="Zusätzlicher Zugriff für diesen Freund · je Quelle eigene Rechte",FontWeight=Avalonia.Media.FontWeight.SemiBold});
        panel.Children.Add(new TextBlock{Text="Nur angehakte Quellen werden freigegeben. Ansehen ist die Grundlage; Streamen und Kopieren wählst du pro Quelle. Einzelne Playlisten erscheinen hier nicht. Die Ordneransicht zeigt in Cratebase erfasste Musikdateien.",TextWrapping=Avalonia.Media.TextWrapping.Wrap});
        panel.Children.Add(accessPanel);panel.Children.Add(Line(Do("Musikordner / Unterordner hinzufügen",async()=>
        {
            var folder=(await StorageProvider.OpenFolderPickerAsync(new(){Title="Diesen Musikordner zum Freigeben auswählen",AllowMultiple=false})).FirstOrDefault()?.TryGetLocalPath();
            if(folder==null)return;await store.ChangeAsync(s=>{if(!s.AccessFolders.Contains(folder,StringComparer.OrdinalIgnoreCase))s.AccessFolders.Add(folder);},Token);await RefreshAccessRows(await store.ReadAsync(Token));
        })));
        return panel;
    }
    private Control BuildReturnAccess()
    {
        var panel=Stack();panel.Children.Add(new TextBlock{Text="Nur angehakte Quellen deines PCs werden zurückfreigegeben. Traktor Collection enthält auch die importierten Traktor-Playlists. Einzelne Playlist-Ordner, etwa die importierte VirtualDJ-Library, sind zusätzlich separat wählbar.",TextWrapping=Avalonia.Media.TextWrapping.Wrap});panel.Children.Add(returnAccessPanel);
        panel.Children.Add(Do("Musikordner / Unterordner hinzufügen",async()=>
        {
            var folder=(await StorageProvider.OpenFolderPickerAsync(new(){Title="Eigenen Musikordner zum Zurückfreigeben auswählen",AllowMultiple=false})).FirstOrDefault()?.TryGetLocalPath();
            if(folder==null)return;await store.ChangeAsync(s=>{if(!s.AccessFolders.Contains(folder,StringComparer.OrdinalIgnoreCase))s.AccessFolders.Add(folder);},Token);await RefreshAccessRows(await store.ReadAsync(Token));
        }));
        panel.Children.Add(Do("Eigene Quellen an verbundenen PC freigeben",ShareBack));
        return new Expander{Header="Eigene Quellen zurückfreigeben · Ordner & Playlisten",Content=panel,IsExpanded=false,HorizontalAlignment=HorizontalAlignment.Stretch};
    }
    private async Task ShareBack()
    {
        if(peer==null||prepareSharing==null)throw new ArgumentException("Zuerst die gemeinsame Verbindung auswählen.");
        if(!returnAccessRows.Values.Any(r=>r.Selected.IsChecked==true))throw new ArgumentException("Mindestens eine eigene Quelle anhaken.");
        var state=await store.ReadAsync(Token);var mirror=state.Mirrors.FirstOrDefault(m=>m.PeerId==peer.Id)??throw new ArgumentException("Bitte die Verbindung zur Shared Collection auswählen, keine einzelne Lesefreigabe.");
        var collection=state.Collections.First(c=>c.Id==mirror.CollectionId);var host=prepareReverseSharing!=null?await prepareReverseSharing(peer,Token):await prepareSharing(Token);
        var access=await CreateAccessInvitations(host.Addresses,null,"Rückfreigabe · "+peer.Name,DateTime.UtcNow.AddDays(90),returnAccessRows.Values);
        await client.ConnectSharedAsync(peer,new(peer.Address,peer.Key,Encrypted:true,SharedId:collection.Id,SharedName:collection.Name,GranularAccess:true),host,ct:Token,reciprocalAccess:access);
        await changed();status.Text="Eigene Quellen übermittelt. Der andere PC zeigt sie unter Freigaben an. Beide PCs müssen online sein; der Rückkanal läuft über den erreichbaren Host.";
    }
    private async Task RefreshAccessRows(CollabState state)
    {
        var definitions=new List<(LibraryTarget Source,string Label)>{(new(LibraryTargetKind.PersonalCollection,"Persönliche Collection"),"Persönliche Collection · von mir getaggte Songs"),(new(LibraryTargetKind.TraktorCollection,"Traktor Collection"),"Traktor Collection"),(new(LibraryTargetKind.ClubCollection,"Cratebase Club Collection"),"Cratebase Club Collection · Club-tauglich markierte Titel")};
        foreach(var collection in state.Collections)definitions.Add((new(LibraryTargetKind.PlaylistFolder,collection.Name,collection.RootId),"Collection · "+collection.Name));
        foreach(var group in (await playlists.GetAllNodesAsync(Token)).Where(n=>n.ParentId==null&&n.NodeType==PlaylistNodeType.Folder))
            if(!definitions.Any(d=>d.Source.PlaylistId==group.Id))definitions.Add((new(LibraryTargetKind.PlaylistFolder,group.Name,group.Id),"Playlist-Ordner · "+group.Name+" · inklusive Unterplaylists"));
        var indexed=(await localRoots.GetAllAsync(Token)).Where(r=>!r.SessionCache&&!LibraryServer.IsVolumeRoot(r.Path)).Select(r=>Path.GetFullPath(r.Path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var paths=indexed.Where(path=>!indexed.Any(parent=>!parent.Equals(path,StringComparison.OrdinalIgnoreCase)&&path.StartsWith(parent.TrimEnd('\\','/')+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))).Concat(state.AccessFolders.Where(p=>!LibraryServer.IsVolumeRoot(p))).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach(var path in paths)
        {var name=new DirectoryInfo(path).Name;if(string.IsNullOrWhiteSpace(name))name=path;definitions.Add((new(LibraryTargetKind.Directory,name,Path:path),"Musikordner · "+path));}
        foreach(var (targetPanel,targetRows) in new[]{(accessPanel,accessRows),(returnAccessPanel,returnAccessRows)}){
        var active=new HashSet<string>();foreach(var old in targetPanel.Children.OfType<Panel>())old.Children.Clear();targetPanel.Children.Clear();
        foreach(var (source,label) in definitions)
        {
            var key=source.Kind+":"+source.PlaylistId+":"+source.Path;active.Add(key);
            if(!targetRows.TryGetValue(key,out var row))
            {
                row=new(source,label);targetRows[key]=row;var created=row;
                row.Selected.ContentTemplate=new Avalonia.Controls.Templates.FuncDataTemplate<string>((text,_)=>new TextBlock{Text=text,TextWrapping=Avalonia.Media.TextWrapping.Wrap});
                row.Selected.IsCheckedChanged+=(_,_)=>{created.Stream.IsEnabled=created.Selected.IsChecked==true;created.Download.IsEnabled=created.Selected.IsChecked==true;};
            }
            var columns=new Grid{ColumnDefinitions=new("*,110,110"),Margin=new Thickness(0,3)};columns.Children.Add(row.Selected);Grid.SetColumn(row.Stream,1);columns.Children.Add(row.Stream);Grid.SetColumn(row.Download,2);columns.Children.Add(row.Download);targetPanel.Children.Add(columns);
        }
        foreach(var key in targetRows.Keys.Where(k=>!active.Contains(k)).ToArray())targetRows.Remove(key);
        }
    }
    private async Task<CollabInvitation[]> CreateAccessInvitations(string[] routes,string? relay,string label,DateTime expires,IEnumerable<AccessRow>? choices=null)
    {
        var selected=(choices??accessRows.Values).Where(r=>r.Selected.IsChecked==true).ToArray();if(selected.Length>8)throw new ArgumentException("Bitte maximal acht Quellen pro Einladung wählen.");
        var result=new List<CollabInvitation>();foreach(var row in selected)
        {
            var key=await store.InviteSourceAsync(row.Source,label,new(row.Stream.IsChecked==true,row.Download.IsChecked==true,false,false),expires,true,Token);
            result.Add(new(routes[0],key,relay,true,routes,row.Source.Name,GranularAccess:true));
        }
        return result.ToArray();
    }
}
