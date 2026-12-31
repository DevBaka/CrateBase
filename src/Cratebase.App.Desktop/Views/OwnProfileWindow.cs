using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Input.Platform;
using Cratebase.Server;

namespace Cratebase.App.Desktop.Views;

public sealed class OwnProfileWindow:Window
{
    private readonly CancellationTokenSource lifetime=new();
    public static bool NamesSuggestOwnDevice(string first,string second)
    {
        static string UserPart(string name)=>name.Trim().Split(['-','_',' '],StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()??"";
        var a=UserPart(first);var b=UserPart(second);return a.Length>=3&&string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    }
    private sealed record Choice(CollabConnection Peer){public override string ToString()=>Peer.Cached?.OwnerName??Peer.Name;}
    public OwnProfileWindow(LibraryServer server)
    {
        Title="Cratebase · Meine PCs & persönlichen Tags";Width=660;Height=620;MinWidth=520;MinHeight=420;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var panel=new StackPanel{Spacing=10,Margin=new Thickness(20)};
        panel.Children.Add(new TextBlock{Text="Meine eigenen PCs verbinden",FontSize=23,FontWeight=FontWeight.Bold});
        panel.Children.Add(new TextBlock{Text="Heim-PC und Laptop bleiben getrennte Geräte. Nur nach Code-Bestätigung werden persönliche Tag-Markierungen gemeinsam als deine eigenen geführt – auch im Mini-Player / WoW. Musikfreigaben bleiben separat.",TextWrapping=TextWrapping.Wrap});
        var status=new TextBlock{TextWrapping=TextWrapping.Wrap};var peers=new ComboBox{HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch,Name="OwnProfilePeer"};
        var generated=new TextBox{IsReadOnly=true,Name="OwnProfileGeneratedCode"};
        var create=new Button{Content="Auf meinem Heim-PC: Gerätecode erzeugen",Name="OwnProfileCreateCode"};panel.Children.Add(create);panel.Children.Add(generated);
        var copy=new Button{Content="Code kopieren"};copy.Click+=async(_,_)=>{if(Clipboard!=null)await Clipboard.SetTextAsync(generated.Text??"");};panel.Children.Add(copy);
        panel.Children.Add(new TextBlock{Text="Auf dem Laptop: Heim-PC auswählen und dessen Code eingeben."});panel.Children.Add(peers);
        var code=new TextBox{PlaceholderText="Einmalcode vom Heim-PC · 5 Minuten gültig",Name="OwnProfileCode"};panel.Children.Add(code);
        var pair=new Button{Content="Als mein eigenes Gerät koppeln & Tags zusammenführen",Name="OwnProfilePair"};panel.Children.Add(pair);
        var sync=new Button{Content="Eigene Tags jetzt synchronisieren",Name="OwnProfileSync"};panel.Children.Add(sync);
        var disconnect=new Button{Content="Diesen PC vom persönlichen Profil trennen · Tags behalten",Name="OwnProfileDisconnect"};panel.Children.Add(disconnect);
        var revokeList=new ComboBox{HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch};panel.Children.Add(revokeList);
        var revoke=new Button{Content="Ausgewählte Gerätekopplung widerrufen"};panel.Children.Add(revoke);panel.Children.Add(status);
        Content=new ScrollViewer{Content=panel};var busy=false;
        async Task Work(Func<Task> action){if(busy)return;busy=true;pair.IsEnabled=sync.IsEnabled=create.IsEnabled=false;try{await action();}catch(Exception ex){if(!lifetime.IsCancellationRequested)status.Text=ex.Message;}finally{busy=false;pair.IsEnabled=sync.IsEnabled=create.IsEnabled=true;}}
        async Task Refresh()
        {
            var store=server.Collaboration!;var state=await store.ReadAsync(lifetime.Token);
            peers.ItemsSource=state.Connections.Where(p=>p.SessionSourceId==null&&p.Cached?.Rights.ListenTogether==true&&state.Mirrors.Any(m=>m.PeerId==p.Id)).DistinctBy(p=>p.Cached!.HostId).Select(p=>new Choice(p)).ToArray();peers.SelectedIndex=0;
            revokeList.ItemsSource=state.Grants.Where(g=>state.OwnProfileGrants.ContainsKey(g.Id)).Select(g=>new Device(g.Id,g.Label)).ToArray();revokeList.SelectedIndex=0;
            create.IsVisible=state.OwnProfiles.Count==0;disconnect.IsVisible=state.OwnProfiles.Count>0;
            status.Text=state.OwnProfiles.Count>0?string.Join("\n",state.OwnProfiles.Values.Select(l=>l.Status)):state.OwnProfileGrants.Count>0?$"Dieser PC ist dein Profil-PC · {state.OwnProfileGrants.Count} Gerätekopplung(en).":"Noch kein persönlicher Profil-PC gekoppelt. Vorhandene eigene Tags werden beim ersten Abgleich zusammengeführt. Bei gleichzeitigen widersprüchlichen Änderungen bleibt der Stand des Profil-PCs erhalten; Konflikte werden gemeldet.";
        }
        create.Click+=(_,_)=>{generated.Text=server.Collaboration!.CreateOwnProfileCode();status.Text="Nur auf einem eigenen Laptop eingeben. Dieser Code erlaubt den Abgleich deiner persönlichen Tags.";};
        pair.Click+=async(_,_)=>await Work(async()=>{if(peers.SelectedItem is not Choice selected)throw new InvalidOperationException("Zuerst den Heim-PC über PCs verbinden hinzufügen.");status.Text="Eigene Tags und Tag-Namen werden zusammengeführt. Größere Sammlungen laufen anschließend im Hintergrund weiter …";await server.PairOwnProfileAsync(selected.Peer.Id,code.Text??"",lifetime.Token);code.Text="";await server.Collaboration!.SynchronizeOwnProfileAsync(lifetime.Token);await Refresh();});
        sync.Click+=async(_,_)=>await Work(async()=>{await server.Collaboration!.SynchronizeOwnProfileAsync(lifetime.Token);await Refresh();});
        revoke.Click+=async(_,_)=>await Work(async()=>{if(revokeList.SelectedItem is Device device)await server.Collaboration!.RevokeAsync(device.Id,lifetime.Token);await Refresh();});
        disconnect.Click+=async(_,_)=>await Work(async()=>{await server.Collaboration!.DisconnectOwnProfileAsync(lifetime.Token);await Refresh();});
        var timer=new Avalonia.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};var polling=false;
        timer.Tick+=async(_,_)=>{if(busy||polling||lifetime.IsCancellationRequested)return;polling=true;try{var state=await server.Collaboration!.ReadAsync(lifetime.Token);if(state.OwnProfiles.Count>0)status.Text=string.Join("\n",state.OwnProfiles.Values.Select(l=>l.Status))+(state.OwnProfilePending.Count>0?$" · {state.OwnProfilePending.Count:N0} Tagänderungen ausstehend":"");}catch(OperationCanceledException){}finally{polling=false;}};
        Opened+=async(_,_)=>{await Work(async()=>{await server.EnsureNativeClientAsync(lifetime.Token);await Refresh();});timer.Start();};Closed+=(_,_)=>{timer.Stop();lifetime.Cancel();};
    }
    private sealed record Device(Guid Id,string Name){public override string ToString()=>Name;}
}
