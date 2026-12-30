using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Cratebase.Core.Models;
namespace Cratebase.Server;

public sealed partial class LibraryServer
{
    public Func<JsonElement,CancellationToken,Task<object>>? DesktopIntegrationControl {get;set;}
    private sealed record HaNode(LibraryTarget Source,long? TrackId=null,int Offset=0,string? Search=null,Guid? PeerId=null,long? RemoteNode=null);
    public sealed record HaItem(string Id,string Title,string Subtitle,bool Folder,bool Playable);
    public sealed record HaLibraryPage(string Title,HaItem[] Items,int Total,string? Next=null);
    public sealed record HaPlay(string Node);
    private static readonly JsonSerializerOptions HaJson=new(JsonSerializerDefaults.Web);
    private static string HaKey(HaNode node)=>WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(node,HaJson));
    private static HaNode HaDecode(string key)
    {
        if(key.Length>8192)throw new ArgumentException("Ungültiger Browserpfad.");
        try{return JsonSerializer.Deserialize<HaNode>(WebEncoders.Base64UrlDecode(key),HaJson)??throw new ArgumentException("Browserpfad fehlt.");}
        catch(Exception ex) when(ex is JsonException or FormatException){throw new ArgumentException("Ungültiger Browserpfad.");}
    }
    private Task<object> HaControl(JsonElement request,CancellationToken ct)=>DesktopIntegrationControl?.Invoke(request,ct)??throw new InvalidOperationException("Desktop-Player ist noch nicht bereit.");
    private void MapHomeAssistant(WebApplication app)
    {
        // These routes stay behind the existing owner API key middleware, never an invitation or OBS token.
        app.MapGet("/api/home-assistant/state",(CancellationToken ct)=>HaControl(JsonSerializer.SerializeToElement(new{action="state"}),ct));
        app.MapGet("/api/home-assistant/invitation",async(CancellationToken ct)=>new{invitation=JsonSerializer.Deserialize<string>(await collaborationState!.ReadAsync("pc-host-invitation-v1",ct)??"null")??throw new ArgumentException("Zuerst den Host im PC-Assistenten einrichten.")});
        app.MapGet("/api/home-assistant/catalog",(CancellationToken ct)=>HaControl(JsonSerializer.SerializeToElement(new{action="catalog"}),ct));
        app.MapGet("/api/home-assistant/library",async(string? node,string? search,CancellationToken ct)=>await HaBrowse(node,search,ct));
        app.MapPost("/api/home-assistant/control",async(JsonElement request,CancellationToken ct)=>
        {
            if(!request.TryGetProperty("action",out var action)||action.GetString() is not("tag" or "playlist" or "next" or "previous" or "toggle" or "play" or "pause" or "seek" or "volume" or "volume_set"))throw new ArgumentException("Unbekannte Playeraktion.");
            return await HaControl(request,ct);
        });
        app.MapPost("/api/home-assistant/play",async(HaPlay request,CancellationToken ct)=>
        {
            var selected=HaDecode(request.Node);if(selected.TrackId is not {} id)throw new ArgumentException("Song auswählen.");
            if(selected.PeerId is {} peerId)
            {
                var peer=Collaboration!.AvailableSessionPeers.FirstOrDefault(p=>p.Id==peerId)??throw new KeyNotFoundException("Remote-Quelle ist nicht mehr online.");
                var output=JsonSerializer.SerializeToElement(await HaControl(JsonSerializer.SerializeToElement(new{action="state"}),ct),HaJson);
                if(output.TryGetProperty("shared",out var shared)&&!shared.GetBoolean())return await HaControl(JsonSerializer.SerializeToElement(new{action="remote_load",peerId,node=selected.RemoteNode??peer.Cached!.RootId,trackId=id,offset=selected.Offset,search=selected.Search}),ct);
                await Collaboration.PlayHomeAssistantRemoteAsync(peer,id,selected.RemoteNode??peer.Cached!.RootId,selected.Search,selected.Offset,_cache,activeSettings!,ct);
                return await HaControl(JsonSerializer.SerializeToElement(new{action="state"}),ct);
            }
            var target=await ValidateTarget(selected.Source,ct);
            if(!await query.ContainsAsync(target,id,ct))throw new KeyNotFoundException("Song nicht in dieser Quelle.");
            var requestQuery=new TrackQuery(target,selected.Search,Limit:200,Offset:Math.Max(0,selected.Offset));
            return await HaControl(JsonSerializer.SerializeToElement(new{action="load",trackId=id,query=requestQuery},HaJson),ct);
        });
    }
    private async Task<HaLibraryPage> HaBrowse(string? key,string? search,CancellationToken ct)
    {
        if(search?.Length>256)throw new ArgumentException("Suchbegriff zu lang.");
        HaItem Item(LibraryTarget source)=>new(HaKey(new(source)),source.Name,"",true,false);
        if(string.IsNullOrEmpty(key)&&string.IsNullOrWhiteSpace(search))
        {
            var choices=await PcShareChoicesAsync(ct);var result=new List<HaItem>();var indexed=await roots.GetAllAsync(ct);
            foreach(var choice in choices)
            {
                var target=choice.Target;
                if(target.Kind==LibraryTargetKind.Directory)
                {
                    var root=indexed.Where(r=>!r.SessionCache&&PcContains(r.Path,target.Path!)).OrderBy(r=>r.Path.Length).FirstOrDefault();
                    if(root==null)continue;target=target with{PlaylistId=root.Id,Path=Path.GetRelativePath(root.Path,target.Path!)};
                }
                result.Add(Item(target));
            }
            foreach(var list in (await playlists.GetAllNodesAsync(ct)).Where(n=>n.ParentId==null))result.Add(Item(new(list.NodeType==PlaylistNodeType.Folder?LibraryTargetKind.PlaylistFolder:LibraryTargetKind.Playlist,list.Name,list.Id)));
            if(Collaboration!=null)foreach(var peer in Collaboration.AvailableSessionPeers.Where(p=>p.Cached!=null).DistinctBy(p=>(p.Cached!.HostId,p.Cached.RootId)))
            {
                var title=(peer.Cached!.SourcePathLabel??peer.Cached.Name)+" · Remote "+(peer.Cached.OwnerName??peer.Name);
                result.Add(new(HaKey(new(new(LibraryTargetKind.Collection,title),PeerId:peer.Id,RemoteNode:peer.Cached.RootId)),title,"Online-Freigabe",true,false));
            }
            return new("Cratebase · Musik",result.DistinctBy(i=>i.Id).ToArray(),result.Count);
        }
        var navigation=string.IsNullOrEmpty(key)?new HaNode(new(LibraryTargetKind.Collection,"Alle Songs")):HaDecode(key);
        if(navigation.TrackId!=null)throw new ArgumentException("Song ist kein Ordner.");
        if(navigation.PeerId is {} remoteId)
        {
            var peer=Collaboration!.AvailableSessionPeers.FirstOrDefault(p=>p.Id==remoteId)??throw new KeyNotFoundException("Remote-Quelle ist nicht mehr online.");
            using var client=new CollaborationClient(Collaboration,tracks,roots,playlists);var catalog=await client.CatalogAsync(peer,ct);
            var remoteNode=navigation.RemoteNode??catalog.RootId;var remoteSearch=search??navigation.Search;var remoteOffset=search!=null?0:navigation.Offset;
            var remotePage=await client.PageAsync(peer,remoteNode,remoteOffset,remoteSearch,ct);var items=new List<HaItem>();
            if(remoteOffset==0&&string.IsNullOrWhiteSpace(remoteSearch))foreach(var child in catalog.Nodes.Where(n=>n.ParentId==remoteNode))items.Add(new(HaKey(navigation with{RemoteNode=child.Id,Offset=0}),child.Name,"",true,false));
            var remoteTracks=remotePage.Tracks.Take(50).ToArray();items.AddRange(remoteTracks.Select((t,index)=>new HaItem(HaKey(navigation with{TrackId=t.Id,Offset=remoteOffset+index,Search=remoteSearch}),t.Title,t.Artist,false,true)));
            return new(navigation.Source.Name,items.ToArray(),remotePage.Total,remoteOffset+remoteTracks.Length<remotePage.Total?HaKey(navigation with{Offset=remoteOffset+remoteTracks.Length,Search=remoteSearch}):null);
        }
        var source=await ValidateTarget(navigation.Source,ct);var term=search??navigation.Search;
        var offset=search!=null?0:Math.Max(0,navigation.Offset);var children=new List<HaItem>();
        if(offset==0&&string.IsNullOrWhiteSpace(term))
        {
            if(source.Kind==LibraryTargetKind.Directory)
            {
                var root=(await roots.GetAllAsync(ct)).Single(r=>r.Id==navigation.Source.PlaylistId);
                foreach(var folder in Directory.EnumerateDirectories(source.Path!).Where(d=>(File.GetAttributes(d)&FileAttributes.ReparsePoint)==0).Order(StringComparer.OrdinalIgnoreCase).Take(1000))
                    children.Add(Item(new(LibraryTargetKind.Directory,Path.GetFileName(folder),root.Id,Path.GetRelativePath(root.Path,folder))));
            }
            else if(source.Kind==LibraryTargetKind.TraktorCollection)
            {
                var sync=JsonSerializer.Deserialize<Cratebase.Import.SyncState>(await collaborationState!.ReadAsync("traktor-sync-v1",ct)??"{}")??new();
                var allowed=sync.Entities.Values.Where(e=>e.Kind is "playlist" or "folder").Select(e=>e.LocalId).ToHashSet();
                foreach(var list in (await playlists.GetAllNodesAsync(ct)).Where(n=>allowed.Contains(n.Id)&&(!n.ParentId.HasValue||!allowed.Contains(n.ParentId.Value))))children.Add(Item(new(list.NodeType==PlaylistNodeType.Folder?LibraryTargetKind.PlaylistFolder:LibraryTargetKind.Playlist,list.Name,list.Id,TraktorOnly:true)));
            }
            else if(source.Kind==LibraryTargetKind.PlaylistFolder)
                foreach(var list in (await playlists.GetAllNodesAsync(ct)).Where(n=>n.ParentId==source.PlaylistId))children.Add(Item(new(list.NodeType==PlaylistNodeType.Folder?LibraryTargetKind.PlaylistFolder:LibraryTargetKind.Playlist,list.Name,list.Id,TraktorOnly:navigation.Source.TraktorOnly)));
        }
        var request=new TrackQuery(source,term,Limit:50,Offset:offset);
        var page=await query.QueryAsync(request,ct);var totals=await query.TotalsAsync(request,ct);
        children.AddRange(page.Select(t=>new HaItem(HaKey(new(navigation.Source,t.Id,offset,term)),t.DisplayTitle,t.DisplayArtist,false,true)));
        var next=offset+page.Count<totals.Count?HaKey(new(navigation.Source,Offset:offset+page.Count,Search:term)):null;
        return new(source.Name,children.ToArray(),totals.Count,next);
    }
}
