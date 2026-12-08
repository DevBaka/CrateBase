using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private async Task MaterializeApprovedMix(CollabGrant grant,PlaylistNode[] scope,string key,StreamCache cache,ServerSettings settings,CancellationToken ct)
    {
        RoomMixResult selected;
        await roomGate.WaitAsync(ct);try
        {
            if(!rooms.TryGetValue(grant.RootId,out var room)||room.MixJob?.IsCompletedSuccessfully!=true||room.MixJob.Result.Info.Key!=key)throw new ArgumentException("Vorschlag wurde inzwischen ersetzt.");
            selected=room.MixJob.Result;
            if(selected.Preview!=null)room.PendingPreviewKey=key;
        }finally{roomGate.Release();}
        if(selected.Preview==null)return;
        var prepared=false;
        try
        {
        // Explicit approval may be expensive, but it must not hold the room's
        // state lock while the ongoing audio needs its next clock update.
        var rendered=await selected.Preview(ct);
        var next=await ListeningTrack(selected.Info.NextTrackId,grant,scope,ct);
        var root=(await roots.GetAllAsync(ct)).First(r=>r.Id==next.LibraryRootId);
        var original=LibraryServer.ContainedPath(root.Path,next.RelativePath);
        if(!settings.ContinuousRoomAudioEnabled)foreach(var rate in StreamCache.Bitrates){await cache.PrepareAsync(original,rate,settings,ct);await cache.PrepareAsync(rendered.File,rate,settings,ct);}
        await roomGate.WaitAsync(ct);try
        {
            if(!rooms.TryGetValue(grant.RootId,out var room)||room.MixJob?.IsCompletedSuccessfully!=true||room.MixJob.Result.Info.Key!=key)throw new ArgumentException("Vorschlag wurde während der Vorbereitung ersetzt.");
            room.MixJob=Task.FromResult(rendered with{Info=rendered.Info with{Key=key}});
            prepared=true;
        }finally{roomGate.Release();}
        }
        finally
        {
            if(!prepared){await roomGate.WaitAsync();try{if(rooms.TryGetValue(grant.RootId,out var room)&&room.PendingPreviewKey==key)room.PendingPreviewKey=null;}finally{roomGate.Release();}}
        }
    }
}
