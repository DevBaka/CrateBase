namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private sealed record PreparedSessionResume(RoomResume Saved,Guid? Source);
    private static void CancelSessionResume(Room room)
    {
        room.ResumeCancel?.Cancel();room.ResumeCancel?.Dispose();room.ResumeCancel=null;
        if(room.ResumeTask is {} task)_=task.ContinueWith(t=>{_ =t.Exception;},CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted|TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
        room.ResumeTask=null;
    }
    private async Task<PreparedSessionResume> PrepareSessionResume(long root,RoomResume saved,CancellationToken ct)
    {
        // Network and file preparation must not hold the shared audio room gate.
        foreach(var item in saved.SessionTracks??[])
        {
            if(saved.Index<0||!saved.Queue.Skip(saved.Index).Any(e=>e.TrackId==item.Track))continue;
            try
            {
                var session=await ResolveResumeSession(root,item.Source,ct);
                var id=await PrepareSessionRoomTrackAsync(root,session,item.RemoteTrack,ct);
                var latest=await ReadAsync(ct);
                if(item.Hash is {Length:64} expected&&!string.Equals(latest.FileHashes.GetValueOrDefault(id),expected,StringComparison.OrdinalIgnoreCase))throw new IOException("Gespeicherte Session-Datei wurde an der Quelle geändert.");
                saved=saved with{Queue=saved.Queue.Select(e=>e.TrackId==item.Track?e with{TrackId=id}:e).ToArray()};
            }
            catch(Exception) when(!ct.IsCancellationRequested&&item.Track!=saved.Queue[saved.Index].TrackId){/* An offline future source must not hold up the current song. */}
        }
        var source=saved.Source?.Session is {} reference?await ResolveResumeSession(root,reference,ct):(Guid?)null;
        return new(saved,source);
    }
    private sealed class SessionResumePendingException(Exception cause):IOException("Vorherige Musikquelle wird wieder verbunden; Wiedergabe setzt danach automatisch fort.",cause);
    private async Task<SessionResume?> DescribeResumeSession(long root,Guid id,CollabState? stateSnapshot=null)
    {
        var source=FindSessionSource(root,id);if(source==null)return null;
        if(sessionSources.TryGetValue(id,out var announced)&&announced.Peer.Cached is {} catalog)return new(source.HostId,catalog.RootId);
        var saved=stateSnapshot??await ReadAsync();var grant=saved.Grants.FirstOrDefault(g=>g.KeyHash==Hash(source.Invitation.Key));
        return grant==null?null:new(source.HostId,grant.RootId);
    }
    private async Task<Guid> ResolveResumeSession(long root,SessionResume reference,CancellationToken ct)
    {
        await RestoreSelectedSessionSourcesForRoot(root,ct);
        foreach(var source in SessionSources(root).Where(s=>s.HostId==reference.Host))
            if(await DescribeResumeSession(root,source.Id) is {} identity&&identity==reference)return source.Id;
        throw new IOException("Die vorherige freigegebene Musikquelle ist noch nicht wieder online.");
    }
}
