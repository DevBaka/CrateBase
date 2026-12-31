using Cratebase.Core.Models;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
namespace Cratebase.Server;
public sealed record NativeListeningPlay(long TrackId,TrackQuery Query,string Mode="dj",string? MixStyle=null,long? ResolvedFromId=null);
public sealed partial class Collaboration
{
    private CollabGrant? nativeRoomGrant,nativeLibraryGrant;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long,CollabGrant> nativeRoomGrants=new();
    private readonly SemaphoreSlim nativeGrantGate=new(1,1);
    private CollabGrant? RoomGrant(CollabState state,Guid id)=>state.Grants.FirstOrDefault(g=>g.Id==id&&g.ExpiresUtc>DateTime.UtcNow)
        ??sessionTrackGrants.Values.FirstOrDefault(g=>g.Id==id)??(nativeRoomGrants.Values.FirstOrDefault(g=>g.Id==id)??(nativeLibraryGrant?.Id==id?nativeLibraryGrant:null));
    private async Task<CollabGrant> NativeGrant(CancellationToken ct,long? selectedRoot=null)
    {
        await nativeGrantGate.WaitAsync(ct);try
        {
            var target=await EnsureTaggedCollectionAsync(create:true,ct:ct)??throw new InvalidOperationException("Shared Collection fehlt.");
            nativeLibraryGrant??=new(Guid.NewGuid(),"Eigene Bibliothek · App",0,"",new(true,false,false,true),DateTime.MaxValue);
            if(selectedRoot.HasValue&&selectedRoot!=target.RootId)target=(await ReadAsync(ct)).Collections.FirstOrDefault(c=>c.RootId==selectedRoot&&c.Shared)??throw new ArgumentException("Hörraum nicht verfügbar.");
            var result=nativeRoomGrants.GetOrAdd(target.RootId,root=>new(Guid.NewGuid(),"Eigene App",root,"",new(true,false,true,true,true,true),DateTime.MaxValue));
            if(!selectedRoot.HasValue)nativeRoomGrant=result;
            return result;
        }finally{nativeGrantGate.Release();}
    }
    public async Task<CollabRoomState> NativeRoomAsync(StreamCache cache,ServerSettings settings,CollabRoomCommand? command,CancellationToken ct,long? selectedRoot=null)
    {
        var grant=await NativeGrant(ct,selectedRoot);
        for(var retry=0;;retry++)
        {
            var current=await LocalRoom(grant,null,cache,settings,ct);if(command==null)return current;
            var action=command.Action=="toggle"?(current.Playing?"pause":"resume"):command.Action;
            try{return await LocalRoom(grant,command with{Action=action,Revision=current.Revision,Operation=command.Operation==Guid.Empty?Guid.NewGuid():command.Operation},cache,settings,ct);}catch(SharedEditConflictException) when(retry<3){}
        }
    }
    public async Task<CollabRoomState> NativePlayAsync(NativeListeningPlay input,StreamCache cache,ServerSettings settings,CancellationToken ct,long? selectedRoot=null)
    {
        var grant=await NativeGrant(ct,selectedRoot);var library=nativeLibraryGrant!;
        if(input.Mode is not("dj" or "order" or "shuffle"))throw new ArgumentException("Ungültiger Hörmodus.");
        if(input.MixStyle!=null&&input.MixStyle is not("genre" or "short" or "smooth" or "off"))throw new ArgumentException("Ungültiger Automix-Stil.");
        var options=JsonSerializer.Serialize(new{sort=input.Query.Sort,descending=input.Query.Descending,searchField=input.Query.SearchField,filters=input.Query.Filters});
        var validated=BrowserQuery(input.Query,options);
        var selectedId=input.ResolvedFromId??input.TrackId;
        if(!await query.MatchesAsync(validated,selectedId,ct))throw new ArgumentException("Track entspricht nicht Quelle, Suche oder Filtern.");
        if(input.ResolvedFromId is {} originalId)
        {
            var original=await tracks.GetByIdAsync(originalId,ct)??throw new ArgumentException("Originaleintrag fehlt.");
            var recovered=await new MissingTrackVersionResolver(query,roots).FindAsync(original,validated,ct,true);
            if(recovered.Track?.Id!=input.TrackId)throw new ArgumentException("Wiedergefundene Audioversion hat sich geändert; erneut auswählen.");
        }
        else
        {
            var selected=await tracks.GetByIdAsync(selectedId,ct)??throw new ArgumentException("Ausgewählter Eintrag fehlt.");
            var selectedFileRoot=(await roots.GetAllAsync(ct)).FirstOrDefault(r=>r.Id==selected.LibraryRootId);
            if(selectedFileRoot==null||!File.Exists(LibraryServer.ContainedPath(selectedFileRoot.Path,selected.RelativePath)))
            {
                var recovered=await new MissingTrackVersionResolver(query,roots).FindAsync(selected,validated,ct,true);
                if(recovered.Track==null)throw new ArgumentException("Ausgewählte Datei nicht erreichbar. "+recovered.Message);
                input=input with{TrackId=recovered.Track.Id,ResolvedFromId=selectedId};
            }
        }
        if(await PlayMirroredSelectionAsync(input,grant,ct))return await NativeRoomAsync(cache,settings,null,ct,grant.RootId);
        await PrepareWebRoomTrackAsync(library,grant,input.TrackId,ct);
        var origin=new RoomSource(library.Id,0,input.Query.Search??"",selectedId,options){NativeSource=input.Query.Source,Label=input.Query.Source.Name};origin.Played.Add(selectedId);
        for(var retry=0;;retry++)
        {
            var current=await LocalRoom(grant,null,cache,settings,ct);
            try{return await LocalRoom(grant,new("play",current.Revision,Guid.NewGuid(),input.TrackId,PlaybackMode:input.Mode,MixStyle:input.MixStyle),cache,settings,ct,origin);}catch(SharedEditConflictException) when(retry<3){}
        }
    }
    public async Task<string> NativeMixFileAsync(string key,CancellationToken ct,long? selectedRoot=null)
    {
        var grant=await NativeGrant(ct,selectedRoot);await roomGate.WaitAsync(ct);try
        {if(!rooms.TryGetValue(grant.RootId,out var room)||!room.MixActive||room.MixJob?.IsCompletedSuccessfully!=true||room.MixJob.Result.Info.Key!=key)throw new KeyNotFoundException("Übergang nicht aktiv.");return room.MixJob.Result.File;}
        finally{roomGate.Release();}
    }
    public async Task<CollabGrant> NativePresenceGrantAsync(CancellationToken ct)=>await NativeGrant(ct);
    internal async Task NativeRadioAsync(HttpContext context,string key,long? root,StreamCache cache,ServerSettings settings)
        =>await HandleRadioAsync(context,await NativeGrant(context.RequestAborted,root),cache,settings,key);
    internal async Task NativeToolsAsync(HttpContext context,ServerSettings settings)
    {await NativeGrant(context.RequestAborted);await HandleTrackToolsAsync(context,nativeLibraryGrant!,await AccessScopeAsync(nativeLibraryGrant!,context.RequestAborted),settings,()=>{});}
    internal async Task NativePresenceAsync(HttpContext context)=>await HandlePresenceAsync(context,await NativeGrant(context.RequestAborted));
    public async Task SetDesktopListeningAsync(bool shared,bool visible,CancellationToken ct,long? selectedRoot=null)
    {
        var grant=await NativeGrant(ct,selectedRoot);HostRoomRoot=shared?grant.RootId:null;HostPublicPresence=visible;
        await ChangeAsync(s=>{s.DesktopShared=shared;if(shared)s.PreferredDesktopRoom=grant.RootId;},ct);
        foreach(var key in listeners.Keys.Where(k=>k.Grant==Guid.Empty))listeners.TryRemove(key,out _);
    }
}
