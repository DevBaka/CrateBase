using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http;
using Cratebase.Analysis;
using Cratebase.Core.Models;
using Cratebase.Tagging;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private sealed class LinkJob{public Guid Id=Guid.NewGuid();public CancellationTokenSource Cancel=new(TimeSpan.FromHours(2));public string State="Download läuft";public string Stage="Quelle laden";public int Total=1,Completed,Failed;public ConcurrentQueue<string> Errors=new();public bool ReadyToPlay;public string? Title;public long? TrackId;public Task? Task;}
    private readonly ConcurrentDictionary<long,LinkJob> linkJobs=new();private readonly SemaphoreSlim linkGate=new(1,1);
    internal Func<string,string,string,CancellationToken,bool,Task<string>> ListeningAudioLoader {get;set;}=(url,directory,ffmpeg,ct,preserve)=>new ListeningDownload(DiscoveryUv).DownloadAsync(url,directory,ffmpeg,ct,preserve);
    private sealed record LinkRequest(string? Url=null,bool Cancel=false,bool Playlist=false,int MaxItems=50,bool Play=false,Guid? JobId=null,bool PreserveAudio=false,bool ResumeIfEnded=false);
    private async Task HandleLinkAsync(HttpContext context,CollabGrant grant,ServerSettings settings,StreamCache cache,Action changed)
    {
        var ct=context.RequestAborted;
        if(!settings.AllowListeningDownloads||!grant.Rights.QueueLinks||!grant.Rights.Stream||!grant.Rights.ListenTogether)throw new UnauthorizedAccessException("Link-Downloads sind vom Besitzer nicht freigegeben.");
        if(HttpMethods.IsPost(context.Request.Method))
        {
            var request=await context.Request.ReadFromJsonAsync<LinkRequest>(ct)??throw new ArgumentException("Link fehlt.");
            if(request.Cancel){if(linkJobs.TryGetValue(grant.RootId,out var previous)&&(request.JobId==null||request.JobId==previous.Id))previous.Cancel.Cancel();}
            else
            {
                ListeningDownload.ValidateUrl(request.Url??"");if(request.MaxItems is <1 or >200)throw new ArgumentException("1–200 Playlist-Titel wählen.");if(!(await ReadAsync(ct)).Collections.Any(c=>c.RootId==grant.RootId))throw new ArgumentException("Für Link-Downloads eine gemeinsame Collection als Lobby auswählen.");
                if(!await linkGate.WaitAsync(0,ct))throw new ArgumentException("Ein Hör-Download läuft bereits.");
                var catalog=context.Items["music-discovery-track"] as MusicDiscoveryTrack;
                var job=new LinkJob();if(request.JobId is {} requestedJob)job.Id=requestedJob;linkJobs[grant.RootId]=job;
                job.Task=Task.Run(async()=>{try
                {
                    var directory=Path.GetFullPath(settings.ListeningDownloadFolder);var uv=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","bootstrap","uv","uv.exe");
                    var loader=new ListeningDownload(uv);
                    var selection=request.Playlist?await loader.ResolvePlaylistAsync(request.Url!,request.MaxItems,job.Cancel.Token):new ListeningDownloadSelection("Einzeltitel",[request.Url!]);
                    job.Total=selection.Urls.Length;
                    PlaylistNode? importedList=null;
                    if(request.Playlist)importedList=await playlists.CreateAsync(selection.Title,PlaylistNodeType.Playlist,grant.RootId,job.Cancel.Token);
                    foreach(var itemUrl in selection.Urls)
                    {
                    job.Stage="Quelle laden";job.State=$"Titel {job.Completed+job.Failed+1}/{job.Total} laden · {selection.Title}";
                    try
                    {
                    var path=await ListeningAudioLoader(itemUrl,directory,settings.FfmpegPath,job.Cancel.Token,request.PreserveAudio);
                    job.Stage="Freigabe prüfen";var active=RoomGrant(await ReadAsync(job.Cancel.Token),grant.Id)??throw new UnauthorizedAccessException();
                    if(!active.Rights.Stream||!active.Rights.ListenTogether||!active.Rights.QueueLinks||!settings.AllowListeningDownloads)throw new UnauthorizedAccessException();
                    job.Stage="Audio einlesen und indexieren";var tags=new TagLibTagReader().Read(path)??throw new IOException("Audio konnte nicht eingelesen werden.");var root=(await roots.GetAllAsync(job.Cancel.Token)).Where(r=>directory.Equals(Path.GetFullPath(r.Path).TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase)||directory.StartsWith(Path.GetFullPath(r.Path).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)).OrderByDescending(r=>r.Path.Length).FirstOrDefault()??await roots.AddOrGetAsync(directory,"Cratebase Downloads",job.Cancel.Token);var file=new FileInfo(path);
                    var id=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath=Path.GetRelativePath(root.Path,path).Replace('\\','/'),Title=catalog?.Title??tags.Title??Path.GetFileNameWithoutExtension(path),Artist=catalog?.Artist??tags.Artist,Album=catalog?.Album??tags.Album,DurationMs=tags.DurationMs,Format=Path.GetExtension(path).TrimStart('.'),BitrateKbps=tags.BitrateKbps,FileSizeBytes=file.Length,FileModifiedAtUtc=file.LastWriteTimeUtc},job.Cancel.Token);
                    job.Stage="Gemeinsame Collection-Kopie vorbereiten";
                    var collection=(await ReadAsync(job.Cancel.Token)).Collections.FirstOrDefault(c=>c.RootId==grant.RootId&&c.Shared);
                    if(collection!=null)
                    {
                        var original=await tracks.GetByIdAsync(id,job.Cancel.Token)??throw new IOException("Indexierter Download fehlt.");
                        var shared=await AddToSharedAsync(collection.Id,original,job.Cancel.Token);id=shared.Id;
                        var sharedRoot=(await roots.GetAllAsync(job.Cancel.Token)).First(r=>r.Id==shared.LibraryRootId);
                        path=LibraryServer.ContainedPath(sharedRoot.Path,shared.RelativePath);
                    }
                    job.Stage="Download-Playlist aktualisieren";var list=(await playlists.GetAllNodesAsync(job.Cancel.Token)).FirstOrDefault(n=>n.ParentId==grant.RootId&&n.NodeType==PlaylistNodeType.Playlist&&n.Name=="Cratebase Downloads")??await playlists.CreateAsync("Cratebase Downloads",PlaylistNodeType.Playlist,grant.RootId,job.Cancel.Token);
                    await playlists.AddTracksAsync(list.Id,[id],job.Cancel.Token);
                    if(importedList!=null)await playlists.AddTracksAsync(importedList.Id,[id],job.Cancel.Token);
                    job.ReadyToPlay=false;job.TrackId=id;job.Title=catalog?.Title??tags.Title??Path.GetFileNameWithoutExtension(path);job.Stage="Audiostream vorbereiten";job.State="Audio für die Wiedergabe vorbereiten …";await cache.PrepareAsync(path,320,settings,job.Cancel.Token);
                    job.ReadyToPlay=true;job.Stage="In den Hörraum einreihen";var operation=Guid.NewGuid();
                    for(var retry=0;;retry++)
                    {
                        job.Cancel.Token.ThrowIfCancellationRequested();var state=await LocalRoom(active,null,cache,settings,job.Cancel.Token);
                        if(request.ResumeIfEnded&&!request.Play&&state.Track==null&&state.Queue.Length==0)throw new OperationCanceledException("Warteschlange geleert.");
                        var play=job.Completed==0&&(request.Play||request.ResumeIfEnded&&state.Track==null&&state.Queue.Length>0);
                        try{await LocalRoom(active,new(play?"play":"enqueue",state.Revision,operation,id,PlaybackMode:play?"order":null),cache,settings,job.Cancel.Token);break;}catch(SharedEditConflictException) when(retry<15){await Task.Delay(50*(retry+1),job.Cancel.Token);}
                    }
                    job.TrackId=id;job.Title=catalog?.Title??tags.Title??Path.GetFileNameWithoutExtension(path);job.Completed++;changed();
                    }
                    catch(Exception itemError) when(request.Playlist&&(itemError is IOException or ArgumentException))
                    {job.Failed++;job.Errors.Enqueue(($"Titel {job.Completed+job.Failed}: {itemError.Message}").Replace(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"[Benutzer]").Replace(directory,"[Downloadordner]"));}
                    }
                    job.State=$"Fertig · {job.Completed}/{job.Total} Titel eingereiht"+(job.Failed>0?$" · {job.Failed} fehlgeschlagen":"");
                }catch(OperationCanceledException){job.State=$"Abgebrochen · {job.Completed}/{job.Total} Titel bereits eingereiht";}catch(Exception ex){try{var logFolder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","logs");Directory.CreateDirectory(logFolder);await File.AppendAllTextAsync(Path.Combine(logFolder,"listening-download-errors.log"),$"{DateTime.UtcNow:O} · {job.Stage}\n{ex}\n");}catch(Exception logError) when(logError is IOException or UnauthorizedAccessException){}
                    var detail=ex switch{UnauthorizedAccessException=>"Freigabe abgelaufen oder Schreibzugriff verweigert.",SharedEditConflictException=>"Hörraum wurde gleichzeitig geändert. Datei ist gespeichert; bitte direkt abspielen.",System.ComponentModel.Win32Exception=>"Benötigte Python-/FFmpeg-Laufzeit konnte nicht gestartet werden. App über start.bat einrichten.",ArgumentException or IOException=>ex.Message,_=>$"{ex.GetType().Name}: Einzelheiten im lokalen Protokoll listening-download-errors.log."};detail=job.Stage+": "+detail;detail=detail.Replace(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"[Benutzer]").Replace(settings.ListeningDownloadFolder,"[Downloadordner]");job.State="Download fehlgeschlagen: "+detail[..Math.Min(detail.Length,700)];}finally{linkGate.Release();}},CancellationToken.None);
            }
        }
        if(linkJobs.TryGetValue(grant.RootId,out var current))await context.Response.WriteAsJsonAsync(new{jobId=current.Id,state=current.State,title=current.Title,trackId=current.TrackId,readyToPlay=current.ReadyToPlay,total=current.Total,completed=current.Completed,failed=current.Failed,errors=current.Errors.ToArray(),running=current.Task?.IsCompleted==false},ct);
        else await context.Response.WriteAsJsonAsync(new{state="Bereit",running=false},ct);
    }
}
