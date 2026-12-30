using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cratebase.Core.Models;
using Cratebase.Import;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    internal async Task<(string Name,string Kind)> BrowserSourceAsync(CollabGrant grant,CancellationToken ct)
    {
        var scope=await AccessScopeAsync(grant,ct);
        var name=scope.FirstOrDefault(n=>n.Id==grant.RootId)?.Name??"Collection";
        return(name,grant.Source?.Kind==LibraryTargetKind.Directory?"folder":"collection");
    }
    internal string WebStateDirectory=>Path.Combine(cacheDirectory??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","collab-cache"),"web-state");
    public const long VirtualSourceMinimum=1L<<50;
    private readonly ConcurrentDictionary<long,LibraryTarget> virtualSources=new();
    private readonly ConcurrentDictionary<Guid,(DateTime Expires,PlaylistNode[] Nodes)> accessScopes=new();
    private static long SourceId(string identity)=>VirtualSourceMinimum+(long)(BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(identity)),0)&((1UL<<49)-1));
    public async Task<string> InviteSourceAsync(LibraryTarget source,string label,CollabRights rights,DateTime expires,bool rightsConfirmed,CancellationToken ct=default)
    {
        if(source.Kind==LibraryTargetKind.ClubCollection)return await InviteAsync(await playlists.EnsureClubRootAsync(ct),label,rights,expires,rightsConfirmed,ct,true);
        if(source.Kind==LibraryTargetKind.Collection)return await InviteAsync(0,label,rights,expires,rightsConfirmed,ct,true);
        if(source.Kind==LibraryTargetKind.PlaylistFolder&&source.PlaylistId is {} folder)return await InviteAsync(folder,label,rights with{EditPlaylists=false},expires,rightsConfirmed,ct,true);
        if(source.Kind is not(LibraryTargetKind.Directory or LibraryTargetKind.TraktorCollection or LibraryTargetKind.PersonalCollection))throw new ArgumentException("Nur Collections und Musikordner freigeben.");
        if(!rightsConfirmed)throw new ArgumentException("Rechte bestätigen.");ValidateName(label);
        if(rights.EditPlaylists)throw new ArgumentException("Musikordner und Traktor-Collection werden nur zum Lesen, Streamen und Kopieren freigegeben.");
        if(expires<=DateTime.UtcNow||expires>DateTime.UtcNow.AddYears(1))throw new ArgumentException("Ungültige Gültigkeit.");
        if(rights.ListenTogether&&!rights.Stream)throw new ArgumentException("Gemeinsam hören benötigt Streaming.");
        if(source.Kind==LibraryTargetKind.Directory)
        {if(source.Path==null||!Path.IsPathFullyQualified(source.Path)||LibraryServer.IsVolumeRoot(source.Path)||!Directory.Exists(source.Path))throw new DirectoryNotFoundException("Musikordner nicht erreichbar.");source=source with{Path=Path.GetFullPath(source.Path)};}
        var id=SourceId(source.Kind==LibraryTargetKind.Directory?"folder:"+source.Path!.TrimEnd('\\','/').ToUpperInvariant():source.Kind==LibraryTargetKind.PersonalCollection?"personal":"traktor");
        var key=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));await ChangeAsync(s=>s.Grants.Add(new(Guid.NewGuid(),label,id,Hash(key),rights,expires,Convert.ToBase64String(CollabEncryption.Key(key)),source)),ct);return key;
    }
    private async Task<PlaylistNode[]> AccessScopeAsync(CollabGrant grant,CancellationToken ct)
    {
        if(grant.Source is not {} source)return await Scope(grant.RootId,ct);
        if(source.Kind==LibraryTargetKind.Directory&&source.Path is {} sourcePath&&LibraryServer.IsVolumeRoot(sourcePath))throw new UnauthorizedAccessException("Laufwerkswurzeln werden nicht freigegeben. Einen Musikunterordner auswählen.");
        if(accessScopes.TryGetValue(grant.Id,out var cached)&&cached.Expires>DateTime.UtcNow)return cached.Nodes;
        virtualSources[grant.RootId]=source;
        var result=new List<PlaylistNode>{new(){Id=grant.RootId,Name=source.Name,NodeType=PlaylistNodeType.Folder}};
        if(source.Kind==LibraryTargetKind.TraktorCollection)
        {
            var known=JsonSerializer.Deserialize<SyncState>(await state.ReadAsync("traktor-sync-v1",ct)??"{}")??new();
            var ids=known.Entities.Values.Where(e=>e.Kind is "playlist" or "folder").Select(e=>e.LocalId).ToHashSet();
            foreach(var node in (await playlists.GetAllNodesAsync(ct)).Where(n=>ids.Contains(n.Id)))result.Add(new(){Id=node.Id,Name=node.Name,NodeType=node.NodeType,ParentId=node.ParentId is {} parent&&ids.Contains(parent)?parent:grant.RootId});
        }
        if(source.Kind==LibraryTargetKind.Directory)
        {
            var pending=new Stack<(string Path,long Parent)>();pending.Push((source.Path!,grant.RootId));
            while(pending.Count>0)
            {
                ct.ThrowIfCancellationRequested();var item=pending.Pop();string[] children;
                try{children=Directory.GetDirectories(item.Path);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){continue;}
                foreach(var path in children.Order(StringComparer.OrdinalIgnoreCase))
                {
                    try{if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))continue;}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){continue;}
                    if(result.Count>=16000)throw new IOException("Zu viele Unterordner. Bitte einen kleineren Musikordner freigeben.");
                    var id=SourceId("folder:"+Path.GetFullPath(path).TrimEnd('\\','/').ToUpperInvariant());virtualSources[id]=new(LibraryTargetKind.Directory,Path.GetFileName(path),Path:path);
                    result.Add(new(){Id=id,ParentId=item.Parent,Name=Path.GetFileName(path),NodeType=PlaylistNodeType.Folder});pending.Push((path,id));
                }
            }
        }
        var nodes=result.ToArray();accessScopes[grant.Id]=(DateTime.UtcNow.AddSeconds(30),nodes);return nodes;
    }
}
