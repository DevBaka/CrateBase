using System.Collections.Concurrent;
using System.Text.Json;
using Cratebase.Analysis;
using Microsoft.AspNetCore.Http;
namespace Cratebase.Server;

public sealed record DiscoveryCommand(string Action="status",MusicDiscoveryRequest? Search=null,string? VideoId=null);
public sealed record DiscoverySnapshot(MusicDiscoveryResult Result,bool Running,string Status,int Loaded);

public sealed partial class Collaboration
{
    private sealed class DiscoverySession
    {
        public readonly SemaphoreSlim Gate=new(1,1);
        public MusicDiscoveryResult Result=new([],"");
        public MusicDiscoveryRequest? Request;
        public CancellationTokenSource? Cancel;
        public Task? Task;
        public string Status="Genre oder öffentliche Playlist auswählen.";
        public int Loaded;
    }
    private readonly ConcurrentDictionary<long,DiscoverySession> discoverySessions=new();
    private readonly SemaphoreSlim discoverySearchGate=new(1,1);
    private readonly SemaphoreSlim discoveryHistoryGate=new(1,1);
    private static string DiscoveryUv=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","bootstrap","uv","uv.exe");
    internal Func<MusicDiscoveryRequest,CancellationToken,Task<MusicDiscoveryResult>> DiscoveryCatalog {get;set;}=(request,ct)=>new MusicDiscovery(DiscoveryUv).FindAsync(request,ct);
    private static string DiscoveryIdentity(MusicDiscoveryTrack track)=>track.Artist.Trim().ToUpperInvariant()+"|"+track.Title.Trim().ToUpperInvariant();
    private sealed record DiscoverySeen(string[] Ids,string[] Songs);

    public async Task<DiscoverySnapshot> DesktopDiscoveryAsync(long root,DiscoveryCommand command,ServerSettings settings,StreamCache cache,Action changed,CancellationToken ct=default)
        =>await DiscoveryAsync(await NativeGrant(ct,root),command,settings,cache,changed,ct);

    private async Task HandleDiscoveryAsync(HttpContext context,CollabGrant grant,ServerSettings settings,StreamCache cache,Action changed)
    {
        var command=HttpMethods.IsPost(context.Request.Method)?await context.Request.ReadFromJsonAsync<DiscoveryCommand>(context.RequestAborted)??throw new ArgumentException("Entdecken-Aktion fehlt."):new();
        await context.Response.WriteAsJsonAsync(await DiscoveryAsync(grant,command,settings,cache,changed,context.RequestAborted),context.RequestAborted);
    }
    private async Task<DiscoverySnapshot> DiscoveryAsync(CollabGrant grant,DiscoveryCommand command,ServerSettings settings,StreamCache cache,Action changed,CancellationToken ct)
    {
        if(!grant.Rights.Stream||!grant.Rights.ListenTogether)throw new UnauthorizedAccessException("Gemeinsames Hören ist für diese Einladung nicht freigegeben.");
        if(command.Action is not("status" or "search" or "start" or "stop" or "enqueue"))throw new ArgumentException("Unbekannte Entdecken-Aktion.");
        if(command.Action!="status"&&(!grant.Rights.QueueLinks||!settings.AllowListeningDownloads))throw new UnauthorizedAccessException("Link-Downloads beim Besitzer unter Handy-Server freigeben.");
        var session=discoverySessions.GetOrAdd(grant.RootId,_=>new());
        if(command.Action=="status")return Snapshot();
        if(!await session.Gate.WaitAsync(0,ct))throw new ArgumentException("Die Entdecken-Abfrage läuft bereits.");
        try
        {
            if(command.Action=="stop"){await StopDiscovery(session);session.Status="Autoplay gestoppt. Bereits eingereihte Titel bleiben erhalten.";}
            if(command.Action=="search")
            {
                var request=command.Search??throw new ArgumentException("Suchbegriff fehlt.");request.Validate();
                await StopDiscovery(session);session.Result=new([],"");session.Request=null;session.Status="YouTube Music wird abgefragt …";
                var history=await ReadDiscoveryHistory(ct);
                if(!await discoverySearchGate.WaitAsync(0,ct))throw new ArgumentException("Eine Musiksuche läuft bereits. Bitte kurz warten.");
                try{session.Result=await DiscoveryCatalog(request with{Exclude=history.Ids},ct);session.Request=request;session.Loaded=0;session.Status=session.Result.Tracks.Length==0?"Keine neuen passenden Katalogsongs gefunden. Suchbegriff, Jahr oder Playlist ändern.":$"{session.Result.Tracks.Length} neue Kandidaten · noch nichts heruntergeladen.";}
                finally{discoverySearchGate.Release();}
            }
            if(command.Action is "start" or "enqueue")
            {
                if(session.Task is {IsCompleted:false})throw new ArgumentException("Autoplay läuft bereits. Zum Ändern zuerst stoppen.");
                if(!(await ReadAsync(ct)).Collections.Any(c=>c.RootId==grant.RootId))throw new ArgumentException("Eine gemeinsame Collection als Lobby auswählen.");
                var chosen=command.VideoId==null?null:session.Result.Tracks.FirstOrDefault(t=>t.VideoId==command.VideoId)??throw new ArgumentException("Kandidat fehlt; Suche aktualisieren.");
                var candidates=chosen==null?session.Result.Tracks:[chosen];
                if(candidates.Length==0)throw new ArgumentException("Zuerst Musik suchen.");
                session.Cancel?.Dispose();session.Cancel=new();session.Loaded=0;
                session.Status=command.Action=="start"?"Radio startet, sobald der erste Titel bereit ist …":"Titel wird geladen …";
                session.Task=Task.Run(()=>RunDiscovery(session,grant,candidates,command.Action=="start",settings,cache,changed,session.Cancel.Token));
            }
            return Snapshot();
        }
        catch(Exception ex){session.Status=ex is OperationCanceledException?"Suche abgebrochen.":ex.Message;throw;}
        finally{session.Gate.Release();}
        DiscoverySnapshot Snapshot()=>new(session.Result,session.Task is {IsCompleted:false},session.Status,session.Loaded);
    }
    private static async Task StopDiscovery(DiscoverySession session)
    {
        session.Cancel?.Cancel();if(session.Task!=null)try{await session.Task.WaitAsync(TimeSpan.FromSeconds(8));}catch(OperationCanceledException){}catch(TimeoutException){throw new IOException("Download wird noch beendet. Bitte kurz warten.");}
    }
    private async Task StopDiscoveryAsync()
    {
        foreach(var session in discoverySessions.Values)session.Cancel?.Cancel();
        try{await Task.WhenAll(discoverySessions.Values.Where(s=>s.Task!=null).Select(s=>s.Task!)).WaitAsync(TimeSpan.FromSeconds(8));}catch(Exception ex) when(ex is OperationCanceledException or TimeoutException){}
    }

    private async Task<DiscoverySeen> ReadDiscoveryHistory(CancellationToken ct)
    {
        try{return JsonSerializer.Deserialize<DiscoverySeen>(await state.ReadAsync("music-discovery-seen-v1",ct)??"null")??new([],[]);}catch(JsonException){return new([],[]);}
    }
    private async Task RememberDiscovery(MusicDiscoveryTrack track,CancellationToken ct)
    {
        await discoveryHistoryGate.WaitAsync(ct);try{var seen=await ReadDiscoveryHistory(ct);await state.WriteAsync("music-discovery-seen-v1",JsonSerializer.Serialize(new DiscoverySeen(seen.Ids.Append(track.VideoId).Distinct().TakeLast(1000).ToArray(),seen.Songs.Append(DiscoveryIdentity(track)).Distinct().TakeLast(1000).ToArray())),ct);}finally{discoveryHistoryGate.Release();}
    }
    private async Task RunDiscovery(DiscoverySession session,CollabGrant grant,MusicDiscoveryTrack[] initial,bool autoplay,ServerSettings settings,StreamCache cache,Action changed,CancellationToken ct)
    {
        var pending=new Queue<MusicDiscoveryTrack>(initial);var owned=new HashSet<long>();var first=true;var refreshes=0;MusicDiscoveryTrack? last=null;LinkJob? ownedJob=null;
        try
        {
            var initialRoom=await LocalRoom(grant,null,cache,settings,ct);var startingTrack=initialRoom.Track?.Id;
            while(true)
            {
                ct.ThrowIfCancellationRequested();
                var active=RoomGrant(await ReadAsync(ct),grant.Id)??throw new UnauthorizedAccessException("Einladung wurde widerrufen.");
                if(!active.Rights.Stream||!active.Rights.ListenTogether||!active.Rights.QueueLinks||!settings.AllowListeningDownloads)throw new UnauthorizedAccessException("Download-Freigabe wurde widerrufen.");
                var room=await LocalRoom(active,null,cache,settings,ct);
                if(autoplay&&!first&&room.Track!=null&&!owned.Contains(room.Track.Id)){session.Status="Autoplay beendet: Eine andere Musikquelle wurde gestartet.";return;}
                if(autoplay&&!first&&room.Track==null&&room.Queue.Length==0){session.Status="Autoplay beendet: Warteschlange wurde geleert.";return;}
                if(autoplay&&!first&&room.PlaybackMode!="order"){session.Status="Autoplay beendet: Wiedergabemodus wurde geändert.";return;}
                if(autoplay&&!first&&room.Track!=null&&(!room.Playing||room.Queue.Length-room.Index-1>=2))
                {session.Status=room.Playing?"Autoplay aktiv · maximal zwei Titel vorausgeladen.":"Autoplay wartet · Wiedergabe pausiert.";await Task.Delay(1500,ct);continue;}
                if(pending.Count==0)
                {
                    if(!autoplay||last==null||++refreshes>3){session.Status="Alle neuen Kandidaten verarbeitet. Neue Suche für weitere Musik starten.";return;}
                    session.Status="Weitere YouTube-Music-Radio-Vorschläge werden gesucht …";
                    var seen=await ReadDiscoveryHistory(ct);
                    await discoverySearchGate.WaitAsync(ct);
                    try{var more=await DiscoveryCatalog(new(last.VideoId,"radio",IncludeMusicVideos:session.Request?.IncludeMusicVideos==true,Exclude:seen.Ids),ct);foreach(var candidate in more.Tracks)pending.Enqueue(candidate);}
                    finally{discoverySearchGate.Release();}
                    continue;
                }
                var track=pending.Dequeue();var history=await ReadDiscoveryHistory(ct);
                if(autoplay&&(history.Ids.Contains(track.VideoId)||history.Songs.Contains(DiscoveryIdentity(track))))continue;
                // Reserve the shared downloader without blocking the audio/room lock.
                if(linkGate.CurrentCount==0){pending.Enqueue(track);session.Status="Wartet auf den laufenden Link-Download …";await Task.Delay(1500,ct);continue;}
                var jobId=Guid.NewGuid();var context=new DefaultHttpContext();context.RequestAborted=ct;context.Request.Method="POST";context.Request.ContentType="application/json";context.Response.Body=new MemoryStream();
                context.Items["music-discovery-track"]=track;
                context.Request.Body=new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(new LinkRequest(track.Url,Play:autoplay&&first,JobId:jobId,PreserveAudio:true,ResumeIfEnded:autoplay)));
                try{await HandleLinkAsync(context,active,settings,cache,changed);}catch(ArgumentException) when(linkGate.CurrentCount==0){pending.Enqueue(track);await Task.Delay(1500,ct);continue;}
                ownedJob=linkJobs[grant.RootId];if(ownedJob.Id!=jobId)throw new IOException("Download wurde inzwischen ersetzt.");
                using var cancel=ct.Register(()=>ownedJob.Cancel.Cancel());
                await RememberDiscovery(track,ct);last=track;
                while(ownedJob.Task is {IsCompleted:false})
                {
                    session.Status=$"{track.Artist} · {track.Title}: {ownedJob.State}";
                    await Task.Delay(750,ct);
                    // A manual source change during loading must win over the radio.
                    var current=await LocalRoom(active,null,cache,settings,ct);
                    if(autoplay&&!first&&current.Track==null&&current.Queue.Length==0)throw new OperationCanceledException("Warteschlange geleert.");
                    if(autoplay&&current.Track is {} currentTrack&&currentTrack.Id!=ownedJob.TrackId&&(first?currentTrack.Id!=startingTrack:!owned.Contains(currentTrack.Id)))throw new OperationCanceledException("Andere Quelle gestartet.");
                }
                if(ownedJob.Completed>0&&ownedJob.TrackId is {} id){owned.Add(id);session.Loaded++;first=false;refreshes=0;}
                else session.Status=ownedJob.State;
                if(!autoplay){session.Status=ownedJob.State;return;}
                // Per-item failure is visible, but does not stop radio after a single unavailable track.
                if(ownedJob.Completed==0)await Task.Delay(1000,ct);
            }
        }
        catch(OperationCanceledException){ownedJob?.Cancel.Cancel();if(ownedJob?.Task!=null)try{await ownedJob.Task.WaitAsync(TimeSpan.FromSeconds(5));}catch(TimeoutException){}session.Status="Autoplay gestoppt.";}
        catch(Exception ex){ownedJob?.Cancel.Cancel();session.Status="Entdecken angehalten: "+ex.Message;}
    }
}
