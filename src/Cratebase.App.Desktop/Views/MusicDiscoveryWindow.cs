using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Cratebase.Analysis;
using Cratebase.Core.Abstractions;
using Cratebase.Server;
namespace Cratebase.App.Desktop.Views;

public sealed class MusicDiscoveryWindow:Window
{
    private sealed record Preferences(string Query="Techno",string Mode="genre",int? Year=null,bool IncludeMusicVideos=false);
    private readonly LibraryServer server;
    private readonly IWorkspaceStateStore state;
    private readonly CancellationTokenSource lifetime=new();
    private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(2)};
    private readonly ComboBox rooms=new(){Name="DiscoveryRoom",MinWidth=240};
    private readonly ComboBox mode=new(){Name="DiscoveryMode",ItemsSource=new[]{"Genre / Künstler entdecken","Neuerscheinungen · Albumjahr","Vorschläge zu einer Playlist","Songs aus einer Playlist"},SelectedIndex=0,MinWidth=240};
    private readonly TextBox query=new(){Name="DiscoveryQuery",Text="Techno",PlaceholderText="Genre / Künstler oder öffentliche YouTube-Music-Playlist",MinWidth=300,HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly TextBox year=new(){Name="DiscoveryYear",Text=DateTime.Now.Year.ToString(),Width=75};
    private readonly CheckBox videos=new(){Name="DiscoveryVideos",Content="Auch offizielle Musikvideos zulassen",IsChecked=false};
    private readonly TextBlock status=new(){Name="DiscoveryStatus",TextWrapping=TextWrapping.Wrap};
    private readonly TextBlock note=new(){TextWrapping=TextWrapping.Wrap,FontSize=12};
    private readonly StackPanel results=new(){Name="DiscoveryResults",Spacing=6};
    private readonly Button search=new(){Content="Vorschläge suchen",Name="DiscoverySearch"};
    private readonly Button start=new(){Content="Autoplay / Radio starten",Name="DiscoveryStart",IsEnabled=false};
    private MusicDiscoveryResult? shown;
    private bool busy,polling,closed,radioRunning;
    private string Mode=>new[]{"genre","releases","recommendations","playlist"}[Math.Max(0,mode.SelectedIndex)];

    public MusicDiscoveryWindow(LibraryServer server,IWorkspaceStateStore state)
    {
        this.server=server;this.state=state;Title="Cratebase · Musik entdecken";Width=1040;Height=740;MinWidth=700;MinHeight=450;
        var root=new Grid{Margin=new Thickness(18),RowDefinitions=new("Auto,Auto,Auto,Auto,Auto,*"),RowSpacing=10};
        root.Children.Add(new TextBlock{Text="Musik entdecken · YouTube Music",FontSize=24,FontWeight=FontWeight.Bold});
        var controls=new WrapPanel{Orientation=Orientation.Horizontal};controls.Children.Add(rooms);controls.Children.Add(mode);controls.Children.Add(new TextBlock{Text=" Jahr ",VerticalAlignment=VerticalAlignment.Center});controls.Children.Add(year);controls.Children.Add(videos);Grid.SetRow(controls,1);root.Children.Add(controls);
        var input=new Grid{ColumnDefinitions=new("*,Auto"),ColumnSpacing=8};input.Children.Add(query);Grid.SetColumn(search,1);input.Children.Add(search);Grid.SetRow(input,2);root.Children.Add(input);
        var actions=new WrapPanel();actions.Children.Add(start);actions.Children.Add(MakeButton("Autoplay stoppen",async()=>await Command(new("stop"))));
        actions.Children.Add(new TextBlock{Text="  Höchstens 2 Titel voraus · Download erst nach deiner Auswahl",VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap});Grid.SetRow(actions,3);root.Children.Add(actions);
        var messages=new StackPanel{Spacing=5};messages.Children.Add(status);messages.Children.Add(note);Grid.SetRow(messages,4);root.Children.Add(messages);
        var scroll=new ScrollViewer{Content=results,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};Grid.SetRow(scroll,5);root.Children.Add(scroll);Content=root;
        mode.SelectionChanged+=(_,_)=>{year.IsEnabled=Mode=="releases";query.PlaceholderText=Mode is "playlist" or "recommendations"?"https://music.youtube.com/playlist?list=…":"Genre / Künstler, z. B. Hard Techno, House oder Hardstyle";};year.IsEnabled=false;
        search.Click+=async(_,_)=>await Work(async()=>
        {
            int? selectedYear=null;if(Mode=="releases"){if(!int.TryParse(year.Text,out var parsed))throw new ArgumentException("Veröffentlichungsjahr eingeben.");selectedYear=parsed;}
            var request=new MusicDiscoveryRequest(query.Text??"",Mode,selectedYear,videos.IsChecked==true);request.Validate();
            await state.WriteAsync("music-discovery-preferences-v1",JsonSerializer.Serialize(new Preferences(query.Text??"",Mode,selectedYear,videos.IsChecked==true)),lifetime.Token);
            status.Text="YouTube Music wird abgefragt … beim ersten Mal wird die Suchkomponente eingerichtet.";
            await Command(new("search",request));
        });
        start.Click+=async(_,_)=>await Work(async()=>{if(rooms.SelectedItem is not ListeningRoomChoice room)return;await server.SelectAudioDeviceAsync(new("desktop",room.RootId),lifetime.Token);await Command(new("start"));});
        rooms.SelectionChanged+=async(_,_)=>{shown=null;results.Children.Clear();await Refresh();};
        timer.Tick+=async(_,_)=>await Refresh();
        Opened+=async(_,_)=>await Work(async()=>
        {
            try{var saved=JsonSerializer.Deserialize<Preferences>(await state.ReadAsync("music-discovery-preferences-v1",lifetime.Token)??"null");if(saved!=null){query.Text=saved.Query;mode.SelectedIndex=Math.Max(0,Array.IndexOf(new[]{"genre","releases","recommendations","playlist"},saved.Mode));year.Text=(saved.Year??DateTime.Now.Year).ToString();videos.IsChecked=saved.IncludeMusicVideos;}}catch(JsonException){}
            var choices=await server.DiscoveryRoomsAsync(lifetime.Token);rooms.ItemsSource=choices;rooms.SelectedItem=choices.FirstOrDefault(r=>r.RootId==server.Collaboration?.DesktopRoomRoot)??choices.FirstOrDefault();
            if(choices.Length==0)status.Text="Zuerst eine gemeinsame Collection / Hörraum anlegen.";timer.Start();await Refresh();
        });
        Closed+=(_,_)=>{closed=true;timer.Stop();lifetime.Cancel();};
    }
    private Button MakeButton(string text,Func<Task> action){var button=new Button{Content=text,Margin=new Thickness(0,0,6,0)};button.Click+=async(_,_)=>await Work(action);return button;}
    private async Task Work(Func<Task> action)
    {
        if(busy||closed)return;busy=true;search.IsEnabled=false;start.IsEnabled=false;rooms.IsEnabled=false;
        try{await action();}catch(OperationCanceledException){}catch(Exception ex){if(!closed)status.Text=ex.Message;}finally{busy=false;if(!closed){rooms.IsEnabled=true;search.IsEnabled=true;start.IsEnabled=!radioRunning&&shown?.Tracks.Length>0;}}
    }
    private async Task Command(DiscoveryCommand command)
    {
        if(rooms.SelectedItem is not ListeningRoomChoice room)throw new InvalidOperationException("Einen Hörraum auswählen.");
        Apply(await server.DiscoverMusicAsync(room.RootId,command,lifetime.Token));
    }
    private async Task Refresh()
    {
        if(polling||busy||closed||rooms.SelectedItem is not ListeningRoomChoice room)return;polling=true;
        try{Apply(await server.DiscoverMusicAsync(room.RootId,ct:lifetime.Token));}catch(OperationCanceledException){}catch(Exception ex){status.Text=ex.Message;}finally{polling=false;}
    }
    private void Apply(DiscoverySnapshot snapshot)
    {
        if(closed)return;radioRunning=snapshot.Running;status.Text=snapshot.Status+(snapshot.Loaded>0?$" · {snapshot.Loaded} Titel geladen":"");start.IsEnabled=!snapshot.Running&&snapshot.Result.Tracks.Length>0;
        if(ReferenceEquals(shown,snapshot.Result))return;shown=snapshot.Result;note.Text=snapshot.Result.Note+"\nRadio startet den ersten Kandidaten nach dem Laden im ausgewählten Hörraum. Schließen dieses Fensters lässt Autoplay weiterlaufen; Stoppen beendet nur das Nachladen. Quellenqualität wird nicht künstlich hochgerechnet.";
        results.Children.Clear();
        foreach(var track in snapshot.Result.Tracks)
        {
            var row=new Grid{ColumnDefinitions=new("*,Auto"),ColumnSpacing=10,Margin=new Thickness(10)};var text=new StackPanel{Spacing=3};
            text.Children.Add(new TextBlock{Text=track.Artist+" · "+track.Title,FontWeight=FontWeight.Bold,TextWrapping=TextWrapping.Wrap});
            text.Children.Add(new TextBlock{Text=$"{TimeSpan.FromSeconds(track.DurationSeconds):m\\:ss} · {track.Album} · {track.DateLabel} · "+(track.MusicVideo?"Musikvideo":"Katalogsong"),TextWrapping=TextWrapping.Wrap,FontSize=12});
            text.Children.Add(new TextBlock{Text=track.Reason,TextWrapping=TextWrapping.Wrap,FontSize=11});row.Children.Add(text);
            var buttons=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            buttons.Children.Add(MakeButton("Auf YouTube Music",()=>{Process.Start(new ProcessStartInfo(track.Url){UseShellExecute=true});return Task.CompletedTask;}));
            buttons.Children.Add(MakeButton("Laden & einreihen",()=>Command(new("enqueue",VideoId:track.VideoId))));
            Grid.SetColumn(buttons,1);row.Children.Add(buttons);results.Children.Add(new Border{Background=new SolidColorBrush(Color.Parse("#151e23")),CornerRadius=new CornerRadius(5),Child=row});
        }
    }
}
