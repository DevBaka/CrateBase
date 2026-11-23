using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cratebase.Core.Abstractions;
using Cratebase.Core.Models;

namespace Cratebase.Import;

public sealed class VirtualDjImportState
{
    public string Source {get;set;}="";
    public long RootId {get;set;}
    public Dictionary<string,long> Nodes {get;set;}=[];
    public Dictionary<string,long[]> Memberships {get;set;}=[];
    public Dictionary<string,Dictionary<string,string>> TrackFields {get;set;}=[];
}
public sealed record VirtualDjImportResult(long RootId,int Tracks,int Missing,int Lists,int Cues,IReadOnlyList<string> Warnings);

/// <summary>Read-only source adapter. Reimports fill metadata gaps and guard locally changed playlist memberships.</summary>
public sealed class VirtualDjLibrary(ITrackRepository tracks,ILibraryRootRepository roots,IPlaylistRepository playlists,ICuePointRepository cues,IWorkspaceStateStore state)
{
    public const string LastSourceKey="virtualdj-last-source-v1";
    public async Task<VirtualDjImportResult> ImportAsync(string database,IProgress<string>? progress=null,CancellationToken ct=default)
    {
        database=Path.GetFullPath(database);var directory=Path.GetDirectoryName(database)!;
        // Validate all source XML before making changes. Database is streamed one Song at a time.
        var songs=new List<VirtualDjSong>();foreach(var song in VirtualDjReader.ReadDatabase(database)){ct.ThrowIfCancellationRequested();songs.Add(song);}
        var warnings=new List<string>();var lists=VirtualDjReader.ReadLists(directory,warnings);ct.ThrowIfCancellationRequested();
        var key="virtualdj-import-v1:"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(database.ToUpperInvariant())));
        var mapping=JsonSerializer.Deserialize<VirtualDjImportState>(await state.ReadAsync(key,ct)??"null")??new(){Source=database};
        var nodes=(await playlists.GetAllNodesAsync(ct)).ToDictionary(n=>n.Id);
        if(!nodes.ContainsKey(mapping.RootId)){mapping.RootId=(await playlists.CreateAsync("VirtualDJ · "+directory,PlaylistNodeType.Folder,null,ct)).Id;mapping.Nodes.Clear();mapping.Memberships.Clear();await Save();}
        var libraryRoots=(await roots.GetAllAsync(ct)).ToList();var resolved=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);int missing=0,importedCues=0,processed=0;
        var source="imported:virtualdj:"+key.Split(':')[1];
        foreach(var song in songs)
        {
            ct.ThrowIfCancellationRequested();var track=await Resolve(song.Path,song.Metadata);resolved[song.Path]=track.Id;
            var points=song.Cues.Select(c=>new CuePoint{TrackId=track.Id,Type=c.Type,SlotIndex=c.SlotIndex,PositionMs=c.PositionMs,Label=c.Label,Source=source}).ToArray();
            await cues.ReplaceForTrackAsync(track.Id,source,points,ct);importedCues+=points.Length;
            if(++processed%100==0)progress?.Report($"VirtualDJ: {processed:N0}/{songs.Count:N0} Tracks");
        }
        await Save();
        foreach(var list in lists)
        {
            var ids=new List<long>();
            foreach(var path in list.Paths){ct.ThrowIfCancellationRequested();if(!resolved.TryGetValue(path,out var id)){var track=await Resolve(path,new(){Title=Path.GetFileNameWithoutExtension(path)},false);resolved[path]=id=track.Id;}ids.Add(id);}
            await ImportList(list.Identity,list.Name,list.Groups,ids.Distinct().ToArray());
        }
        await ImportList("$all","Alle Tracks",[],resolved.Values.Distinct().ToArray());
        await state.WriteAsync(LastSourceKey,JsonSerializer.Serialize(database),ct);
        return new(mapping.RootId,resolved.Count,missing,lists.Count,importedCues,warnings);

        Task Save()=>state.WriteAsync(key,JsonSerializer.Serialize(mapping),ct);
        async Task<long> Node(string identity,string name,PlaylistNodeType type,long parent)
        {
            if(mapping.Nodes.TryGetValue(identity,out var id)&&nodes.TryGetValue(id,out var node)&&node.NodeType==type)return id;
            var created=await playlists.CreateAsync(name,type,parent,ct);nodes[created.Id]=created;mapping.Nodes[identity]=created.Id;mapping.Memberships.Remove(identity);await Save();return created.Id;
        }
        async Task ImportList(string identity,string name,string[] groups,long[] ids)
        {
            var parent=mapping.RootId;var groupKey="";
            foreach(var group in groups){groupKey+="/"+group;parent=await Node("folder:"+groupKey,group,PlaylistNodeType.Folder,parent);}
            var id=await Node("list:"+identity,name,PlaylistNodeType.Playlist,parent);
            if((await playlists.GetClubNodeIdsAsync(ct)).Contains(id)){warnings.Add(name+": in Club Collection verschoben; nicht überschrieben.");return;}
            var expected=mapping.Memberships.GetValueOrDefault(identity)??[];
            if(!await playlists.ReplaceImportedTracksAsync(id,expected,ids,ct)){warnings.Add(name+": lokal geändert; Inhalt beibehalten.");return;}
            mapping.Memberships[identity]=ids;await Save();
        }
        async Task<Track> Resolve(string path,Track metadata,bool hasMetadata=true)
        {
            var root=libraryRoots.OrderByDescending(r=>r.Path.Length).FirstOrDefault(r=>path.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(r.Path))+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase));
            if(root==null){var rootPath=Path.GetPathRoot(path)!;root=await roots.AddOrGetAsync(rootPath,"VirtualDJ · "+rootPath,ct);if(libraryRoots.All(r=>r.Id!=root.Id))libraryRoots.Add(root);}
            var relative=Path.GetRelativePath(root.Path,path).Replace('\\','/');var existing=await tracks.FindByPathAsync(root.Id,relative,ct);var info=new FileInfo(path);if(!info.Exists)missing++;
            if(existing!=null)
            {
                var fields=new List<string>();var conflicts=new List<string>();var previous=hasMetadata?mapping.TrackFields.GetValueOrDefault(path.ToUpperInvariant()):null;
                foreach(var (property,column) in MetadataFields)
                {
                    var member=typeof(Track).GetProperty(property)!;var localValue=member.GetValue(existing);var remoteValue=member.GetValue(metadata);
                    var localJson=JsonSerializer.Serialize(localValue);var remoteJson=JsonSerializer.Serialize(remoteValue);
                    var hasPrevious=previous?.TryGetValue(column,out var oldJson)==true;oldJson=hasPrevious?previous![column]:null;
                    var empty=localValue==null||localValue is string text&&string.IsNullOrWhiteSpace(text)||column is "bpm" or "duration" or "bitrate"&&Convert.ToDouble(localValue)<=0;
                    if(localJson==remoteJson)continue;
                    if((empty&&remoteValue!=null)||hasPrevious&&localJson==oldJson)
                    {member.SetValue(existing,remoteValue);fields.Add(column);}
                    else if(hasPrevious&&remoteJson!=oldJson)conflicts.Add(column);
                }
                if(conflicts.Count>0)warnings.Add(existing.DisplayTitle+": lokale Metadaten beibehalten ("+string.Join(", ",conflicts)+").");
                if(hasMetadata)mapping.TrackFields[path.ToUpperInvariant()]=Snapshot(metadata);
                await tracks.UpdateMetadataAsync(existing,fields,ct);await tracks.SetFileAvailabilityAsync(existing.Id,info.Exists,ct);return existing;
            }
            metadata.LibraryRootId=root.Id;metadata.RelativePath=relative;metadata.Format=Path.GetExtension(path).TrimStart('.').ToLowerInvariant();metadata.MissingSinceUtc=info.Exists?null:DateTime.UtcNow;metadata.FileModifiedAtUtc=info.Exists?info.LastWriteTimeUtc:DateTime.MinValue;metadata.FileSizeBytes=info.Exists?info.Length:metadata.FileSizeBytes;metadata.DateAddedUtc=metadata.DateModifiedUtc=DateTime.UtcNow;
            mapping.TrackFields[path.ToUpperInvariant()]=Snapshot(metadata);metadata.Id=await tracks.UpsertAsync(metadata,ct);await tracks.UpdateMetadataAsync(metadata,["rating","playcount"],ct);return metadata;
        }
    }
    private static readonly (string Property,string Column)[] MetadataFields=[("Title","title"),("Artist","artist"),("Album","album"),("GenreRaw","genre"),("MusicalKey","key"),("Comment","comment"),("Bpm","bpm"),("Rating","rating"),("Year","year"),("TrackNumber","tracknumber"),("DurationMs","duration"),("BitrateKbps","bitrate"),("PlayCount","playcount")];
    private static Dictionary<string,string> Snapshot(Track track)=>MetadataFields.ToDictionary(p=>p.Column,p=>JsonSerializer.Serialize(typeof(Track).GetProperty(p.Property)!.GetValue(track)));

}
