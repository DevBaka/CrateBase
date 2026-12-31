using System.Security.Cryptography;
using Cratebase.Core.Models;
using Cratebase.Import;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private readonly SemaphoreSlim filesGate=new(1,1);
    public async Task<IDisposable> EnterFileSynchronizationAsync(CancellationToken ct=default)
    {await filesGate.WaitAsync(ct);return new FilesLease(filesGate);}
    private sealed class FilesLease(SemaphoreSlim gate):IDisposable{public void Dispose()=>gate.Release();}
    public static string SafeName(string name)
    {
        var safe=string.Concat(name.Select(c=>char.IsControl(c)||Path.GetInvalidFileNameChars().Contains(c)||c is '/' or '\\' or ':'?'_':c)).Trim(' ','.');
        if(string.IsNullOrEmpty(safe))safe="Collection";
        if(System.Text.RegularExpressions.Regex.IsMatch(safe.Split('.')[0],"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$",System.Text.RegularExpressions.RegexOptions.IgnoreCase))safe="Collection-"+safe;
        return safe[..Math.Min(safe.Length,100)];
    }
    public static string DefaultCollectionDirectory(string name)
    {var music=Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);if(string.IsNullOrWhiteSpace(music))music=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Music");return Path.Combine(music,"Cratebase");}
    public async Task<CollabCollection> EnableSharedAsync(long root,string? directory=null,Guid? sharedId=null,string? name=null,CancellationToken ct=default)
    {
        var node=(await playlists.GetAllNodesAsync(ct)).FirstOrDefault(n=>n.Id==root)??throw new KeyNotFoundException("Collection fehlt.");
        if(node.NodeType!=PlaylistNodeType.Folder)throw new ArgumentException("Eine gemeinsame Collection muss eine Gruppe sein.");
        var state=await ReadAsync(ct);var previous=state.Collections.FirstOrDefault(c=>c.RootId==root);
        var collection=new CollabCollection(sharedId??previous?.Id??Guid.NewGuid(),name??previous?.Name??node.Name,root,Path.GetFullPath(directory??state.CollectionStorageDirectory??previous?.Directory??DefaultCollectionDirectory(node.Name)),true);
        Directory.CreateDirectory(collection.Directory!);
        await ChangeAsync(s=>
        {
            if(previous!=null&&previous.Id!=collection.Id)
                foreach(var file in s.SharedFiles.Where(p=>p.Key.StartsWith(previous.Id.ToString("N")+":",StringComparison.Ordinal)).ToArray())
                {s.SharedFiles[collection.Id.ToString("N")+file.Key[32..]]=file.Value;s.SharedFiles.Remove(file.Key);}
            s.Collections.RemoveAll(c=>c.RootId==root);s.Collections.Add(collection);
            if(!s.GroupOwners.ContainsKey(collection.Id))s.GroupOwners[collection.Id]=s.HostId;
        },ct);return collection;
    }
    public async Task<CollabCollection> EnsureSharedAsync(Guid id,string name,string? directory=null,CancellationToken ct=default)
    {
        var state=await ReadAsync(ct);var existing=state.Collections.FirstOrDefault(c=>c.Id==id)??state.Collections.FirstOrDefault(c=>c.Name.Equals(name,StringComparison.OrdinalIgnoreCase)&&!state.Mirrors.Any(m=>m.CollectionId==c.Id));
        if(existing!=null)return await EnableSharedAsync(existing.RootId,directory,id,name,ct);
        var collection=await CreateAsync(name,ct);return await EnableSharedAsync(collection.RootId,directory,id,name,ct);
    }
    public async Task<long> SharedInboxAsync(long root,CancellationToken ct=default)
    {
        return (await playlists.GetAllNodesAsync(ct)).FirstOrDefault(n=>n.ParentId==root&&n.Name=="Eingang"&&n.NodeType==PlaylistNodeType.Playlist)?.Id??(await playlists.CreateAsync("Eingang",PlaylistNodeType.Playlist,root,ct)).Id;
    }
    public async Task<Track> AddToSharedAsync(Guid collectionId,Track source,CancellationToken ct=default)
    {
        await filesGate.WaitAsync(ct);
        try
        {
            var state=await ReadAsync(ct);var collection=state.Collections.FirstOrDefault(c=>c.Id==collectionId&&c.Shared)??throw new KeyNotFoundException("Gemeinsame Collection fehlt.");
            var directory=collection.Directory??DefaultCollectionDirectory(collection.Name);Directory.CreateDirectory(directory);
            var root=(await roots.GetAllAsync(ct)).First(r=>r.Id==source.LibraryRootId);var original=LibraryServer.ContainedPath(root.Path,source.RelativePath);var before=new FileInfo(original);
            if(!before.Exists)throw new FileNotFoundException("Track nicht erreichbar.");var size=before.Length;var modified=before.LastWriteTimeUtc;
            string hash;await using(var input=File.OpenRead(original))hash=Convert.ToHexString(await SHA256.HashDataAsync(input,ct));
            var identity=collection.Id.ToString("N")+":"+hash;
            if(state.SharedFiles.TryGetValue(identity,out var known)&&await tracks.GetByIdAsync(known,ct) is {} existing)
            {
                var knownRoot=(await roots.GetAllAsync(ct)).FirstOrDefault(r=>r.Id==existing.LibraryRootId);
                if(knownRoot!=null&&Path.GetFullPath(knownRoot.Path).Equals(Path.GetFullPath(directory),StringComparison.OrdinalIgnoreCase)&&File.Exists(LibraryServer.ContainedPath(knownRoot.Path,existing.RelativePath)))
                {await tracks.SetContentHashAsync([source.Id,known],hash,ct);await playlists.AddTracksAsync(await SharedInboxAsync(collection.RootId,ct),[known],ct);return existing;}
            }
            var extension=CollectionFileLayout.Extension(original,Path.GetExtension(original));var collision=1;
            var destination=LibraryServer.ContainedPath(directory,CollectionFileLayout.Relative(directory,source,extension,collision));
            while(File.Exists(destination)&&!string.Equals(destination,original,StringComparison.OrdinalIgnoreCase))
            {
                await using var check=File.OpenRead(destination);if(Convert.ToHexString(await SHA256.HashDataAsync(check,ct))==hash)break;
                destination=LibraryServer.ContainedPath(directory,CollectionFileLayout.Relative(directory,source,extension,++collision));
            }
            var targetFolder=Path.GetDirectoryName(destination)!;Directory.CreateDirectory(targetFolder);
            if(!File.Exists(destination))
            {
                var temporary=Path.Combine(targetFolder,".cratebase-"+Guid.NewGuid().ToString("N")+".part");
                try
                {
                    await using(var input=File.OpenRead(original))await using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))await input.CopyToAsync(output,ct);
                    var after=new FileInfo(original);if(after.Length!=size||after.LastWriteTimeUtc!=modified)throw new IOException("Quelldatei während des Kopierens geändert.");
                    await using(var verify=File.OpenRead(temporary))if(Convert.ToHexString(await SHA256.HashDataAsync(verify,ct))!=hash)throw new IOException("Kopierprüfung fehlgeschlagen.");
                    ct.ThrowIfCancellationRequested();File.Move(temporary,destination,false);
                }
                finally{if(File.Exists(temporary))File.Delete(temporary);}
            }
            var copied=System.Text.Json.JsonSerializer.Deserialize<Track>(System.Text.Json.JsonSerializer.Serialize(source))!;
            var libraryRoot=await roots.AddOrGetAsync(directory,collection.Name,ct);copied.Id=0;copied.LibraryRootId=libraryRoot.Id;copied.RelativePath=Path.GetRelativePath(directory,destination).Replace('\\','/');copied.FileSizeBytes=size;copied.FileModifiedAtUtc=new FileInfo(destination).LastWriteTimeUtc;
            copied.Id=await tracks.UpsertAsync(copied,ct);await InitializeImportedFlagsAsync(copied,ct);
            await tracks.SetContentHashAsync([source.Id,copied.Id],hash,ct);
            await ChangeAsync(s=>{s.SharedFiles[identity]=copied.Id;s.FileHashes[copied.Id]=hash;s.FileHashes[source.Id]=hash;},ct);
            await playlists.AddTracksAsync(await SharedInboxAsync(collection.RootId,ct),[copied.Id],ct);
            return copied;
        }
        finally{filesGate.Release();}
    }
    public async Task NormalizeSharedAsync(CancellationToken ct=default)
    {
        await CanonicalStorageAsync(ct);
        var state=await ReadAsync(ct);
        var localRoots=(await roots.GetAllAsync(ct)).ToDictionary(r=>r.Id);var errors=new List<string>();
        foreach(var collection in state.Collections.Where(c=>c.Shared))
        {
            var nodes=await Scope(collection.RootId,ct);var ids=new HashSet<long>();
            foreach(var node in nodes.Where(n=>n.NodeType==PlaylistNodeType.Playlist))
            {
                for(var offset=0;;offset+=200)
                {
                    var page=await tracks.SearchAsync(null,[node.Id],true,200,offset,ct);if(page.Count==0)break;
                    foreach(var track in page.Where(t=>!state.FileHashes.TryGetValue(t.Id,out var hash)||state.SharedFiles.GetValueOrDefault(collection.Id.ToString("N")+":"+hash)!=t.Id||!localRoots.TryGetValue(t.LibraryRootId,out var fileRoot)||!Path.GetFullPath(fileRoot.Path).Equals(Path.GetFullPath(collection.Directory??DefaultCollectionDirectory(collection.Name)),StringComparison.OrdinalIgnoreCase)&&!(state.CollectionLayoutVersion<1&&state.ManagedStorageDirectories.Contains(fileRoot.Path,StringComparer.OrdinalIgnoreCase))))ids.Add(track.Id);
                }
            }
            foreach(var id in ids)
            {
                ct.ThrowIfCancellationRequested();var track=await tracks.GetByIdAsync(id,ct);if(track==null)continue;
                try
                {
                    var copy=await AddToSharedAsync(collection.Id,track,ct);
                    if(copy.Id!=id)foreach(var node in nodes.Where(n=>n.NodeType==PlaylistNodeType.Playlist))await playlists.ReplaceTrackAsync(node.Id,id,copy.Id,ct);
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
                {
                    if(ex is FileNotFoundException or DirectoryNotFoundException)await tracks.SetFileAvailabilityAsync(id,false,ct);
                    errors.Add(collection.Name+" / "+track.DisplayTitle+": "+ex.Message);
                    await ChangeAsync(s=>s.Audit.Add(new(DateTime.UtcNow,Environment.MachineName,"Gemeinsame Kopie ausstehend: "+track.DisplayTitle+" · "+ex.Message,collection.RootId)),ct);
                }
            }
        }
        await ChangeAsync(s=>{if(errors.Count==0)s.MirrorErrors.Remove(Guid.Empty);else s.MirrorErrors[Guid.Empty]=errors.Count+" lokale Kopien ausstehend: "+string.Join("; ",errors.Take(3));},ct);
    }
}
