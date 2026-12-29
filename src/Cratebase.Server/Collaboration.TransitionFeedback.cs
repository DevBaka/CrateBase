namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private static void ObserveTransition(long root,Room room,DateTime now,bool completed=false){
        if(room.Index<0||room.Index+1>=room.Queue.Count)return;
        var mix=room.MixActive&&room.MixJob?.IsCompletedSuccessfully==true?room.MixJob.Result:null;
        if(!completed&&(mix==null||!room.Playing||room.Position(now)<mix.Info.Markers.StartMs))return;
        var a=room.Queue[room.Index];var b=room.Queue[room.Index+1];
        room.LastTransition=new(a.Id,root,now,a.TrackId,b.TrackId,a.Title,a.Artist,b.Title,b.Artist,room.Source?.Label??"Warteschlange",room.Mode,room.Position(now),mix?.Info,mix?.File,room.MixError??room.MixSelectionNote,completed);
    }
    public async Task<ObservedTransition?> CaptureTransitionFeedbackAsync(long root,CancellationToken ct=default){
        ObservedTransition? captured;
        await roomGate.WaitAsync(ct);try{if(!rooms.TryGetValue(root,out var room))return null;ObserveTransition(root,room,DateTime.UtcNow);captured=room.LastTransition;}finally{roomGate.Release();}
        if(captured==null)return null;
        var a=string.IsNullOrWhiteSpace(captured.TitleA)?await tracks.GetByIdAsync(captured.TrackA,ct):null;var b=string.IsNullOrWhiteSpace(captured.TitleB)?await tracks.GetByIdAsync(captured.TrackB,ct):null;
        return captured with{TitleA=a?.DisplayTitle??captured.TitleA,ArtistA=a?.DisplayArtist??captured.ArtistA,TitleB=b?.DisplayTitle??captured.TitleB,ArtistB=b?.DisplayArtist??captured.ArtistB};
    }
}
