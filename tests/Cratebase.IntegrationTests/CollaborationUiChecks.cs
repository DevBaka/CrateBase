using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Cratebase.App.Desktop.Views;
using Cratebase.Core.Models;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Server;

internal static class CollaborationUiChecks
{
    public static void Run()
    {
        AppBuilder.Configure<Cratebase.App.Desktop.App>().UseHeadless(new(){UseHeadlessDrawing=false}).UseSkia().SetupWithoutStarting();
        var directory=Path.Combine(Path.GetTempPath(),"Cratebase-collab-ui-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        var factory=new SqliteConnectionFactory(Path.Combine(directory,"library.db"));DatabaseInitializer.EnsureCreated(factory);
        var tracks=new TrackRepository(factory);var roots=new LibraryRootRepository(factory);var lists=new PlaylistRepository(factory);var query=new LibraryQuery(factory);
        var root=roots.AddOrGetAsync(directory,"Fixture").GetAwaiter().GetResult();
        var track=new Track{LibraryRootId=root.Id,RelativePath="test.wav",Title="Fixture"};track.Id=tracks.UpsertAsync(track).GetAwaiter().GetResult();
        var store=new Collaboration(new WorkspaceStateStore(factory),tracks,roots,lists,query,Path.Combine(directory,"offline"));var refreshes=0;
        var host=Guid.NewGuid();var author=Guid.NewGuid();var remote=new CollabTrack(88,"Remote track","Remote artist",null,"Techno",null,140,"8A","wav",6000,1000,160,true,false,false,false,Rating:1);
        var cached=new CollabCatalog(host,"Shared","1",41,new(true,true,true,true),[new(41,null,"Shared",true),new(42,41,"Playlist",false)]);
        var connection=new CollabConnection(Guid.NewGuid(),"Offline friend","http://127.0.0.1:1/",new string('A',64),true,cached,Encrypted:true);
        var browserRoot=WorkspaceWindow.BuildRemoteBrowserRoot(connection);
        if(browserRoot.RemotePeer?.Id!=connection.Id||browserRoot.Target.PlaylistId!=null||browserRoot.Children.Single().RemoteNode!=42||browserRoot.Children.Single().Target.PlaylistId!=null)throw new Exception("Remote hierarchy leaked identities into local playlist targets.");
        using(var remotePane=new RemoteLibraryPane(new(store,tracks,roots,lists),connection,42,()=>Task.CompletedTask,()=>.8))
        {
            var remoteTable=remotePane.Children.OfType<DataGrid>().Single();
            if(!remoteTable.IsReadOnly||remoteTable.ItemsSource is not System.Collections.ObjectModel.ObservableCollection<CollabTrack>)throw new Exception("Remote tracks must use their own read-only pane, never local Track rows.");
        }
        Console.WriteLine("PASS: Main browser retains remote playlist hierarchy and isolates remote IDs and read-only track rows.");
        using(var handler=new RemoteBrowserHandler(cached,remote))
        using(var remotePane=new RemoteLibraryPane(new(store,tracks,roots,lists,handler),connection with{Encrypted=false},42,()=>Task.CompletedTask,()=>.8))
        {
            var load=remotePane.RefreshAsync();Pump(()=>load.IsCompleted);load.GetAwaiter().GetResult();
            var remoteTable=remotePane.Children.OfType<DataGrid>().Single();
            if(remoteTable.ItemsSource!.Cast<CollabTrack>().Single().Id!=88||handler.LastNode!="42")throw new Exception("Main remote pane did not fetch the selected peer playlist.");
            var searchBox=remotePane.GetLogicalDescendants().OfType<TextBox>().Single();searchBox.Text="absent";
            load=remotePane.RefreshAsync();Pump(()=>load.IsCompleted);load.GetAwaiter().GetResult();
            if(remoteTable.ItemsSource!.Cast<CollabTrack>().Any()||handler.LastSearch!="absent")throw new Exception("Main remote search did not reach the selected source.");
        }
        Console.WriteLine("PASS: Main remote pane loads the selected scoped playlist and sends search queries without inserting local tracks.");
        using(var snapshot=store.Offline.BeginAsync(connection.Id,cached,CancellationToken.None).GetAwaiter().GetResult()){snapshot.Add(42,0,[remote],true,CancellationToken.None);snapshot.Commit();}
        store.ChangeAsync(s=>{s.Connections.Add(connection);s.PersonalTags[Collaboration.TrackIdentity(host,88)]=new(Club:false,Rating:3,Review:"Private draft");s.CachedReviews[Collaboration.TrackIdentity(host,88)]=[new(41,author,"Bob",88,new(Rating:5,Genre:"Hard Techno",Review:"Great track",Banger:true,Trash:true),DateTime.UtcNow)];}).GetAwaiter().GetResult();
        var sharingStarts=0;
        var window=new CollaborationWindow(store,tracks,roots,lists,()=>[track],()=>{refreshes++;return Task.CompletedTask;},()=>{},()=>false,
            prepareSharing:ct=>{sharingStarts++;return Task.FromResult(new CollabHostInfo(5876,["http://100.80.0.1:5876/","http://192.168.1.2:5876/"]));});
        window.Show();Pump(()=>window.GetLogicalDescendants().OfType<TextBox>().Distinct().Any(t=>t.Name=="CollabNewCollectionName"));
        window.GetLogicalDescendants().OfType<TextBox>().Distinct().Single(t=>t.Name=="CollabNewCollectionName").Text="Gemeinsamer Techno";
        Click("Collection anlegen");Pump(()=>store.ReadAsync().GetAwaiter().GetResult().Collections.Count==1);
        Click("Library-Auswahl in Eingang übernehmen");Pump(()=>refreshes==2);
        var collection=store.ReadAsync().GetAwaiter().GetResult().Collections.Single();
        if(query.TotalsAsync(new(new(LibraryTargetKind.PlaylistFolder,"",collection.RootId))).GetAwaiter().GetResult().Count!=1)throw new Exception("Collection selection not linked");
        Console.WriteLine("PASS: Desktop creates a collection and links the library selection without copying files");
        File.WriteAllBytes(Path.Combine(directory,"test.wav"),[1,2,3,4]);store.EnableSharedAsync(collection.RootId,Path.Combine(directory,"Hetzers")).GetAwaiter().GetResult();
        window.GetLogicalDescendants().OfType<CheckBox>().Distinct().Single(c=>c.Content?.ToString()=="Ich habe die nötigen Rechte für diese Freigabe geprüft.").IsChecked=true;
        Click("Neue Einladung anlegen");Pump(()=>window.GetLogicalDescendants().OfType<TextBox>().Any(t=>t.Name=="CollabInvitationCode"&&t.Text?.StartsWith("cratebase://join/")==true));
        var invite=CollabPairing.Decode(window.GetLogicalDescendants().OfType<TextBox>().Distinct().Single(t=>t.Name=="CollabInvitationCode").Text!);
        if(sharingStarts!=1||!invite.Encrypted||invite.Addresses?.Length!=2)throw new Exception("Automatic sharing invite not generated");
        if(invite.LibraryKey!=null||!invite.GranularAccess)throw new Exception("Entire library was implicitly shared");
        var accessLabels=window.GetLogicalDescendants().OfType<CheckBox>().Select(c=>c.Content?.ToString()).ToArray();
        if(!accessLabels.Contains("Traktor Collection")||!accessLabels.Any(s=>s?.StartsWith("Cratebase Club Collection")==true)||!accessLabels.Any(s=>s?.StartsWith("Musikordner · ")==true))throw new Exception("Granular access sources missing");
        var secondKey=store.InviteAsync(collection.RootId,"Bestehender Zugang",new(true,false,false,true),DateTime.UtcNow.AddDays(30),true).GetAwaiter().GetResult();
        var reload=(Task)typeof(CollaborationWindow).GetMethod("Reload",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(window,null)!;Pump(()=>reload.IsCompleted);reload.GetAwaiter().GetResult();
        var grantSelector=window.GetLogicalDescendants().OfType<ComboBox>().Distinct().Single(c=>c.ItemsSource is IEnumerable<CollabGrant>);var selectedGrant=grantSelector.ItemsSource!.Cast<CollabGrant>().Single(g=>g.Label=="Bestehender Zugang");grantSelector.SelectedItem=selectedGrant;Dispatcher.UIThread.RunJobs();var countBefore=store.ReadAsync().GetAwaiter().GetResult().Grants.Count;
        window.GetLogicalDescendants().OfType<TextBox>().Distinct().Single(t=>t.Name=="ExistingInvitationLabel").Text="Bestehender Zugang umbenannt";
        Click("Zugriffsrechte speichern");Pump(()=>window.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains("kein neuer Zugang erstellt")==true));
        if(store.ReadAsync().GetAwaiter().GetResult().Grants.Single(g=>g.Id==selectedGrant.Id).Label!="Bestehender Zugang umbenannt"||store.ReadAsync().GetAwaiter().GetResult().Grants.Count!=countBefore||(grantSelector.SelectedItem as CollabGrant)?.Id!=selectedGrant.Id)throw new Exception("Editing an invitation created another grant or changed selection.");
        if(window.GetLogicalDescendants().OfType<Expander>().Distinct().Single(e=>e.Header?.ToString()=="Neue Einladung anlegen · zusätzlicher Zugang").IsExpanded)throw new Exception("New invitation form should remain closed by default.");
        Console.WriteLine("PASS: Editing existing invitation retains selection and grant count; new invitation form is separate and collapsed.");
        using(var shareImage=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height),new Vector(96,96)))
        {shareImage.Render(window);shareImage.Save(Path.Combine(directory,"sharing.png"),new Avalonia.Media.Imaging.PngBitmapEncoderOptions());}
        Console.WriteLine("PASS: Sharing offers collections and physical folders separately without automatically sharing the entire library");
        Console.WriteLine("PASS: Invitation UI automatically starts sharing and generates an encrypted code without a domain or manual server settings");
        var tabs=window.GetLogicalDescendants().OfType<TabControl>().Distinct().Single();
        if(tabs.Items.Cast<TabItem>().Any(t=>t.Header?.ToString()=="Reviews & Feed")||tabs.Items.Count!=4)throw new Exception("Settings must have four focused sections with Community outside navigation.");tabs.SelectedIndex=1;Dispatcher.UIThread.RunJobs();window.UpdateLayout();
        var table=window.GetLogicalDescendants().OfType<DataGrid>().Distinct().Single();
        var peers=window.GetLogicalDescendants().OfType<ComboBox>().Distinct().Single(c=>c.ItemsSource is IEnumerable<CollabConnection>);peers.SelectedItem=peers.ItemsSource!.Cast<CollabConnection>().Single();
        try{Pump(()=>table.ItemsSource!.Cast<CollabTrack>().Any()&&table.IsEnabled);}catch{Console.WriteLine(string.Join("\n",window.GetLogicalDescendants().OfType<TextBlock>().Select(t=>t.Text).Where(t=>!string.IsNullOrWhiteSpace(t))));throw;}
        var view=window.GetLogicalDescendants().OfType<ComboBox>().Distinct().Single(c=>c.Name=="CollabTagView");view.SelectedIndex=1;Pump(()=>table.ItemsSource!.Cast<CollabTrack>().Single().Rating==3);
        if(table.ItemsSource!.Cast<CollabTrack>().Single().Club)throw new Exception("Explicit private false tag lost");
        table.SelectedItem=table.ItemsSource.Cast<CollabTrack>().Single();Click("Track bewerten / Autoren laden");
        Pump(()=>window.OwnedWindows.SelectMany(w=>w.GetLogicalDescendants()).OfType<TextBox>().Any(t=>t.Name=="CollabPersonalReview"&&t.Text=="Private draft"));
        window.OwnedWindows.SelectMany(w=>w.GetLogicalDescendants()).OfType<TextBox>().Distinct().Single(t=>t.Name=="CollabPersonalReview").Text="Updated privately";Click("Privat speichern");
        Pump(()=>store.ReadAsync().GetAwaiter().GetResult().PersonalTags[Collaboration.TrackIdentity(host,88)].Review=="Updated privately");
        tabs.SelectedIndex=1;Dispatcher.UIThread.RunJobs();view.SelectedItem=view.ItemsSource!.Cast<object>().Single(v=>v.ToString()=="Bob");Pump(()=>table.ItemsSource!.Cast<CollabTrack>().Single().Rating==5);
        Console.WriteLine("PASS: Offline UI switches owner/private/participant tag sources and saves private reviews without publishing");
        if(table.ItemsSource!.Cast<CollabTrack>().Single() is not {Banger:true,Trash:true,PeerBangerNote:"Bob",PeerTrashNote:"Bob"})throw new Exception("Peer flag attribution lost");
        Console.WriteLine("PASS: Peer Banger and Trash marks retain author attribution for colored indicators");
        if(!new[]{"BPM","Key","Format","Club","Extended","Intro","Trash"}.All(h=>table.Columns.Any(c=>c.Header?.ToString()==h)))throw new Exception("Remote metadata columns missing");
        using(var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height),new Vector(96,96)))
        {bitmap.Render(window);bitmap.Save(Path.Combine(directory,"collaboration.png"),new Avalonia.Media.Imaging.PngBitmapEncoderOptions());}
        foreach(var name in new[]{"Gemeinsam hören"})
        {
            tabs.SelectedItem=tabs.Items.Cast<TabItem>().Single(t=>t.Header?.ToString()==name);Dispatcher.UIThread.RunJobs();window.UpdateLayout();
            using var image=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)window.Bounds.Width,(int)window.Bounds.Height),new Vector(96,96));image.Render(window);image.Save(Path.Combine(directory,name=="Gemeinsam hören"?"room.png":"reviews.png"),new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
        if(!window.OwnedWindows.SelectMany(w=>w.GetLogicalDescendants()).OfType<Button>().Any(b=>b.Content?.ToString()=="Review & Bewertung veröffentlichen"))throw new Exception("Review publishing control missing");
        Console.WriteLine("PASS: Shared listening and personal-review/feed workspaces render with independent controls");
        window.Close();Console.WriteLine("PASS: Friend browser renders metadata, transport and scoped editing controls; screenshot: "+Path.Combine(directory,"collaboration.png"));
        void Click(string text)=>window.GetLogicalDescendants().Concat(window.OwnedWindows.SelectMany(w=>w.GetLogicalDescendants())).OfType<Button>().Distinct().Single(b=>b.Content?.ToString()==text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    private static void Pump(Func<bool> condition)
    {
        var until=DateTime.UtcNow.AddSeconds(10);
        while(!condition()){Dispatcher.UIThread.RunJobs();if(DateTime.UtcNow>until)throw new Exception("UI timeout");Thread.Sleep(10);}
        Dispatcher.UIThread.RunJobs();
    }
    private sealed class RemoteBrowserHandler(CollabCatalog catalog,CollabTrack track):System.Net.Http.HttpMessageHandler
    {
        public string? LastNode,LastSearch;
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request,CancellationToken ct)
        {
            object payload=catalog;
            if(request.RequestUri!.AbsolutePath.EndsWith("/tracks"))
            {
                var query=Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(request.RequestUri.Query);
                LastNode=query["node"];LastSearch=query["search"];
                payload=new CollabPage(string.IsNullOrEmpty(LastSearch)?[track]:[],string.IsNullOrEmpty(LastSearch)?1:0);
            }
            return Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=System.Net.Http.Json.JsonContent.Create(payload)});
        }
    }
}

