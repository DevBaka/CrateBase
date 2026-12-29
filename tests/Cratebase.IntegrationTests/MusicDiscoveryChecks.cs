using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Cratebase.Analysis;
using Cratebase.Core.Models;
using Cratebase.Data.Repositories;
using Cratebase.Server;

internal static class MusicDiscoveryChecks
{
    public static void RunUi(LibraryServer server,Cratebase.Core.Abstractions.IWorkspaceStateStore state)
    {
        var original=server.Collaboration!.DiscoveryCatalog;var searched=0;
        server.Collaboration.DiscoveryCatalog=(request,ct)=>{searched++;return Task.FromResult(new MusicDiscoveryResult([new("abcdefghijk","Fixture title","Fixture artist","Fixture album",180,null,false,"Song-Suche")],"No fabricated dates"));};
        var window=new Cratebase.App.Desktop.Views.MusicDiscoveryWindow(server,state);window.Show();
        T Find<T>(string name) where T:Avalonia.Controls.Control=>Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(window).OfType<T>().Single(c=>c.Name==name);
        void Wait(Func<bool> done){var end=DateTime.UtcNow.AddSeconds(12);while(!done()){Avalonia.Threading.Dispatcher.UIThread.RunJobs();if(DateTime.UtcNow>end)throw new TimeoutException("Discovery UI did not settle");Thread.Sleep(10);}}
        try
        {
            Wait(()=>Find<Avalonia.Controls.ComboBox>("DiscoveryRoom").SelectedItem!=null&&Find<Avalonia.Controls.Button>("DiscoverySearch").IsEnabled);
            Check(searched==0,"Opening the discovery mode does not silently query or download music");
            var mode=Find<Avalonia.Controls.ComboBox>("DiscoveryMode");mode.SelectedIndex=1;Check(Find<Avalonia.Controls.TextBox>("DiscoveryYear").IsEnabled,"Release-year control is enabled only for the dated release search");mode.SelectedIndex=0;
            Find<Avalonia.Controls.TextBox>("DiscoveryQuery").Text="Hard Techno";
            Find<Avalonia.Controls.Button>("DiscoverySearch").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Wait(()=>searched==1&&Find<Avalonia.Controls.Button>("DiscoveryStart").IsEnabled);
            var labels=Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(window).OfType<Avalonia.Controls.TextBlock>().Select(t=>t.Text??"").ToArray();
            Check(labels.Any(t=>t.Contains("Fixture title"))&&labels.Any(t=>t.Contains("Veröffentlichung unbekannt")),"Desktop candidates show the song, version and honest date label");
            Check(state.ReadAsync("music-discovery-preferences-v1").GetAwaiter().GetResult()!.Contains("Hard Techno"),"Discovery source preferences persist without activating autoplay on startup");
        }
        finally{window.Close();server.Collaboration.DiscoveryCatalog=original;}
    }
    public static async Task LiveAsync()
    {
        var uv=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","bootstrap","uv","uv.exe");
        var result=await new MusicDiscovery(uv).FindAsync(new("Charlotte de Witte"),CancellationToken.None);
        Check(result.Tracks.Length>0&&result.Tracks.All(t=>t.Url.StartsWith("https://music.youtube.com/watch?v=")),"Managed desktop runtime reads real public YouTube Music song metadata");
        var directory=Path.GetFullPath("artifacts/music-discovery/live-audio");
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var path=await new ListeningDownload(uv).DownloadAsync(Environment.GetEnvironmentVariable("CRATEBASE_TEST_DOWNLOAD_URL")??result.Tracks.OrderBy(t=>t.DurationSeconds).First().Url,directory,new ServerSettings().FfmpegPath,timeout.Token,true);
        var audio=new Cratebase.Tagging.TagLibTagReader().Read(path);Check(audio?.DurationMs>0,"Original-format YouTube test audio is downloaded and readable by the library tag reader");
        Console.WriteLine("SOURCE_FORMAT="+Path.GetExtension(path)+" bitrate="+audio!.BitrateKbps);
    }
    public static void Run()
    {
        foreach(var url in new[]{"https://music.youtube.com/playlist?list=PLabcdefghijk","https://www.youtube.com/watch?v=abcdefghijk&list=PLabcdefghijk"})
            Check(new MusicDiscoveryRequest(url,"recommendations").Validate().Query=="PLabcdefghijk","Playlist seeds accept only a parsed YouTube playlist ID");
        foreach(var request in new[]{new MusicDiscoveryRequest("https://evil.example/playlist?list=PLabcdefghijk","playlist"),new("https://music.youtube.com/playlist","playlist"),new("x"),new("Techno","releases",1800),new("Techno","unknown"),new("../../file","radio")})
            try{request.Validate();throw new Exception("Invalid discovery request accepted");}catch(ArgumentException){}
        var parsed=MusicDiscovery.Parse("""
        {"tracks":[
          {"videoId":"abcdefghijk","title":"Track","artist":"Artist","album":"Album","durationSeconds":180,"releaseYear":null,"musicVideo":false,"reason":"Katalog"},
          {"videoId":"abcdefghijk","title":"Track","artist":"Artist","durationSeconds":180},
          {"videoId":"lmnopqrstuv","title":"Track","artist":"Artist","durationSeconds":180},
          {"videoId":"../bad/path","title":"Bad","artist":"Artist","durationSeconds":180},
          {"videoId":"0123456789A","title":"Live set","artist":"Artist","durationSeconds":9000}],"note":"Quelle"}
        """);
        Check(parsed.Tracks.Length==1&&parsed.Tracks[0].Url=="https://music.youtube.com/watch?v=abcdefghijk","Candidate IDs and title/artist duplicates are bounded before rendering URLs");
        Check(parsed.Tracks[0].ReleaseYear==null&&parsed.Tracks[0].DateLabel.Contains("unbekannt"),"Unknown release dates stay unknown instead of becoming upload dates");
        Check(!new MusicDiscoveryRequest("Techno").IncludeMusicVideos,"Regular videos are excluded by default");
    }

    public static async Task RunWebAsync(HttpClient owner,HttpClient guest,Collaboration collab,TrackRepository tracks,PlaylistRepository lists,long root,long playlist,long originalId,string wave,string directory,ServerSettings settings,Func<HttpClient,string,object,string?,Task<HttpResponseMessage>> post)
    {
        foreach(var format in new[]{(".opus","libopus"),(".m4a","aac")})
        {
            var file=Path.Combine(directory,"source"+format.Item1);
            await TransitionRenderer.RunAsync(settings.FfmpegPath,["-v","error","-f","lavfi","-i","sine=frequency=110:duration=1","-c:a",format.Item2,file],default);
            var reader=new Cratebase.Tagging.TagLibTagReader();Check(reader.CanRead(file)&&reader.Read(file)?.DurationMs>0,"Original "+format.Item1+" audio remains readable and indexable without an MP3 conversion");
        }
        var fetched=0;var calls=0;var active=0;var maxActive=0;var cancelled=0;var hold=false;var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var catalog=Enumerable.Range(0,30).Select(i=>new MusicDiscoveryTrack("CBtest"+i.ToString("D5"),"New song "+i,"Catalog artist","Fixture",240,null,false,"Song-Suche")).ToArray();
        collab.DiscoveryCatalog=(request,ct)=>{Interlocked.Increment(ref fetched);return Task.FromResult(new MusicDiscoveryResult(catalog.Where(t=>!(request.Exclude??[]).Contains(t.VideoId)).ToArray(),"Fixture source; release date unknown"));};
        collab.ListeningAudioLoader=async(url,dest,ff,ct,preserve)=>
        {
            Check(preserve,"Discovery keeps the available source audio instead of forcing MP3");
            Interlocked.Increment(ref calls);var concurrent=Interlocked.Increment(ref active);maxActive=Math.Max(maxActive,concurrent);
            try{if(hold)await release.Task.WaitAsync(ct);await Task.Delay(20,ct);Directory.CreateDirectory(dest);var file=Path.Combine(dest,Uri.UnescapeDataString(url.Split("v=")[1])+".wav");File.Copy(wave,file,true);using(var different=File.OpenWrite(file)){different.Position=different.Length-2;different.WriteByte((byte)calls);}return file;}
            catch(OperationCanceledException){Interlocked.Increment(ref cancelled);throw;}
            finally{Interlocked.Decrement(ref active);}
        };
        var script=await owner.GetAsync("/web/discovery.js");Check(script.IsSuccessStatusCode&&(await script.Content.ReadAsStringAsync()).Contains("openDiscovery"),"Web discovery script is served as its own same-origin asset");
        Check((await post(guest,"/web/api/discovery",new DiscoveryCommand("search",new("Techno")),null)).StatusCode==HttpStatusCode.Forbidden,"Listeners without link permissions cannot trigger discovery network requests");
        Check(fetched==0,"Denied discovery requests never reach the metadata provider");
        await collab.EnableSharedAsync(root,Path.Combine(directory,"discovery-shared"));settings.ListeningDownloadFolder=Path.Combine(directory,"discovery-downloads");
        var grant=(await collab.ReadAsync()).Grants.Single(g=>g.Label=="Web friend");await collab.UpdateRightsAsync(grant.Id,new(true,true,true,true,true,true));
        settings.AllowListeningDownloads=false;
        Check((await post(owner,"/web/api/discovery",new DiscoveryCommand("search",new("Techno")),null)).StatusCode==HttpStatusCode.Forbidden,"Owner download setting gates discovery mutations");settings.AllowListeningDownloads=true;
        (await post(owner,"/web/api/discovery",new DiscoveryCommand("search",new("Techno")),null)).EnsureSuccessStatusCode();
        Check(calls==0&&(await Snapshot()).Result.Tracks.Length==30,"Searching alone does not download, play or flood the room");
        Check((await post(owner,"/web/api/discovery",new DiscoveryCommand("enqueue",VideoId:"UNKNOWN_ID_"),null)).StatusCode==HttpStatusCode.BadRequest,"Only validated candidates can be submitted to the downloader");
        (await post(owner,"/web/api/discovery",new DiscoveryCommand("start"),null)).EnsureSuccessStatusCode();
        await Until(async()=> (await Snapshot()).Loaded==3);
        var playing=await Room();Check(playing.Playing&&playing.Queue.Length-playing.Index-1==2&&calls==3&&maxActive==1,"Radio starts after preparation and serially fills only two pending songs");
        await Act("pause");await Task.Delay(2200);Check(calls==3,"Paused radio does not keep downloading songs");await Act("resume");
        hold=true;await Act("next");await Until(()=>Task.FromResult(calls==4));await Act("next");await Act("next");
        Check((await Room()).Track==null,"Slow-download fixture deliberately exhausts the prepared queue");hold=false;release.TrySetResult();
        await Until(async()=> (await Snapshot()).Loaded>=6);
        Check((await Room()).Playing&&calls>=6,"After the prepared queue is exhausted, radio restarts with ready audio instead of remaining paused forever");
        var beforeHold=calls;release=new(TaskCreationOptions.RunContinuationsAsynchronously);hold=true;await Act("next");await Until(()=>Task.FromResult(calls>beforeHold));
        (await post(owner,"/web/api/discovery",new DiscoveryCommand("stop"),null)).EnsureSuccessStatusCode();
        Check(cancelled==1&&!(await Snapshot()).Running,"Stop cancels the owned in-progress download and waits for it to leave the audio queue unchanged");
        hold=false;
        (await post(owner,"/web/api/discovery",new DiscoveryCommand("search",new("Techno")),null)).EnsureSuccessStatusCode();
        Check((await Snapshot()).Result.Tracks.All(t=>!catalog.Take(calls).Any(old=>old.VideoId==t.VideoId)),"Attempted song IDs survive radio restarts and are excluded from later searches");
        (await post(owner,"/web/api/discovery",new DiscoveryCommand("start"),null)).EnsureSuccessStatusCode();await Until(async()=> (await Snapshot()).Loaded>=1);
        var current=await Room();(await post(owner,"/web/api/room",new CollabRoomCommand("play",current.Revision,Guid.NewGuid(),originalId),null)).EnsureSuccessStatusCode();
        await Until(async()=>!(await Snapshot()).Running);Check((await Room()).Track?.Id==originalId,"Manual playback wins over radio and stops future automatic downloads");
        (await post(owner,"/web/api/discovery",new DiscoveryCommand("start"),null)).EnsureSuccessStatusCode();await Until(async()=> (await Snapshot()).Loaded>=1);
        await Act("clear");await Until(async()=>!(await Snapshot()).Running);
        Check((await Room()).Track==null&&(await Room()).Queue.Length==0,"Explicitly clearing the room stops radio instead of restarting it as an exhausted queue");
        Check((await guest.GetFromJsonAsync<DiscoverySnapshot>("/web/api/discovery"))!.Result.Tracks.Length>0,"Other permitted room listeners can see the same discovery state");
        Console.WriteLine("PASS: discovery HTTP, rights, queue bounds, pause, cancellation, repeat history and manual source changes");
        async Task<DiscoverySnapshot> Snapshot()=>(await owner.GetFromJsonAsync<DiscoverySnapshot>("/web/api/discovery"))!;
        async Task<CollabRoomState> Room()=>(await owner.GetFromJsonAsync<CollabRoomState>("/web/api/room"))!;
        async Task Act(string action){var room=await Room();(await post(owner,"/web/api/room",new CollabRoomCommand(action,room.Revision,Guid.NewGuid()),null)).EnsureSuccessStatusCode();}
    }
    private static async Task Until(Func<Task<bool>> condition){var end=DateTime.UtcNow.AddSeconds(35);while(!await condition()){if(DateTime.UtcNow>end)throw new TimeoutException("Discovery state did not settle");await Task.Delay(100);}}
    private static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS: "+message);}
}
