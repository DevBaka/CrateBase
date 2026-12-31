using Cratebase.Analysis;
namespace Cratebase.Server;

public sealed record LiveTransition(RoomMixInfo? Plan,float[][] WaveA,float[][] WaveB,long DurationA,long DurationB,string Status,LiveDjSettings? Settings=null,bool AwaitingApproval=false,Cratebase.Core.Models.WaveformData? DetailA=null,Cratebase.Core.Models.WaveformData? DetailB=null);
public sealed partial class Collaboration
{
    internal async Task QueueLiveSelectionAsync(long root,IReadOnlyList<long> ids,StreamCache cache,ServerSettings settings,CancellationToken ct)
    {
        var grant=await NativeGrant(ct,root);var current=await NativeRoomAsync(cache,settings,null,ct,root);
        if(current.Queue.Skip(Math.Max(0,current.Index+1)).Count(e=>!e.Automatic)+ids.Distinct().Count()>200)throw new ArgumentException("Nicht genügend Platz in der Warteschlange.");
        foreach(var id in ids.Distinct())await PrepareWebRoomTrackAsync(nativeLibraryGrant!,grant,id,ct);
        foreach(var id in ids.Distinct())await NativeRoomAsync(cache,settings,new("enqueue",0,Guid.NewGuid(),id),ct,root);
    }
    public async Task<LiveTransition> ReadLiveTransitionAsync(long root,CancellationToken ct=default)
    {
        if(await SharedRoomOwnerAsync(root,ct) is {} owner)return await ReadPeerTransitionAsync(owner,ct);
        await roomGate.WaitAsync(ct);try
        {
            if(!rooms.TryGetValue(root,out var room))return new(null,[],[],0,0,"Noch kein laufender Track.");
            if(room.MixJob?.IsCompletedSuccessfully==true){var r=room.MixJob.Result;var review=(r.Info.RequiresReview||room.DjSettings.ReviewWarnings&&r.Info.Warnings?.Length>0)&&room.ApprovedMixKey!=room.MixJob.Result.Info.Key;return new(r.Info,r.WaveA,r.WaveB,r.DurationA,r.DurationB,review&&room.DjSettings.RunsAutonomously&&room.Mode=="dj"?"Autonom: nächster geeigneter Mix oder Ausweichübergang wird vorbereitet.":review?"Vorschlag abgelehnt · aktuell keine weitere Analyse aktiv. Sync/Phrasen nicht bestätigt; nicht zur Wiedergabe freigegeben.":room.MixActive?"Übergang bereit":"Analyse bereit; für diesen Durchlauf zu spät.",room.DjSettings,review,r.DetailA,r.DetailB);}
            return new(null,[],[],0,0,room.MixError??(room.MixJob?.IsFaulted==true?room.MixJob.Exception!.GetBaseException().Message:room.MixJob!=null?$"Nachfolger-Suche · {room.RejectedMixTracks.Count} verworfen · aktueller Kandidat seit {Math.Max(0,(int)(DateTime.UtcNow-room.MixStartedUtc).TotalSeconds)} s"+(room.MixSelectionNote is {} note?" · "+note:""):room.MixStyle=="off"?"Automix ist ausgeschaltet.":"Automix ist eingeschaltet · Track oder Quelle auswählen."));
        }finally{roomGate.Release();}
    }
    public async Task<string> LivePreviewFileAsync(long root,string key,CancellationToken ct=default)
    {
        if(await SharedRoomOwnerAsync(root,ct) is {} owner)
        {
            var current=await ReadPeerTransitionAsync(owner,ct);
            if(current.Plan?.Key!=key)throw new InvalidOperationException("Vorschlag wurde inzwischen ersetzt. Analyse neu laden.");
            return await PreparePeerMixAsync(root,owner,current.Plan,ct,preview:true);
        }
        RoomMixResult selected;
        await roomGate.WaitAsync(ct);try
        {if(!rooms.TryGetValue(root,out var room)||room.MixJob?.IsCompletedSuccessfully!=true||room.MixJob.Result.Info.Key!=key)throw new InvalidOperationException("Vorschlag wurde inzwischen ersetzt. Analyse neu laden.");selected=room.MixJob.Result;}
        finally{roomGate.Release();}
        return (selected.Preview==null?selected:await selected.Preview(ct)).File;
    }
}
public sealed partial class LibraryServer
{
    public async Task QueueLiveTracksAsync(long root,IReadOnlyList<long> ids,Cratebase.Core.Models.TrackQuery source,CancellationToken ct=default)
    {
        if(ids.Count>20)throw new ArgumentException("Höchstens 20 Vorschläge auf einmal einreihen.");
        await EnsureNativeClientAsync(ct);var settings=activeSettings!;
        foreach(var id in ids.Distinct())if(!await query.MatchesAsync(source,id,ct))throw new ArgumentException("Vorschlag entspricht nicht mehr der gewählten Quelle/den Filtern.");
        await Collaboration!.QueueLiveSelectionAsync(root,ids,_cache,settings,ct);
    }
    public async Task StartLiveSourceAsync(long root,long track,Cratebase.Core.Models.TrackQuery query,string style,CancellationToken ct=default,string mode="dj",long? resolvedFromId=null)
    {
        await EnsureNativeClientAsync(ct);var settings=activeSettings!;
        if(style is not("genre" or "short" or "smooth"))throw new ArgumentException("Ungültiger Automix-Stil.");
        // An explicit play must interrupt the old pair before changing its settings.
        // Otherwise the audible-mix edit guard rejects the click before it can play.
        await Collaboration!.NativePlayAsync(new(track,query,mode,style,resolvedFromId),_cache,settings,ct,root);
        await SelectAudioDeviceAsync(new("desktop",root),ct);
    }
    public Task<LiveTransition> ReadLiveTransitionAsync(long root,CancellationToken ct=default)=>Collaboration!.ReadLiveTransitionAsync(root,ct);
    public Task<string> LivePreviewFileAsync(long root,string key,CancellationToken ct=default)=>Collaboration!.LivePreviewFileAsync(root,key,ct);
}
