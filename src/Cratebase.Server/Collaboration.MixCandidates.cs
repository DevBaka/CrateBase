using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private async Task RetryUnsuitableMixAsync(Room room,Track current,CollabGrant grant,PlaylistNode[] scope,CancellationToken ct)
    {
        if(room.Mode=="off"||room.MixStyle=="off"||room.Source==null||room.Index<0||room.Index+1>=room.Queue.Count||room.MixActive||room.Markers!=null||room.MixJob==null||!room.MixJob.IsCompleted)return;
        // A failed automatic successor must not stall automix just because the
        // source is being played sequentially or shuffled. Explicit queued requests stay in place.
        if(room.Mode!="dj"&&(!room.DjSettings.RunsAutonomously||!room.Queue[room.Index+1].Automatic))return;
        var completed=room.MixJob.IsCompletedSuccessfully?room.MixJob.Result.Info:null;
        if(room.PendingPreviewKey!=null&&room.PendingPreviewKey==completed?.Key)return;
        if(completed!=null&&(!completed.RequiresReview||room.ApprovedMixKey==completed.Key))return;
        if(completed?.TrackId is {} id&&id!=current.Id)return;
        var entry=room.Queue[room.Index+1];if(entry.TrackId!=room.MixNext)return;
        if(room.RejectedMixTracks.Any(t=>t.Id==entry.TrackId))return;
        const int maximum=24;
        var unreadable=room.MixJob.Exception?.GetBaseException() is Cratebase.Analysis.AudioDecodeException;
        if(room.RejectedMixTracks.Count>=maximum||!unreadable&&current.DurationMs-room.Position(DateTime.UtcNow)<15000){room.MixSelectionNote="DJ-Automatik: Kandidaten oder Analysevorlauf ausgeschöpft; kein weiterer sicherer Mix bestätigt. Vorschlag vorhören/freigeben.";return;}
        var rejection=completed?.Warnings?.LastOrDefault()??room.MixJob.Exception?.GetBaseException().Message??"Audio-Prüfung nicht bestätigt";
        var rejected=await ListeningTrack(entry.TrackId,grant,scope,ct);room.RejectedMixTracks.Add(rejected);
        // A rejected proposal was not heard. It may suit a later track; do not
        // mark it permanently played merely because it was preselected here.
        if(!unreadable&&entry.Automatic&&!room.Queue.Take(room.Index+1).Any(e=>e.TrackId==rejected.Id))room.Source.Played.Remove(rejected.Id);
        await OrderDjQueueAsync(room,current,grant,scope,ct);
        Track? next=null;
        if(room.Queue[room.Index+1].Id!=entry.Id)next=await ListeningTrack(room.Queue[room.Index+1].TrackId,grant,scope,ct);
        else next=await ContinueRoomAsync(room,grant,ct,true);
        // A failed sync check is not a request to change musical style. Keep
        // the intended same-family successor for the audible fallback rather
        // than wandering into another genre after rejecting its DJ mix.
        if(next!=null&&entry.Automatic&&RadioSelectionPolicy.GenrePriority(current,rejected)==0&&RadioSelectionPolicy.GenrePriority(current,next)>0){
            if(!room.Queue.Take(room.Index+1).Any(e=>e.TrackId==next.Id))room.Source.Played.Remove(next.Id);
            var oldIndex=room.Queue.FindIndex(e=>e.Id==entry.Id);
            if(oldIndex>room.Index+1){room.Queue.RemoveAt(oldIndex);room.Queue.Insert(room.Index+1,entry);room.Revision++;}
            room.MixSelectionNote="DJ-Automatik: kein weiterer passender Kandidat desselben Genres; beabsichtigter Nachfolger bleibt für die pegelgeführte Überblendung erhalten.";return;
        }
        if(next==null){if(unreadable){room.Queue.RemoveAll(e=>e.Id==entry.Id);room.MixJob=null;room.MixKey=null;room.ContinuityEntry=null;room.Revision++;}room.MixSelectionNote="DJ-Automatik: kein weiterer passender Kandidat in der gewählten Quelle und den Filtern. Vorschlag muss geprüft werden.";return;}
        if(entry.Automatic||unreadable)room.Queue.RemoveAll(e=>e.Id==entry.Id);
        else if(room.Queue[room.Index+1].Id==entry.Id){room.Queue.RemoveAt(room.Index+1);room.Queue.Add(entry);}
        if(room.Index+1>=room.Queue.Count||room.Queue[room.Index+1].TrackId!=next.Id)
            room.Queue.Insert(room.Index+1,new(Guid.NewGuid(),next.Id,"DJ-Alternative",next.DisplayTitle,next.DisplayArtist,Automatic:true));
        room.MixSelectionNote=$"DJ-Automatik: „{rejected.DisplayTitle}“ für diesen Übergang verworfen; Alternative {room.RejectedMixTracks.Count}/{maximum}: {next.DisplayTitle} · Grund: {rejection}";
        room.Revision++;room.MixActive=false;room.MixKey=null;room.Markers=null;
    }
}
