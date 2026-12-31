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
        await StopDiscoveryAsync();
        Task[] pending;
        await roomGate.WaitAsync();try{foreach(var pair in rooms)await SaveRoomResume(pair.Key,pair.Value,true);foreach(var archive in archives.Values)archive.Cancel.Cancel();foreach(var job in linkJobs.Values)job.Cancel.Cancel();foreach(var room in rooms.Values){CancelSessionResume(room);room.Source?.ShuffleCancel?.Cancel();room.MixCancel?.Cancel();room.AdvisorCancel?.Cancel();}pending=rooms.Values.Where(r=>r.MixJob!=null).Select(r=>(Task)r.MixJob!).Concat(linkJobs.Values.Where(j=>j.Task!=null).Select(j=>j.Task!)).Concat(archives.Values.Where(j=>j.Task!=null).Select(j=>j.Task!)).ToArray();rooms.Clear();roomSources.Clear();}finally{roomGate.Release();}
        foreach(var root in localSessionSources.Keys)await RemoveLocalSessionSourcesAsync(root,forgetSelection:false);
        try{await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(5));}catch(Exception ex) when(ex is OperationCanceledException or TimeoutException or IOException or ArgumentException){}
        sessionSources.Clear();SessionPeers.Clear();sessionAliases.Clear();sessionTrackGrants.Clear();
    }
    private async Task PrepareRoomMix(Room room,Track? a,CollabGrant grant,PlaylistNode[] scope,ServerSettings settings,StreamCache streamCache,CancellationToken ct)
    {
        if(room.MixStyle=="off"&&a!=null)await EnsureDefaultRadioSource(room,a,grant,settings,ct);
        if(room.MixStyle=="off"||a==null){room.MixActive=false;return;}
        var currentOccurrence=room.Index>=0&&room.Index<room.Queue.Count?room.Queue[room.Index].Id:(Guid?)null;
        if(room.ContinuityEntry!=null&&(room.ContinuityEntry!=currentOccurrence||room.Index+1>=room.Queue.Count||room.Queue[room.Index+1].TrackId!=room.MixNext))room.ContinuityEntry=null;
        if(room.ContinuityEntry!=null&&room.MixJob!=null){
            if(room.MixJob.IsCompletedSuccessfully&&room.Position(DateTime.UtcNow)<room.MixJob.Result.Info.Markers.StartMs)room.MixActive=true;
            if(room.MixJob.IsFaulted){
                _=room.MixJob.Exception;room.ContinuityEntry=null;room.MixActive=false;
                room.MixSelectionNote="Ausweichübergang fehlgeschlagen; anderer Kandidat wird gesucht.";
            }else return;
        }
        // Once audible, keep this exact pair/render pinned until its handoff. Queue edits may
        // prepare later material but must never replace the stream in the middle of a bass trade.
        if(room.MixActive&&room.MixJob?.IsCompletedSuccessfully==true&&room.Position(DateTime.UtcNow)>=room.MixJob.Result.Info.Markers.StartMs)return;
        // A prefilled automatic queue can survive source changes and restarts.
        // Apply the room-wide recording memory before activating its next mix.
        while(room.Index+1<room.Queue.Count&&room.Queue[room.Index+1].Automatic&&
            room.Queue[room.Index+1].Id!=room.LoggedIncomingHistoryEntry&&
            RecentlyAudible(room,await ListeningTrack(room.Queue[room.Index+1].TrackId,grant,scope,ct),room.Source))
        {room.Queue.RemoveAt(room.Index+1);room.Revision++;room.MixCancel?.Cancel();room.MixJob=null;room.MixKey=null;room.MixActive=false;}
        if(ActivatePreparedMix(room,a))return;
        await EnsureDefaultRadioSource(room,a,grant,settings,ct);
        var occurrence=room.Index>=0&&room.Index<room.Queue.Count?room.Queue[room.Index].Id:(Guid?)null;
        if(room.MixSelectionEntry!=occurrence){room.MixSelectionEntry=occurrence;room.RejectedMixTracks.Clear();room.MixSelectionNote=null;}
        if(settings.AutoDjCandidateRetry)await RetryUnsuitableMixAsync(room,a,grant,scope,ct);
        await OrderDjQueueAsync(room,a,grant,scope,ct);
        await ApplyLiveAdvisorAsync(room,a,grant,ct);
        while(room.Index+1<room.Queue.Count&&PlaybackIdentity.Same(a,await ListeningTrack(room.Queue[room.Index+1].TrackId,grant,scope,ct))){room.Queue.RemoveAt(room.Index+1);room.Revision++;}
        if(room.Index+1>=room.Queue.Count&&room.Source!=null&&room.Mode!="off")
        {
            var automatic=await ContinueRoomAsync(room,grant,ct);
            if(automatic!=null){room.Queue.Add(new(Guid.NewGuid(),automatic.Id,"Automatisch",automatic.DisplayTitle,automatic.DisplayArtist,Automatic:true));room.Revision++;}
        }
        if(room.Index+1>=room.Queue.Count){room.MixActive=false;room.MixCancel?.Cancel();room.MixJob=null;room.MixKey=null;return;}
        var b=await RoomDuration(await ListeningTrack(room.Queue[room.Index+1].TrackId,grant,scope,ct),settings,ct);
        var analysisDeadline=Math.Max(60000,8*240000/a.Bpm.GetValueOrDefault(120)); // preparation watchdog, not the musical mix length
        var analysisLate=a.DurationMs-room.Position(DateTime.UtcNow)<analysisDeadline;
        var pendingTooLate=analysisLate&&(a.DurationMs-room.Position(DateTime.UtcNow)<35000||DateTime.UtcNow-room.MixStartedUtc>=TimeSpan.FromSeconds(30));
        var needsFallback=room.DjSettings.RunsAutonomously&&room.Mode!="off"&&room.Markers==null&&room.MixJob!=null&&!room.MixActive&&
            (room.MixJob.IsFaulted||room.MixJob.IsCanceled||room.MixJob.IsCompletedSuccessfully&&room.MixJob.Result.Info.RequiresReview||!room.MixJob.IsCompleted&&pendingTooLate)&&
            (room.RejectedMixTracks.Count>=24||analysisLate||room.MixSelectionNote?.Contains("kein weiterer passender Kandidat")==true);
        if(needsFallback){
            var allRoots=await roots.GetAllAsync(ct);string SourcePath(Track t)=>LibraryServer.ContainedPath(allRoots.First(r=>r.Id==t.LibraryRootId).Path,t.RelativePath);
            var fallbackKey=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("continuity|"+Guid.NewGuid().ToString("N"))));var fallbackDirectory=System.IO.Path.Combine(cacheDirectory??System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","collab-cache"),"automix");
            room.MixCancel?.Cancel();room.MixCancel?.Dispose();room.MixCancel=new(TimeSpan.FromSeconds(45));var fallbackToken=room.MixCancel.Token;
            room.ContinuityEntry=currentOccurrence;room.MixNext=b.Id;room.MixKey=fallbackKey;room.MixStartedUtc=DateTime.UtcNow;
            var sourceA=SourcePath(a);var sourceB=SourcePath(b);
            room.MixJob=Task.Run(()=>RoomMixRenderer.PrepareContinuity(fallbackKey,fallbackDirectory,sourceA,sourceB,a,b,settings.FfmpegPath,fallbackToken,()=>{
                var position=room.Position(DateTime.UtcNow);
                return position+(room.Playing?Math.Min(6000,Math.Max(1000,a.DurationMs-position-2000)):1000);
            },requireSingleRhythm:room.Mode=="dj"));
            room.MixSelectionNote="DJ-Automatik: kein weiterer bestätigter langer Mix; pegelgeführte Überblendung wird vorbereitet.";return;
        }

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
        if(room.MixKey==null)room.EarliestMixStart=Math.Ceiling((room.Position(DateTime.UtcNow)+8000)/1000)*1000;
        var localRoots=await roots.GetAllAsync(ct);
        string PathFor(Track t)=>LibraryServer.ContainedPath(localRoots.First(r=>r.Id==t.LibraryRootId).Path,t.RelativePath);
        var pa=PathFor(a);var pb=PathFor(b);var fa=new FileInfo(pa);var fb=new FileInfo(pb);
        var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"mix-v48-varispeed-and-single-rhythm-fallback|{pa}|{pb}|{a.Id}|{b.Id}|{a.Bpm}|{b.Bpm}|{a.DurationMs}|{b.DurationMs}|{fa.Length}|{fa.LastWriteTimeUtc.Ticks}|{fb.Length}|{fb.LastWriteTimeUtc.Ticks}|{room.MixStyle}|{room.DjSettings.StemAnalysis}|{settings.AutoStemBeatSync}|{room.DjSettings.OverlapBars}|{room.EarliestMixStart}|{JsonSerializer.Serialize(room.Markers)}|{JsonSerializer.Serialize(room.BeatAnchor)}")));
        if(key!=room.MixKey)
        {
            room.ApprovedMixKey=null;
            room.MixCancel?.Cancel();room.MixCancel?.Dispose();room.MixCancel=new(TimeSpan.FromMinutes(3));room.MixActive=false;room.MixKey=key;
            room.MixStartedUtc=DateTime.UtcNow;
            var token=room.MixCancel.Token;var style=room.MixStyle;var markers=room.Markers;var earliest=room.EarliestMixStart;
            var stemAnalysis=room.DjSettings.StemAnalysis;var anchor=room.BeatAnchor;var requestedBars=room.DjSettings.OverlapBars;
            var pinned=rooms.Values.Select(r=>r.MixKey).OfType<string>().Concat(rooms.Values.Where(r=>r.MixJob?.IsCompletedSuccessfully==true).Select(r=>r.MixJob!.Result.Info.Key)).Append(key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var folder=System.IO.Path.Combine(cacheDirectory??System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","collab-cache"),"automix");
            room.MixJob=Task.Run(async()=>
            {
                using var warming=CancellationTokenSource.CreateLinkedTokenSource(token);
                // Continuous radio/native playback decodes the originals and
                // the mix directly. It does not consume four cached MP3 files.
                var originalReady=settings.ContinuousRoomAudioEnabled?Task.CompletedTask:Task.Run(async()=>{foreach(var bitrate in StreamCache.Bitrates)await streamCache.PrepareAsync(pb,bitrate,settings,warming.Token);},warming.Token);
                try
                {
                var result=await RoomMixRenderer.Prepare(key,folder,pa,pb,a,b,style,markers,settings.FfmpegPath,token,earliest,pinned,stemAnalysis,settings.AutoStemBeatSync,anchor,requestedBars,deferRejectedRender:true,earliestReadyStart:()=>Math.Ceiling((room.Position(DateTime.UtcNow)+20000)/1000)*1000);
                // Publish only after the default browser stream is ready. Otherwise replacing
                // a playing source can wait for an entire song to transcode and cause silence.
                // Every offered profile must be ready before publishing the mix.
                // Preparing only 160 caused 256/320 listeners to wait for a new
                // full-file encode exactly when the source changed.
                if(result.Info.RequiresReview){await File.WriteAllTextAsync(System.IO.Path.Combine(folder,key+".rejected.json"),JsonSerializer.Serialize(result.Info),token);foreach(var expired in new DirectoryInfo(folder).EnumerateFiles("*.rejected.json").OrderByDescending(f=>f.LastWriteTimeUtc).Skip(128)){try{expired.Delete();}catch(IOException){}}return result;}
                await originalReady;
                // A blocked proposal is preview-only; do not encode four full
                // derivative files before trying a better automatic candidate.
                if(!settings.ContinuousRoomAudioEnabled)foreach(var bitrate in StreamCache.Bitrates)await streamCache.PrepareAsync(result.File,bitrate,settings,token);
                return result;
                }
                finally{warming.Cancel();try{await originalReady;}catch(Exception){} }
            });
        }
        ActivatePreparedMix(room,a);
        if(room.MixJob?.IsFaulted==true)_=room.MixJob.Exception;
    }
    private bool ActivatePreparedMix(Room room,Track current)
    {
        if(room.MixJob?.IsCompletedSuccessfully!=true||room.MixJob.Result.Info.TrackId!=current.Id||room.Index+1>=room.Queue.Count||room.Queue[room.Index+1].TrackId!=room.MixJob.Result.Info.NextTrackId)return false;
        if(!room.MixActive&&room.MixJob?.IsCompletedSuccessfully==true&&((!room.DjSettings.ReviewWarnings&&!room.MixJob.Result.Info.RequiresReview)||(!room.MixJob.Result.Info.RequiresReview&&room.MixJob.Result.Info.Warnings?.Length==0)||room.ApprovedMixKey==room.MixJob.Result.Info.Key)){
            var ready=room.MixJob.Result;var position=room.Position(DateTime.UtcNow);
            if(position<ready.Info.Markers.StartMs-3000)room.MixActive=true;
            else if(room.Markers==null&&room.DjSettings.RunsAutonomously&&room.Mode!="off"){
                var recovered=PreparedMixScheduling.LaterPhrase(ready.Info,position);
                if(recovered!=null){room.MixJob=Task.FromResult(ready with{Info=recovered});room.MixActive=true;room.Revision++;room.MixSelectionNote="Geprüfter Mix spät fertig: nächster belegter Phraseneinstieg, Basswechsel und Fade-out bleiben erhalten.";}
                else{room.Revision++;room.ApprovedMixKey=null;room.PendingPreviewKey=null;room.MixJob=Task.FromResult(ready with{Info=ready.Info with{RequiresReview=true,Warnings=(ready.Info.Warnings??[]).Append("Startfrist verpasst; kein ausreichend langer belegter Phraseneinstieg mehr. Andere Alternative wird gesucht.").ToArray()}});room.MixSelectionNote="Mix zu spät fertig; nächste Alternative wird gesucht.";}
            }
        }
        return room.MixActive;
    }
    private async Task HandleAutomixAsync(HttpContext context,CollabGrant grant,PlaylistNode[] scope,StreamCache cache,ServerSettings settings)
    {
        if(!grant.Rights.Stream||!grant.Rights.ListenTogether)throw new UnauthorizedAccessException();
        var ct=context.RequestAborted;
        if(await ProxyTransitionRouteAsync(context,grant,ct))return;
        if(context.Request.Path=="/api/collab/v1/automix"&&context.Request.Query["desktop"]=="1")
        {
            var transition=await ReadLiveTransitionAsync(grant.RootId,ct);
            if(transition.Plan is {} plan){await ListeningTrack(plan.TrackId,grant,scope,ct);await ListeningTrack(plan.NextTrackId,grant,scope,ct);}
            await context.Response.WriteAsJsonAsync(transition,ct);return;
        }
        await roomGate.WaitAsync(ct);
        RoomMixResult? result=null;RoomMixInfo? active=null;string status="Automix aus";string style="off";
        LiveDjSettings? djSettings=null;bool awaitingApproval=false;
        try
        {
            if(rooms.TryGetValue(grant.RootId,out var room))
            {
                style=room.MixStyle;
                djSettings=room.DjSettings;var questionable=room.MixJob?.IsCompletedSuccessfully==true&&(room.MixJob.Result.Info.RequiresReview||room.DjSettings.ReviewWarnings&&room.MixJob.Result.Info.Warnings?.Length>0)&&room.ApprovedMixKey!=room.MixJob.Result.Info.Key;awaitingApproval=questionable&&!room.DjSettings.RunsAutonomously;
                if(room.MixJob?.IsCompletedSuccessfully==true){result=room.MixJob.Result;active=room.MixActive?result.Info:null;status=room.MixActive?"Bereit":questionable&&room.DjSettings.RunsAutonomously&&room.Mode=="dj"?"Autonom: ungeeigneter Mix wird ersetzt; keine Pflichtfreigabe.":questionable?"Vorschlag abgelehnt · aktuell keine weitere Analyse aktiv. Keine automatische Überblendung: Sync/Übergang muss geprüft und freigegeben werden.":"Vorschlag bereit; für diesen Durchlauf zu spät. Nächster Start nutzt die Analyse.";}
                else if(room.MixJob?.IsFaulted==true)status="Normale Wiedergabe: "+room.MixJob.Exception!.GetBaseException().Message;
                else if(room.MixJob!=null)status="Audio-/Phrasenanalyse und Stream-Vorbereitung laufen; Wiedergabe läuft weiter.";
                else if(style!="off")status="Nächsten Track auswählen oder automatische Fortsetzung aktivieren.";
            }
            if(result!=null){await ListeningTrack(result.Info.TrackId,grant,scope,ct);await ListeningTrack(result.Info.NextTrackId,grant,scope,ct);}
        }
        finally{roomGate.Release();}
        var route=context.Request.Path.Value??"";
        if(route=="/api/collab/v1/automix")
        {
            if(context.Request.Query["summary"]=="1"){await context.Response.WriteAsJsonAsync(new{style,status,active,plan=result?.Info,durationA=result?.DurationA,durationB=result?.DurationB,djSettings,awaitingApproval},ct);return;}if(awaitingApproval)status="Übergang wartet auf deine Freigabe. Ohne Freigabe spielt der Track normal weiter.";await context.Response.WriteAsJsonAsync(new{style,status,active,plan=result?.Info,waveA=result?.WaveA,waveB=result?.WaveB,durationA=result?.DurationA,durationB=result?.DurationB,djSettings,awaitingApproval},ct);return;}
        if(result==null||active==null&&!route.StartsWith("/api/collab/v1/mix-preview/",StringComparison.Ordinal)||!route.EndsWith("/"+result.Info.Key,StringComparison.Ordinal))throw new KeyNotFoundException("Übergang nicht aktiv.");
        // Resolve A as well: source revocation must also invalidate a previously rendered derivative.
        await roomGate.WaitAsync(ct);try{if(!rooms.TryGetValue(grant.RootId,out var room)||room.Index<0)throw new KeyNotFoundException();await ListeningTrack(result.Info.TrackId,grant,scope,ct);}finally{roomGate.Release();}
        var bitrate=int.TryParse(context.Request.Query["bitrate"],out var value)?value:160;
        if(result.Preview!=null)result=await result.Preview(ct);
        var output=await cache.PrepareAsync(result.File,bitrate,settings,ct);
        await Results.File(new FileStream(output,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true),"audio/mpeg",enableRangeProcessing:true).ExecuteAsync(context);
    }
}
