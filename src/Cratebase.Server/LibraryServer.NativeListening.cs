using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
namespace Cratebase.Server;
public sealed partial class LibraryServer
{
    public async Task<DiscoverySnapshot> DiscoverMusicAsync(long root,DiscoveryCommand? command=null,CancellationToken ct=default){await EnsureNativeClientAsync(ct);return await Collaboration!.DesktopDiscoveryAsync(root,command??new(),activeSettings!,_cache,()=>Notify(),ct);}
    public async Task<ListeningRoomChoice[]> DiscoveryRoomsAsync(CancellationToken ct=default){await EnsureNativeClientAsync(ct);return await Collaboration!.ListeningRoomsAsync(ct);}
    public async Task<CollabRoomState> ReadListeningRoomAsync(long root,CollabRoomCommand? command=null,CancellationToken ct=default){await EnsureNativeClientAsync(ct);return await Collaboration!.NativeRoomAsync(_cache,activeSettings!,command,ct,root);}
    public async Task PlayListeningSourceAsync(long id,Cratebase.Core.Models.TrackQuery query,CancellationToken ct=default,long? resolvedFromId=null)
    {await EnsureNativeClientAsync(ct);var settings=activeSettings!;var root=Collaboration!.DesktopRoomRoot;var room=await Collaboration.NativeRoomAsync(_cache,settings,null,ct,root);await Collaboration.NativePlayAsync(new(id,query,room.PlaybackMode=="off"?"order":room.PlaybackMode,ResolvedFromId:resolvedFromId),_cache,settings,ct,root);}
    public async Task<System.Text.Json.JsonElement> ListeningLinkAsync(long root,string? url=null,bool cancel=false,CancellationToken ct=default){await EnsureNativeClientAsync(ct);return await Collaboration!.DesktopLinkAsync(root,url,cancel,_cache,activeSettings!,()=>Notify(),ct);}
    private void MapNativeListening(WebApplication app,ServerSettings settings)
    {
        app.MapGet("/api/listening/devices",async(CancellationToken ct)=>await ReadAudioDevicesAsync(ct:ct));
        app.MapPost("/api/listening/devices/register",async(AudioDeviceRegistration input,CancellationToken ct)=>await RegisterAudioDeviceAsync(input,ct));
        app.MapPost("/api/listening/devices/release",async(AudioDeviceVolume input,CancellationToken ct)=>{await ReleaseAudioDeviceAsync(input.Id,ct);return Results.NoContent();});
        app.MapPost("/api/listening/devices/select",async(AudioDeviceSelection input,CancellationToken ct)=>await SelectAudioDeviceAsync(input,ct));
        app.MapPost("/api/listening/devices/volume",async(AudioDeviceVolume input,CancellationToken ct)=>await SetAudioDeviceVolumeAsync(input,ct));
        app.MapGet("/api/listening/room",async(long? root,CancellationToken ct)=>await Collaboration!.NativeRoomAsync(_cache,settings,null,ct,root));
        app.MapPost("/api/listening/room",async(CollabRoomCommand command,long? root,CancellationToken ct)=>await Collaboration!.NativeRoomAsync(_cache,settings,command,ct,root));
        app.MapPost("/api/listening/play",async(NativeListeningPlay request,long? root,CancellationToken ct)=>await Collaboration!.NativePlayAsync(request with{Query=request.Query with{Source=await ValidateTarget(request.Query.Source,ct)}},_cache,settings,ct,root));
        app.MapGet("/api/listening/mix/{key}",async(string key,int? bitrate,long? root,CancellationToken ct)=>
        {var file=await Collaboration!.NativeMixFileAsync(key,ct,root);var output=await _cache.PrepareAsync(file,bitrate??160,settings,ct);return Results.File(new FileStream(output,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete,65536,true),"audio/mpeg",enableRangeProcessing:true);});
        app.MapGet("/api/listening/radio/{key}",async(HttpContext context,string key,long? root)=>await Collaboration!.NativeRadioAsync(context,key,root,_cache,settings));
        app.MapGet("/api/listening/track-tools",async(HttpContext context)=>await Collaboration!.NativeToolsAsync(context,settings));
        app.MapPost("/api/listening/presence",async(HttpContext context)=>await Collaboration!.NativePresenceAsync(context));
    }
    public async Task SetListeningModeAsync(bool shared,bool visible,CancellationToken ct=default,long? selectedRoot=null)
    {
        if(shared)await EnsureNativeClientAsync(ct);
        if(Collaboration==null||shared&&activeSettings==null)throw new InvalidOperationException("Server ist nicht gestartet.");
        if(shared)activeSettings!.AllowHostRoomPlayback=true;
        await Collaboration.SetDesktopListeningAsync(shared,visible,ct,selectedRoot);
    }
}
