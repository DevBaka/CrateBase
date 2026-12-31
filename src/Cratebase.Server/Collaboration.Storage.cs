using System.Security.Cryptography;
using System.Text.Json;
using Cratebase.Core.Models;
namespace Cratebase.Server;

public sealed record CollectionStoragePlan(string CurrentDirectory,string Destination,long[] TrackIds,long Bytes,int Missing,string[] SourceDirectories,string[] CleanupDirectories);
public sealed record CollectionStorageProgress(int Completed,int Total,long Bytes,string Message);
public sealed record StorageOriginal(long TrackId,string Path);
public sealed record StorageJournal(CollectionStoragePlan Plan,StorageOriginal[] Originals);
public sealed record CollectionStorageResult(int Moved,int Missing,int RetainedOriginals,string Directory);
public sealed partial class Collaboration
{
    public async Task<CollectionStoragePlan> PlanStorageAsync(string destination,CancellationToken ct=default)
    {
        if(!Path.IsPathFullyQualified(destination))throw new ArgumentException("Absoluten Pfad für den Collection-Dateispeicher auswählen.");
        destination=Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        if(cacheDirectory!=null&&LibraryServer.PcContains(cacheDirectory,destination))throw new ArgumentException("Der temporäre Cache ist kein geeigneter Collection-Dateispeicher.");
        if(LibraryServer.IsVolumeRoot(destination))throw new ArgumentException("Eigenen Collection-Ordner auswählen, keine Laufwerkswurzel.");
        var current=await ReadAsync(ct);var active=current.CollectionStorageDirectory??DefaultCollectionDirectory("");
        var legacy=Path.Combine(Path.GetDirectoryName(DefaultCollectionDirectory(""))!,"CollabCollections");
        var legacyRoots=(await roots.GetAllAsync(ct)).Where(r=>Path.GetFullPath(r.Path).StartsWith(legacy+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)).Select(r=>r.Path);
        var directories=current.Collections.Where(c=>c.Shared&&c.Directory!=null).Select(c=>c.Directory!).Concat(current.ManagedStorageDirectories).Concat(legacyRoots).Append(active).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var managedIds=current.SharedFiles.Values.Concat(current.ImportedTracks.Values).Concat(current.ManagedStorageTrackIds).ToHashSet();
        if(!destination.Equals(active,StringComparison.OrdinalIgnoreCase))
        {
            for(var offset=0;;offset+=1000)
            {
                var existing=await query.QueryAsync(new(new(LibraryTargetKind.Directory,"Ziel",Path:destination),Limit:1000,Offset:offset),ct);
                if(existing.Any(t=>!managedIds.Contains(t.Id)))throw new ArgumentException("Das Ziel enthält bereits andere Bibliothekstitel. Bitte einen eigenen Cratebase-Unterordner auswählen, nicht die ursprüngliche Musikbibliothek.");
                if(existing.Count<1000)break;
            }
        }
        var gathered=new Dictionary<long,Track>();
        var cleanup=new List<string>();
        foreach(var directory in directories)
        {
            var owned=true;
            for(var offset=0;;offset+=1000)
            {
                var page=await query.QueryAsync(new(new(LibraryTargetKind.Directory,"Dateispeicher",Path:directory),Limit:1000,Offset:offset),ct);
                foreach(var track in page)if(managedIds.Contains(track.Id)||directory.Equals(active,StringComparison.OrdinalIgnoreCase)||Path.GetFullPath(directory).StartsWith(legacy+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))gathered[track.Id]=track;else owned=false;
                if(page.Count<1000)break;
            }
            if(owned&&!LibraryServer.IsVolumeRoot(directory)&&!LibraryServer.PcContains(directory,destination))cleanup.Add(directory);
        }
        var allRoots=(await roots.GetAllAsync(ct)).ToDictionary(r=>r.Id);long bytes=0;var missing=0;var ids=new List<long>();
        foreach(var track in gathered.Values)
        {
            if(!allRoots.TryGetValue(track.LibraryRootId,out var root)||root.SessionCache)continue;
            var file=LibraryServer.ContainedPath(root.Path,track.RelativePath);
            ids.Add(track.Id);if(File.Exists(file))bytes+=new FileInfo(file).Length;else missing++;
        }
        return new(active,destination,ids.ToArray(),bytes,missing,directories,cleanup.ToArray());
    }
    public async Task<CollectionStorageResult> MoveStorageAsync(string destination,IProgress<CollectionStorageProgress>? progress=null,CancellationToken ct=default,bool keepEmptyDirectories=false)
    {
        await RemoteTaggingGate.WaitAsync(ct);
        try{return await MoveStorageCoreAsync(destination,progress,ct,keepEmptyDirectories);}finally{RemoteTaggingGate.Release();}
    }
    private async Task<CollectionStorageResult> MoveStorageCoreAsync(string destination,IProgress<CollectionStorageProgress>? progress,CancellationToken ct,bool keepEmptyDirectories)
    {
        using var lease=await EnterFileSynchronizationAsync(ct);
        var plan=await PlanStorageAsync(destination,ct);Directory.CreateDirectory(plan.Destination);
        var oldState=await ReadAsync(ct);
        // Keep a resumable journal and all original files until every location has been committed.
        await state.WriteAsync("collection-storage-before-v1",JsonSerializer.Serialize(oldState),ct);
        var previousJournal=await state.ReadAsync("collection-storage-move-v1",ct);StorageOriginal[] previousOriginals=[];
        if(previousJournal!=null){using var json=JsonDocument.Parse(previousJournal);if(json.RootElement.TryGetProperty("Originals",out var old))previousOriginals=old.Deserialize<StorageOriginal[]>()??[];}
        var oldRoots=(await roots.GetAllAsync(ct)).ToDictionary(r=>r.Id);var originalRecords=previousOriginals.ToList();
        foreach(var chunk in plan.TrackIds.Chunk(400))foreach(var track in await tracks.GetByIdsAsync(chunk,ct))originalRecords.Add(new(track.Id,LibraryServer.ContainedPath(oldRoots[track.LibraryRootId].Path,track.RelativePath)));
        originalRecords=originalRecords.DistinctBy(o=>(o.TrackId,o.Path)).ToList();
        await state.WriteAsync("collection-storage-move-v1",JsonSerializer.Serialize(new StorageJournal(plan,originalRecords.ToArray())),ct);
        await ChangeAsync(s=>{s.ManagedStorageDirectories=plan.SourceDirectories.Append(plan.Destination).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();s.ManagedStorageTrackIds=s.ManagedStorageTrackIds.Concat(plan.TrackIds).Distinct().ToArray();},ct);
        var target=await roots.AddOrGetAsync(plan.Destination,"Cratebase Collection",ct);var rootMap=(await roots.GetAllAsync(ct)).ToDictionary(r=>r.Id);
        var originals=new List<string>();var moved=0;var missing=0;long bytes=0;
        foreach(var id in plan.TrackIds)
        {
            ct.ThrowIfCancellationRequested();var track=await tracks.GetByIdAsync(id,ct);if(track==null)continue;
            var original=LibraryServer.ContainedPath(rootMap[track.LibraryRootId].Path,track.RelativePath);
            if(!File.Exists(original)){missing++;continue;}
            var extension=CollectionFileLayout.Extension(original,Path.GetExtension(original));var collision=1;
            var filename=CollectionFileLayout.Relative(plan.Destination,track,extension,collision);
            while(await tracks.FindByPathAsync(target.Id,filename,ct) is {} existing&&existing.Id!=id)filename=CollectionFileLayout.Relative(plan.Destination,track,extension,++collision);
            var output=LibraryServer.ContainedPath(plan.Destination,filename);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            if(original.Equals(output,StringComparison.OrdinalIgnoreCase))continue;
            var before=new FileInfo(original);var length=before.Length;var modified=before.LastWriteTimeUtc;
            var temporary=output+".cratebase-moving-"+Guid.NewGuid().ToString("N");
            try
            {
                if(File.Exists(output))
                {
                    await using var a=File.OpenRead(original);await using var b=File.OpenRead(output);
                    var hashA=await SHA256.HashDataAsync(a,ct);var hashB=await SHA256.HashDataAsync(b,ct);
                    if(!hashA.SequenceEqual(hashB))throw new IOException("Zielname ist bereits durch eine andere Datei belegt. Ablage nach Prüfung erneut ordnen: "+track.DisplayTitle);
                }
                if(!File.Exists(output))
                {
                    byte[] copiedHash;
                    await using(var input=new FileStream(original,FileMode.Open,FileAccess.Read,FileShare.Read,131072,true))
                    await using(var copy=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true))
                    using(var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                    {
                        var buffer=new byte[131072];int count;while((count=await input.ReadAsync(buffer,ct))>0){digest.AppendData(buffer,0,count);await copy.WriteAsync(buffer.AsMemory(0,count),ct);}
                        await copy.FlushAsync(ct);copiedHash=digest.GetHashAndReset();
                    }
                    await using(var verify=File.OpenRead(temporary)){var verifiedHash=await SHA256.HashDataAsync(verify,ct);if(!copiedHash.SequenceEqual(verifiedHash))throw new IOException("Kopierprüfung fehlgeschlagen: "+track.DisplayTitle);}
                    var after=new FileInfo(original);if(after.Length!=length||after.LastWriteTimeUtc!=modified)throw new IOException("Quelldatei wurde beim Verschieben geändert.");
                    File.SetLastWriteTimeUtc(temporary,modified);File.Move(temporary,output,false);
                }
                await tracks.RelocateFileAsync(id,target.Id,Path.GetRelativePath(plan.Destination,output).Replace('\\','/'),ct);
                originals.Add(original);bytes+=length;moved++;progress?.Report(new(moved,plan.TrackIds.Length,bytes,track.DisplayTitle));
            }
            finally{if(File.Exists(temporary))File.Delete(temporary);}
        }
        await ChangeAsync(s=>
        {
            s.CollectionStorageDirectory=plan.Destination;foreach(var peer in s.DownloadFolders.Keys.ToArray())s.DownloadFolders[peer]=plan.Destination;
            s.CollectionLayoutVersion=1;
            for(var i=0;i<s.Collections.Count;i++)if(s.Collections[i].Shared)s.Collections[i]=s.Collections[i] with{Directory=plan.Destination};
        },ct);
        var retained=0;
        foreach(var original in originalRecords)
        {
            try
            {
                if(!File.Exists(original.Path))continue;
                var relocated=await tracks.GetByIdAsync(original.TrackId,CancellationToken.None);if(relocated==null){retained++;continue;}
                var allRoots=(await roots.GetAllAsync(CancellationToken.None)).ToDictionary(r=>r.Id);
                var currentPath=LibraryServer.ContainedPath(allRoots[relocated.LibraryRootId].Path,relocated.RelativePath);
                if(currentPath.Equals(original.Path,StringComparison.OrdinalIgnoreCase)||!File.Exists(currentPath)){retained++;continue;}
                await using(var a=File.OpenRead(original.Path))await using(var b=File.OpenRead(currentPath)){var x=await SHA256.HashDataAsync(a);var y=await SHA256.HashDataAsync(b);if(!x.SequenceEqual(y)){retained++;continue;}}
                File.Delete(original.Path);
            }
            catch(IOException){retained++;}catch(UnauthorizedAccessException){retained++;}
        }
        var archiveRoot=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(cacheDirectory??WebStateDirectory))!,"storage-backups",DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
        var nmlNames=oldState.Collections.Where(c=>c.Shared).Select(c=>"Cratebase-"+SafeName(c.Name)+".nml").Append("Cratebase-Hetzers.nml").ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var directory in plan.CleanupDirectories.Where(Directory.Exists))
            foreach(var nml in Directory.EnumerateFiles(directory,"Cratebase-*.nml",SearchOption.TopDirectoryOnly).Where(f=>nmlNames.Contains(Path.GetFileName(f))))
                try
                {
                    Directory.CreateDirectory(archiveRoot);var name=Hash(Path.GetFullPath(nml))[..10]+"-"+Path.GetFileName(nml);var archived=LibraryServer.ContainedPath(archiveRoot,name);File.Copy(nml,archived,false);File.Delete(nml);
                }
                catch(IOException){retained++;}catch(UnauthorizedAccessException){retained++;}
        if(!keepEmptyDirectories)
        {
        foreach(var directory in plan.CleanupDirectories.Where(Directory.Exists))
        {
            try
            {
                foreach(var child in Directory.EnumerateDirectories(directory,"*",new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint}).OrderByDescending(d=>d.Length))if(!Directory.EnumerateFileSystemEntries(LibraryServer.ContainedPath(directory,Path.GetRelativePath(directory,child))).Any())Directory.Delete(child);
                if(!Directory.EnumerateFileSystemEntries(directory).Any())Directory.Delete(directory);
            }
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
        var legacyFolder=Path.Combine(Path.GetDirectoryName(DefaultCollectionDirectory(""))!,"CollabCollections");
        if(Directory.Exists(legacyFolder))try{if(!Directory.EnumerateFileSystemEntries(legacyFolder).Any())Directory.Delete(legacyFolder);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        await state.WriteAsync("collection-storage-move-v1",JsonSerializer.Serialize(new{completed=true,directory=plan.Destination,moved,missing,retained}),CancellationToken.None);
        return new(moved,missing,retained,plan.Destination);
    }
}
