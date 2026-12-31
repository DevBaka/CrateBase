using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Cratebase.App.Desktop.Views;
using Cratebase.App.Desktop.ViewModels;
using Cratebase.Core.Models;
using Cratebase.Data.Repositories;
using Cratebase.Data;
using Cratebase.Server;
internal static class ConnectionSetupUiChecks
{
    public static void Run(WorkspaceWindow parent,WorkspacePlayer player,LibraryServer server,WorkspaceStateStore state)
    {
        var connections=(server.Collaboration!.ReadAsync().GetAwaiter().GetResult()).Connections.Count;
        var wizard=new ConnectionSetupWindow(server,"http://example.test:5874/web/");wizard.Show(parent);
        T Find<T>(string name) where T:Control=>wizard.GetLogicalDescendants().OfType<T>().Single(c=>c.Name==name);
        Wait(()=>Find<Button>("PcSetupFinish").IsEnabled&&Find<TextBox>("PcSetupName").Text?.Length>0);
        Check(Find<ComboBox>("PcSetupRole").SelectedIndex==0&&Find<TextBox>("PcSetupInvitation").IsVisible&&!Find<TextBox>("PcSetupAddress").IsVisible,"Wizard defaults to using an existing reachable host without asking the client for router settings");
        Check(Path.IsPathFullyQualified(Find<TextBox>("PcSetupCollectionPath").Text!)&&Find<Button>("PcSetupChooseStorage").IsVisible&&Find<Button>("PcSetupOwnProfile").IsVisible,"PC setup explicitly shows the per-PC Collection storage location and separate own-device/profile controls");
        Check(Find<NumericUpDown>("PcSetupUploadLimit").Minimum==16&&Find<NumericUpDown>("PcSetupDownloadLimit").Minimum==16&&Find<Button>("PcSetupSaveLimits").IsVisible&&Find<Button>("PcSetupOrganizeStorage").IsVisible,"PC setup exposes bounded background bandwidth controls and explicit Collection organization");
        Find<ComboBox>("PcSetupRole").SelectedIndex=1;Check(Find<TextBox>("PcSetupAddress").IsVisible&&!Find<TextBox>("PcSetupInvitation").IsVisible,"Host setup shows its public address and hides the unrelated invitation input");
        wizard.SetInvitation(CollabPairing.Encode(new("http://127.0.0.1:1/",new string('A',64),Encrypted:true,PcSetup:true)));
        Check(Find<ComboBox>("PcSetupRole").SelectedIndex==0&&server.Collaboration.ReadAsync().GetAwaiter().GetResult().Connections.Count==connections,"Opening a copied link selects client setup but never connects or shares files without Finish");wizard.Close();
        var profile=new OwnProfileWindow(server);profile.Show(parent);
        T Profile<T>(string name) where T:Control=>profile.GetLogicalDescendants().OfType<T>().Single(c=>c.Name==name);
        Wait(()=>Profile<Button>("OwnProfileCreateCode").IsEnabled);
        Profile<Button>("OwnProfileCreateCode").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Check(Profile<TextBox>("OwnProfileGeneratedCode").Text?.Length==16&&Profile<TextBox>("OwnProfileCode").IsVisible&&Profile<Button>("OwnProfilePair").IsVisible,"Desktop own-device dialog renders a one-time code and native pairing controls without a browser");profile.Close();
        var local=player.CurrentTrack??throw new Exception("Missing UI fixture song");var cache=new CollabCatalog(Guid.NewGuid(),"Remote Music","1",1,new(true,true),[new(1,null,"Remote Music",true)],OwnerName:"MrsHetzer",SourceKind:"folder");
        var stalled=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);stalled.Start();var port=((System.Net.IPEndPoint)stalled.LocalEndpoint).Port;var accepted=stalled.AcceptTcpClientAsync();
        using var client=new CollaborationClient(server.Collaboration,null!,null!,null!);
        var peer=new CollabConnection(Guid.NewGuid(),"Remote owner",$"http://127.0.0.1:{port}/",new string('B',64),true,cache,Encrypted:true);
        var refresh=typeof(WorkspaceWindow).GetMethod("RefreshPlayerFlags",BindingFlags.Instance|BindingFlags.NonPublic)!;
        var pane=new RemoteLibraryPane(client,peer,1,()=>Task.CompletedTask,()=>.8,server.Collaboration,()=>refresh.Invoke(parent,null));
        var prepare=(Task)typeof(RemoteLibraryPane).GetMethod("PrepareTagging",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(pane,[CollabTrack.From(new Track{Id=local.Id,Title="Foreign song with colliding ID",Artist="Remote artist",Dark=true})])!;Wait(()=>prepare.IsCompleted);prepare.GetAwaiter().GetResult();
        var panes=(RemoteLibraryPane?[])typeof(WorkspaceWindow).GetField("_remotePanes",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(parent)!;panes[0]=pane;
        try{
            refresh.Invoke(parent,null);Check(pane.TaggingTrack!.Id<0&&pane.TaggingTrack.Id!=local.Id&&!pane.TaggingTrack.OwnTagFlags.Contains("dark")&&pane.TaggingTrack.PeerTagAuthors.ContainsKey("dark"),"A remote song with the same numeric ID as a local song gets a separate tag identity and blue owner marks");
            var handle=typeof(WorkspaceWindow).GetMethod("HandleStreamDeckAsync",BindingFlags.Instance|BindingFlags.NonPublic)!;
            var task=(Task<object>)handle.Invoke(parent,[JsonSerializer.SerializeToElement(new{action="state"}),CancellationToken.None])!;Wait(()=>task.IsCompleted);var snapshot=JsonSerializer.SerializeToElement(task.GetAwaiter().GetResult());Check(snapshot.GetProperty("trackId").GetInt64()==pane.TaggingTrack.Id&&snapshot.GetProperty("title").GetString()!.Contains("Foreign song"),"Stream Deck targets the current remote song instead of the paused local player");
            var stale=(Task<object>)handle.Invoke(parent,[JsonSerializer.SerializeToElement(new{action="tag",field="dark",trackId=local.Id}),CancellationToken.None])!;Wait(()=>stale.IsCompleted);try{stale.GetAwaiter().GetResult();throw new Exception("Stale keypress changed a remote song");}catch(InvalidOperationException){}
            Check(ReferenceEquals(player.CurrentTrack,local),"A stale local track ID cannot mark a different remote song or silently overwrite the local selection");
            var queued=(Task<object>)handle.Invoke(parent,[JsonSerializer.SerializeToElement(new{action="tag",field="dark",trackId=pane.TaggingTrack.Id}),CancellationToken.None])!;Wait(()=>queued.IsCompleted);var pending=JsonSerializer.SerializeToElement(queued.GetAwaiter().GetResult());
            Check(pending.GetProperty("pending").GetBoolean()&&!pane.TaggingTrack.OwnTagFlags.Contains("dark"),"A slow remote copy is acknowledged without blocking Stream Deck or showing a green tag before the file arrives");
            Wait(()=>accepted.IsCompleted);accepted.GetAwaiter().GetResult();
            var responsive=(Task<object>)handle.Invoke(parent,[JsonSerializer.SerializeToElement(new{action="state"}),CancellationToken.None])!;Wait(()=>responsive.IsCompleted);responsive.GetAwaiter().GetResult();
            Check(true,"Current-state requests remain responsive while the remote server has not answered the download request");
            var profileState=new CollabState();var ownFlag=new OwnProfileFlag(new(cache.HostId,local.Id),"dark",true,1);profileState.OwnProfileFlags[ownFlag.Key]=ownFlag;
            pane.RefreshOwnProfileTags(profileState);refresh.Invoke(parent,null);
            Check(pane.TaggingTrack.OwnTagFlags.Contains("dark"),"A synchronized own-profile mark turns the remote player projection into an own tag without confusing local and remote numeric IDs");
        }finally{panes[0]=null;pane.Dispose();stalled.Stop();if(accepted.IsCompletedSuccessfully)accepted.Result.Dispose();refresh.Invoke(parent,null);}
        bool? forcedSolo=null;var toggles=0;
        using var connectedClient=new CollaborationClient(server.Collaboration,null!,null!,null!);
        using var connected=new RemoteLibraryPane(connectedClient,peer,1,()=>throw new Exception("Detached preview must not be used"),()=>.8,server.Collaboration,()=>{},
            (track,offset,filter,solo,ct)=>{forcedSolo=solo;return Task.CompletedTask;},()=>true,()=>1234,()=>toggles++);
        var source=CollabTrack.From(new Track{Id=77,Title="Remote-only title",Artist="Owner"});
        Task Play(bool solo)=>(Task)typeof(RemoteLibraryPane).GetMethod("PlaySourceAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(connected,[source,solo])!;
        var normal=Play(false);Wait(()=>normal.IsCompleted);normal.GetAwaiter().GetResult();
        Check(forcedSolo==false&&connected.UsesWorkspacePlayer&&connected.Playing&&connected.PositionMs==1234,"Remote double-click routes to the normal player/current session and shares its playback clock");
        var soloPlay=Play(true);Wait(()=>soloPlay.IsCompleted);soloPlay.GetAwaiter().GetResult();connected.ToggleRemotePlayback();
        Check(forcedSolo==true&&toggles==1&&connected.TaggingTrack?.Title==source.Title,"Explicit Solo and transport controls use the connected player while retaining the remote tagging identity");
    }
    private static void Wait(Func<bool> done){var end=DateTime.UtcNow.AddSeconds(12);while(!done()){Dispatcher.UIThread.RunJobs();if(DateTime.UtcNow>end)throw new TimeoutException("PC setup UI did not settle");Thread.Sleep(10);}}
    private static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);}
}
