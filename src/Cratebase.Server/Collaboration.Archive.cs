using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Cratebase.Core.Models;
using Cratebase.Import;
using Microsoft.AspNetCore.Http;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private sealed class ArchiveJob{public string Status="Archiv wird erstellt";public string? File;public int Done,Total;public CancellationTokenSource Cancel=new(TimeSpan.FromHours(3));public Task? Task;}
    private readonly ConcurrentDictionary<Guid,ArchiveJob> archives=new();private readonly SemaphoreSlim archiveGate=new(1,1);
    private async Task HandleArchiveAsync(HttpContext context,CollabGrant grant)
    {
        if(!grant.Rights.Download)throw new UnauthorizedAccessException("Diese Einladung erlaubt keine Dateiübernahme.");
        var ct=context.RequestAborted;var current=await ReadAsync(ct);if(!current.Collections.Any(c=>c.RootId==grant.RootId))throw new ArgumentException("ZIP-Export ist für gemeinsame Collections verfügbar.");
        if(!archives.ContainsKey(grant.Id)&&current.ArchiveFiles.TryGetValue(grant.Id,out var saved)&&Path.GetFileName(saved)==saved&&saved.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)){var path=Path.Combine(WebStateDirectory,"archives",saved);if(File.Exists(path))archives[grant.Id]=new ArchiveJob{File=path,Status="Bereit"};}
        var next=current.ArchiveExports.TryGetValue(grant.Id,out var last)?last.AddHours(12):(DateTime?)null;
        if(context.Request.Path.Value!.EndsWith("/file",StringComparison.Ordinal))
        {
            if(!archives.TryGetValue(grant.Id,out var ready)||ready.File==null||!File.Exists(ready.File))throw new KeyNotFoundException("Archiv zuerst erstellen.");
            await Results.File(ready.File,"application/zip",SafeName(current.Collections.First(c=>c.RootId==grant.RootId).Name)+".zip",enableRangeProcessing:true).ExecuteAsync(context);return;
        }
        if(HttpMethods.IsPost(context.Request.Method))
        {
            if(next>DateTime.UtcNow)throw new ArgumentException("Nächster neuer Export ab "+next.Value.ToLocalTime().ToString("g")+". Ein bereits erstelltes Archiv kann erneut geladen werden.");
            if(!await archiveGate.WaitAsync(0,ct))throw new ArgumentException("Ein Collection-Export läuft bereits.");
            var job=new ArchiveJob();archives[grant.Id]=job;
            job.Task=Task.Run(async()=>{string? temporary=null;try
            {
                var token=job.Cancel.Token;var scope=await AccessScopeAsync(grant,token);var source=await Source(grant.RootId,scope,token);var tracksList=new List<Track>();
                for(var offset=0;;offset+=500){var page=await query.QueryAsync(new(source,Limit:500,Offset:offset),token);tracksList.AddRange(page);if(page.Count<500)break;}
                var localRoots=(await roots.GetAllAsync(token)).ToDictionary(r=>r.Id);var folder=Path.Combine(WebStateDirectory,"archives");Directory.CreateDirectory(folder);
                var expected=tracksList.Sum(t=>Math.Max(0,t.FileSizeBytes));if(new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace<expected+100*1024*1024)throw new IOException("Nicht genug freier Platz für das ZIP-Archiv.");
                temporary=Path.Combine(folder,Guid.NewGuid().ToString("N")+".part");var paths=new Dictionary<long,string>();var missing=new List<string>();job.Total=tracksList.Count;
                using(var zip=new ZipArchive(new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true),ZipArchiveMode.Create))
                {
                    foreach(var track in tracksList)
                    {
                        token.ThrowIfCancellationRequested();var active=(await ReadAsync(token)).Grants.Any(g=>g.Id==grant.Id&&g.ExpiresUtc>DateTime.UtcNow&&g.Rights.Download);if(!active)throw new UnauthorizedAccessException();
                        var original=LibraryServer.ContainedPath(localRoots[track.LibraryRootId].Path,track.RelativePath);if(!File.Exists(original)){missing.Add(track.DisplayArtist+" - "+track.DisplayTitle);job.Done++;continue;}
                        var genre=ClubGenreLayout.Suggest(track.SubGenre??track.GenreRaw,original).Folder.Replace('\\','/');var relative="Musik/"+genre+"/"+SafeName(track.DisplayArtist+" - "+track.DisplayTitle)+" ["+track.Id+"]"+Path.GetExtension(original).ToLowerInvariant();
                        var before=new FileInfo(original);var size=before.Length;var modified=before.LastWriteTimeUtc;
                        await using(var input=File.OpenRead(original))await using(var output=zip.CreateEntry(relative,CompressionLevel.NoCompression).Open())await input.CopyToAsync(output,token);
                        var after=new FileInfo(original);if(after.Length!=size||after.LastWriteTimeUtc!=modified)throw new IOException("Eine Quelldatei wurde während des Exports geändert.");paths[track.Id]=relative;job.Done++;
                    }
                    async Task Text(string name,string text){await using var output=zip.CreateEntry(name,CompressionLevel.Fastest).Open();await output.WriteAsync(Encoding.UTF8.GetBytes(text),token);}
                    await Text("Collection.m3u8","#EXTM3U\n"+string.Join("\n",paths.Values));
                    foreach(var node in scope.Where(n=>n.NodeType==PlaylistNodeType.Playlist))
                    {
                        var members=new List<string>();for(var offset=0;;offset+=500){var page=await query.QueryAsync(new(new(LibraryTargetKind.Playlist,node.Name,node.Id),Limit:500,Offset:offset),token);members.AddRange(page.Where(t=>paths.ContainsKey(t.Id)).Select(t=>"../"+paths[t.Id]));if(page.Count<500)break;}
                        await Text("Playlisten/"+SafeName(node.Name)+" ["+node.Id+"].m3u8","#EXTM3U\n"+string.Join("\n",members));
                    }
                    await Text("collection.json",JsonSerializer.Serialize(new{name=current.Collections.First(c=>c.RootId==grant.RootId).Name,nodes=scope.Select(n=>new{n.Id,n.ParentId,n.Name,n.NodeType}),tracks=tracksList.Select(t=>new{metadata=SharedDto(t,current),path=paths.GetValueOrDefault(t.Id)}),missing}));
                    await Text("README.txt","Collection-Snapshot mit genre-sortierten Originaldateien und M3U8-Playlisten.\nFehlende Dateien: "+missing.Count+"\n"+string.Join("\n",missing));
                }
                var destination=Path.ChangeExtension(temporary,"zip");File.Move(temporary,destination);temporary=null;
                await ChangeAsync(s=>{s.ArchiveExports[grant.Id]=DateTime.UtcNow;s.ArchiveFiles[grant.Id]=Path.GetFileName(destination);},token);job.File=destination;job.Status="Bereit";
            }catch(Exception ex){job.Status=ex is IOException or ArgumentException?ex.Message:"Export abgebrochen oder Freigabe nicht mehr gültig.";}finally{try{if(temporary!=null&&File.Exists(temporary))File.Delete(temporary);}catch(IOException){}catch(UnauthorizedAccessException){}finally{archiveGate.Release();}}},CancellationToken.None);
        }
        if(archives.TryGetValue(grant.Id,out var status))await context.Response.WriteAsJsonAsync(new{status=status.Status,done=status.Done,total=status.Total,ready=status.File!=null,running=status.Task?.IsCompleted==false,nextExportUtc=next},ct);
        else await context.Response.WriteAsJsonAsync(new{status="Bereit zum Erstellen",ready=false,running=false,nextExportUtc=next},ct);
    }
}
