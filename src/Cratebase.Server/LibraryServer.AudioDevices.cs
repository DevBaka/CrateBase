using System.Security.Cryptography;
using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed record AudioDevice(string Id,string Name,string Kind,double Volume,bool Online);
public sealed record AudioDeviceState(AudioDevice[] Devices,string? SelectedId,long? RoomRoot,long Revision,double? DesiredVolume,long VolumeRevision,string? SelfId=null,string? Epoch=null,long? PlaybackTrackId=null,double? PlaybackPositionMs=null,bool PlaybackPlaying=false);
public sealed record AudioDeviceRegistration(string Id,string Name,string Kind,double Volume);
public sealed record AudioDeviceSelection(string Id,long Root);
public sealed record AudioDeviceVolume(string Id,double Volume);
/// <summary>Owner-scoped output coordination. Not public listener presence. Selection is runtime-only.</summary>
public sealed partial class LibraryServer
{
    private sealed class Output {public required AudioDevice Device;public DateTime Seen;public double? DesiredVolume;public long VolumeRevision;}
    private readonly Dictionary<string,Output> outputs=[];private readonly object outputGate=new();private readonly SemaphoreSlim outputSelectionGate=new(1,1);
    private string outputEpoch=Guid.NewGuid().ToString("N");private string? selectedOutput;private long? outputRoot;private long outputRevision;private string? pairingCode;private DateTime pairingExpires;
    public string CreateOutputPairingCode(){lock(outputGate){pairingCode=Convert.ToHexString(RandomNumberGenerator.GetBytes(8));pairingExpires=DateTime.UtcNow.AddMinutes(5);return pairingCode;}}
    internal bool AcceptOutputPairingCode(string code){lock(outputGate){if(pairingCode==null||DateTime.UtcNow>pairingExpires||code.Length!=pairingCode.Length)return false;if(!CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(code.ToUpperInvariant()),System.Text.Encoding.UTF8.GetBytes(pairingCode)))return false;pairingCode=null;return true;}}
    public async Task<AudioDeviceState> ReadAudioDevicesAsync(string? client=null,CancellationToken ct=default)
    {
        Cratebase.Core.Abstractions.RemotePlaybackState? presented=null;
        if(playback!=null){presented=await playback.ReadAsync(ct);RegisterOutput(new("desktop",Environment.MachineName+" · Desktop","desktop",presented.Volume));}
        lock(outputGate){if(selectedOutput==null&&Collaboration?.DesktopRoomRoot is {} activeRoot){selectedOutput="desktop";outputRoot=activeRoot;outputRevision++;}var now=DateTime.UtcNow;foreach(var key in outputs.Where(p=>p.Key!="desktop"&&now-p.Value.Seen>TimeSpan.FromMinutes(5)).Select(p=>p.Key).ToArray())outputs.Remove(key);
            return new(outputs.Values.Select(o=>o.Device with{Online=now-o.Seen<TimeSpan.FromSeconds(15)}).ToArray(),selectedOutput,outputRoot,outputRevision,client!=null&&outputs.TryGetValue(client,out var value)?value.DesiredVolume:null,client!=null&&outputs.TryGetValue(client,out value)?value.VolumeRevision:0,client,outputEpoch,presented?.TrackId,presented?.PositionMs,presented?.Playing==true);}
    }
    private void RegisterOutput(AudioDeviceRegistration input)
    {
        if(string.IsNullOrWhiteSpace(input.Id)||input.Id.Length>100||string.IsNullOrWhiteSpace(input.Name)||input.Name.Length>80||input.Kind is not("android" or "browser" or "desktop")||!double.IsFinite(input.Volume)||input.Volume is <0 or >100)throw new ArgumentException("Ungültiges Audiogerät.");
        lock(outputGate){if(!outputs.TryGetValue(input.Id,out var device)){if(outputs.Count>=64)throw new ArgumentException("Zu viele Audiogeräte.");outputs[input.Id]=device=new(){Device=new(input.Id,input.Name,input.Kind,input.Volume,true)};}device.Device=device.Device with{Name=input.Name,Volume=input.Volume};device.Seen=DateTime.UtcNow;
            if(device.DesiredVolume is {} desired&&Math.Abs(desired-input.Volume)<.5)device.DesiredVolume=null;}
    }
    public async Task<AudioDeviceState> RegisterAudioDeviceAsync(AudioDeviceRegistration input,CancellationToken ct=default){if(input.Kind=="desktop"||input.Id=="desktop")throw new ArgumentException("Reserviertes Gerät.");RegisterOutput(input);return await ReadAudioDevicesAsync(input.Id,ct);}
    public async Task<AudioDeviceState> SelectAudioDeviceAsync(AudioDeviceSelection input,CancellationToken ct=default)
    {
        await outputSelectionGate.WaitAsync(ct);try{
            await ReadAudioDevicesAsync(ct:ct);lock(outputGate){if(!outputs.TryGetValue(input.Id,out var device)||DateTime.UtcNow-device.Seen>TimeSpan.FromSeconds(15))throw new ArgumentException("Gerät ist nicht mehr verbunden.");}
            // Validate the room before stopping the existing endpoint.
            await ReadListeningRoomAsync(input.Root,ct:ct);
            await SetListeningModeAsync(input.Id=="desktop",Collaboration!.HostPublicPresence,ct,input.Root);
            lock(outputGate){selectedOutput=input.Id;outputRoot=input.Root;outputRevision++;}
            return await ReadAudioDevicesAsync(ct:ct);
        }finally{outputSelectionGate.Release();}
    }
    public async Task ReleaseAudioDeviceAsync(string id,CancellationToken ct=default)
    {
        await outputSelectionGate.WaitAsync(ct);try{
            if(id=="desktop"&&Collaboration?.DesktopRoomRoot is {} departedRoot){await Collaboration.RemoveLocalSessionSourcesAsync(departedRoot,ct,forgetSelection:false);await SetListeningModeAsync(false,Collaboration.HostPublicPresence,ct);}
            lock(outputGate){if(selectedOutput==id){selectedOutput=null;outputRoot=null;outputRevision++;}}
        }finally{outputSelectionGate.Release();}
    }
    public async Task<AudioDeviceState> SetAudioDeviceVolumeAsync(AudioDeviceVolume input,CancellationToken ct=default)
    {
        if(!double.IsFinite(input.Volume)||input.Volume is <0 or >100)throw new ArgumentException("Lautstärke 0–100 wählen.");
        lock(outputGate){if(!outputs.TryGetValue(input.Id,out var device)||DateTime.UtcNow-device.Seen>TimeSpan.FromSeconds(15))throw new ArgumentException("Gerät ist nicht mehr verbunden.");device.DesiredVolume=input.Volume;device.VolumeRevision++;}
        if(input.Id=="desktop"&&playback!=null)await playback.CommandAsync(new("volume",Volume:input.Volume),ct);
        return await ReadAudioDevicesAsync(ct:ct);
    }
}

