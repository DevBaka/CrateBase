using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    internal async Task StopRoomsAsync()
    {
        foreach(var root in localSessionSources.Keys)await RemoveLocalSessionSourcesAsync(root);
        Task[] pending;
        await roomGate.WaitAsync();try{foreach(var archive in archives.Values)archive.Cancel.Cancel();foreach(var job in linkJobs.Values)job.Cancel.Cancel();foreach(var room in rooms.Values){room.Source?.ShuffleCancel?.Cancel();room.MixCancel?.Cancel();}pending=rooms.Values.Where(r=>r.MixJob!=null).Select(r=>(Task)r.MixJob!).Concat(linkJobs.Values.Where(j=>j.Task!=null).Select(j=>j.Task!)).Concat(archives.Values.Where(j=>j.Task!=null).Select(j=>j.Task!)).ToArray();rooms.Clear();roomSources.Clear();}finally{roomGate.Release();}
        try{await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(5));}catch(Exception ex) when(ex is OperationCanceledException or TimeoutException or IOException or ArgumentException){}
        sessionSources.Clear();SessionPeers.Clear();sessionAliases.Clear();sessionTrackGrants.Clear();
    }
    private async Task PrepareRoomMix(Room room,Track? a,CollabGrant grant,PlaylistNode[] scope,ServerSettings settings,StreamCache streamCache,CancellationToken ct)
    {
        if(room.MixStyle=="off"||a==null){room.MixActive=false;return;}
        if(room.Mode=="dj"&&room.Source==null)room.Source=new RoomSource(grant.Id,grant.RootId,"",a.Id,null){Label="Hörraum-Collection"};
        await OrderDjQueueAsync(room,a,grant,scope,ct);
        while(room.Index+1<room.Queue.Count&&PlaybackIdentity.Same(a,await ListeningTrack(room.Queue[room.Index+1].TrackId,grant,scope,ct))){room.Queue.RemoveAt(room.Index+1);room.Revision++;}
        if(room.Index+1>=room.Queue.Count&&room.Source!=null&&room.Mode!="off")
        {
            var automatic=await ContinueRoomAsync(room,grant,ct);
            if(automatic!=null){room.Queue.Add(new(Guid.NewGuid(),automatic.Id,"Automatisch",automatic.DisplayTitle,automatic.DisplayArtist,Automatic:true));room.Revision++;}
        }
        if(room.Index+1>=room.Queue.Count){room.MixActive=false;room.MixCancel?.Cancel();room.MixJob=null;room.MixKey=null;return;}
        var b=await ListeningTrack(room.Queue[room.Index+1].TrackId,grant,scope,ct);
        if(room.Mode=="dj"&&!double.IsFinite(DjCost(a,b))&&room.Source!=null&&PendingRoomCount(room)<PendingRoomLimit)
        {
            var replacement=await ContinueRoomAsync(room,grant,ct,true);
            if(replacement!=null&&double.IsFinite(DjCost(a,replacement)))
            {
                var suggestion=new CollabRoomEntry(Guid.NewGuid(),replacement.Id,"DJ-Automatik",replacement.DisplayTitle,replacement.DisplayArtist,Automatic:true);
                if(room.Queue[room.Index+1].Automatic)room.Queue[room.Index+1]=suggestion;else room.Queue.Insert(room.Index+1,suggestion);
                room.Revision++;b=replacement;
            }
        }
        if(room.MixNext!=b.Id){room.Markers=null;room.MixActive=false;room.MixNext=b.Id;}
        var localRoots=await roots.GetAllAsync(ct);
        string PathFor(Track t)=>LibraryServer.ContainedPath(localRoots.First(r=>r.Id==t.LibraryRootId).Path,t.RelativePath);
        var pa=PathFor(a);var pb=PathFor(b);var fa=new FileInfo(pa);var fb=new FileInfo(pb);
        var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"mix-v7|{pa}|{pb}|{a.Id}|{b.Id}|{a.Bpm}|{b.Bpm}|{a.DurationMs}|{b.DurationMs}|{fa.Length}|{fa.LastWriteTimeUtc.Ticks}|{fb.Length}|{fb.LastWriteTimeUtc.Ticks}|{room.MixStyle}|{JsonSerializer.Serialize(room.Markers)}")));
        if(key!=room.MixKey)
        {
            room.MixCancel?.Cancel();room.MixCancel?.Dispose();room.MixCancel=new(TimeSpan.FromMinutes(3));room.MixActive=false;room.MixKey=key;
            var token=room.MixCancel.Token;var style=room.MixStyle;var markers=room.Markers;
            var folder=System.IO.Path.Combine(cacheDirectory??System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","collab-cache"),"automix");
            room.MixJob=Task.Run(async()=>
            {
                var result=await RoomMixRenderer.Prepare(key,folder,pa,pb,a,b,style,markers,settings.FfmpegPath,token);
                // Publish only after the default browser stream is ready. Otherwise replacing
                // a playing source can wait for an entire song to transcode and cause silence.
                await streamCache.PrepareAsync(result.File,160,settings,token);
                return result;
            });
        }
        if(room.MixJob?.IsCompletedSuccessfully==true&&room.Position(DateTime.UtcNow)<room.MixJob.Result.Info.Markers.StartMs-3000)room.MixActive=true;
        if(room.MixJob?.IsFaulted==true)_=room.MixJob.Exception;
    }
    private async Task HandleAutomixAsync(HttpContext context,CollabGrant grant,PlaylistNode[] scope,StreamCache cache,ServerSettings settings)
    {
        if(!grant.Rights.Stream||!grant.Rights.ListenTogether)throw new UnauthorizedAccessException();
        var ct=context.RequestAborted;
        await roomGate.WaitAsync(ct);
        RoomMixResult? result=null;RoomMixInfo? active=null;string status="Automix aus";string style="off";
        try
        {
            if(rooms.TryGetValue(grant.RootId,out var room))
            {
                style=room.MixStyle;
                if(room.MixJob?.IsCompletedSuccessfully==true){result=room.MixJob.Result;active=room.MixActive?result.Info:null;status=room.MixActive?"Bereit":"Vorschlag bereit; für diesen Durchlauf zu spät. Nächster Start nutzt die Analyse.";}
                else if(room.MixJob?.IsFaulted==true)status="Normale Wiedergabe: "+room.MixJob.Exception!.GetBaseException().Message;
                else if(room.MixJob!=null)status="Audio-/Phrasenanalyse und Stream-Vorbereitung laufen; Wiedergabe läuft weiter.";
                else if(style!="off")status="Nächsten Track auswählen oder automatische Fortsetzung aktivieren.";
            }
            if(result!=null){await ListeningTrack(result.Info.TrackId,grant,scope,ct);await ListeningTrack(result.Info.NextTrackId,grant,scope,ct);}
        }
        finally{roomGate.Release();}
        var route=context.Request.Path.Value??"";
        if(route=="/api/collab/v1/automix")
        {await context.Response.WriteAsJsonAsync(new{style,status,active,plan=result?.Info,waveA=result?.WaveA,waveB=result?.WaveB,durationA=result?.DurationA,durationB=result?.DurationB},ct);return;}
        if(result==null||active==null&&!route.StartsWith("/api/collab/v1/mix-preview/",StringComparison.Ordinal)||!route.EndsWith("/"+result.Info.Key,StringComparison.Ordinal))throw new KeyNotFoundException("Übergang nicht aktiv.");
        // Resolve A as well: source revocation must also invalidate a previously rendered derivative.
        await roomGate.WaitAsync(ct);try{if(!rooms.TryGetValue(grant.RootId,out var room)||room.Index<0)throw new KeyNotFoundException();await ListeningTrack(result.Info.TrackId,grant,scope,ct);}finally{roomGate.Release();}
        var bitrate=int.TryParse(context.Request.Query["bitrate"],out var value)?value:160;
        var output=await cache.PrepareAsync(result.File,bitrate,settings,ct);
        await Results.File(new FileStream(output,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true),"audio/mpeg",enableRangeProcessing:true).ExecuteAsync(context);
    }
}
