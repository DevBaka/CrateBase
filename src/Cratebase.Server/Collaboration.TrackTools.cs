using System.Collections.Concurrent;
using Cratebase.Analysis;
using Cratebase.Core.Models;
using Microsoft.AspNetCore.Http;
namespace Cratebase.Server;
public sealed record CollabCue(Guid Id,double PositionMs,string Name);
public sealed record CollabTrackEdit(CollabPersonalTags? Metadata=null,CollabCue[]? Cues=null);
public sealed partial class Collaboration
{
    private readonly ConcurrentDictionary<string,Task<WaveformData?>> playerWaves=new();private readonly SemaphoreSlim waveGate=new(1,1);
    private async Task HandleTrackToolsAsync(HttpContext context,CollabGrant grant,PlaylistNode[] scope,ServerSettings settings,Action changed)
    {
        if(!grant.Rights.Stream)throw new UnauthorizedAccessException("Waveform benötigt Streaming-Recht.");
        var ct=context.RequestAborted;if(!long.TryParse(context.Request.Query["track"],out var id))throw new ArgumentException("Track fehlt.");var track=await ListeningTrack(id,grant,scope,ct);
        if(HttpMethods.IsPost(context.Request.Method))
        {
            if(!grant.Rights.ApplyLibraryTags)throw new UnauthorizedAccessException("Metadaten-/Cue-Bearbeitung ist für diese Einladung nicht erlaubt.");
            var edit=await context.Request.ReadFromJsonAsync<CollabTrackEdit>(ct)??throw new ArgumentException("Änderung fehlt.");
            if(edit.Cues is {} cues&&(cues.Length>32||cues.Any(c=>c.Id==Guid.Empty||!double.IsFinite(c.PositionMs)||c.PositionMs<0||c.PositionMs>track.DurationMs||string.IsNullOrWhiteSpace(c.Name)||c.Name.Length>80)||cues.Select(c=>c.Id).Distinct().Count()!=cues.Length))throw new ArgumentException("Maximal 32 gültige Cratebase-Cues innerhalb des Tracks.");
            if(edit.Metadata is {} metadata){ValidateTags(metadata);await ApplyReviewToLibraryAsync(grant,id,metadata,ct);}
            if(edit.Cues!=null)await ChangeAsync(s=>s.TrackCues[id]=edit.Cues.OrderBy(c=>c.PositionMs).ToList(),ct);
            changed();track=(await tracks.GetByIdAsync(id,ct))!;
        }
        var state=await ReadAsync(ct);var root=(await roots.GetAllAsync(ct)).First(r=>r.Id==track.LibraryRootId);var path=LibraryServer.ContainedPath(root.Path,track.RelativePath);var file=new FileInfo(path);
        if(!file.Exists)throw new FileNotFoundException("Audio nicht erreichbar.");
        var key=$"{id}|{file.Length}|{file.LastWriteTimeUtc.Ticks}";
        if(playerWaves.Count>128)foreach(var old in playerWaves.Where(p=>p.Value.IsCompleted).Take(64))playerWaves.TryRemove(old.Key,out _);
        var task=playerWaves.GetOrAdd(key,_=>Task.Run(async()=>{using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(4));await waveGate.WaitAsync(timeout.Token);try{var cache=new FileWaveformCache(Path.Combine(WebStateDirectory,"waveforms"));var fingerprint=new Track{Id=id,LibraryRootId=track.LibraryRootId,RelativePath=track.RelativePath,FileSizeBytes=file.Length,FileModifiedAtUtc=file.LastWriteTimeUtc};var data=await cache.TryLoadAsync(fingerprint,timeout.Token);if(data==null){data=await new FfmpegWaveformGenerator(settings.FfmpegPath,1600).GenerateAsync(path,timeout.Token);if(data!=null)await cache.SaveAsync(fingerprint,data,timeout.Token);}return data;}finally{waveGate.Release();}}));
        var wave=task.IsCompletedSuccessfully?task.Result:null;var error=task.IsFaulted?"Waveform konnte nicht analysiert werden.":null;if(task.IsFaulted)_=task.Exception;
        await context.Response.WriteAsJsonAsync(new{track=SharedDto(track,state),cues=state.TrackCues.GetValueOrDefault(id)??[],pending=!task.IsCompleted,error,editable=grant.Rights.ApplyLibraryTags,wave=wave?.Columns.Select(c=>new[]{c.Low,c.Mid,c.High})},ct);
    }
}
