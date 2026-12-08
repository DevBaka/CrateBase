using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    internal sealed class RoomSource(Guid grant,long node,string search,long start,string? options)
    {
        public Guid? SessionSourceId;public LibraryTarget? NativeSource;public string Label="";public string? Options=options;public Guid Grant=grant;public long Node=node;public string Search=search;public long Start=start;
        public Task<Cratebase.Core.Services.AutoShufflePool>? ShuffleTask;public CancellationTokenSource? ShuffleCancel;public bool Exhausted;public int Offset=-1;public HashSet<long> Played=[start];
    }
    internal async Task<object> WebRoomSourceAsync(CollabGrant grant,long? node,string? search,long start,string? options,CancellationToken ct)
    {
        var scope=await AccessScopeAsync(grant,ct);var source=await Source(node??grant.RootId,scope,ct);
        if(search?.Length>256)throw new ArgumentException("Suchtext zu lang.");
        if(!await query.ContainsAsync(source,start,ct))throw new ArgumentException("Track nicht in der gewählten Quelle.");
        BrowserQuery(new TrackQuery(source),options);return new RoomSource(grant.Id,node??grant.RootId,search??"",start,options){Label=source.Name};
    }
    internal async Task<(long TrackId,object Source)> PrepareWebShuffleAsync(CollabGrant from,CollabGrant target,long? node,string? search,string? options,ShufflePreferences preferences,CancellationToken ct)
    {
        preferences.Validate();if(!from.Rights.Stream||!target.Rights.Stream||!target.Rights.ListenTogether)throw new UnauthorizedAccessException();
        if(search?.Length>256)throw new ArgumentException("Suchtext zu lang.");
        var source=await Source(node??from.RootId,await AccessScopeAsync(from,ct),ct);var request=BrowserQuery(new TrackQuery(source,search),options);
        var pool=await Cratebase.Core.Services.AutoShufflePool.BuildAsync(query,request,preferences,ct);var localRoots=(await roots.GetAllAsync(ct)).ToDictionary(r=>r.Id);
        while(pool.Take() is {} id){var track=await tracks.GetByIdAsync(id,ct);if(track==null||!localRoots.TryGetValue(track.LibraryRootId,out var root)||!Cratebase.Analysis.AudioSourceFile.HasData(LibraryServer.ContainedPath(root.Path,track.RelativePath)))continue;await PrepareWebRoomTrackAsync(from,target,id,ct);var origin=new RoomSource(from.Id,node??from.RootId,search??"",id,options){ShuffleTask=Task.FromResult(pool),Label=source.Name};return(id,origin);}
        throw new ArgumentException("Keine passenden erreichbaren Songs in dieser Quelle.");
    }
    private async Task StartRoomShufflePreparationAsync(Room room,CancellationToken ct)
    {
        if(room.Mode!="shuffle"||room.Source is not {} origin||origin.SessionSourceId.HasValue||origin.ShuffleTask is {IsCanceled:false,IsFaulted:false})return;
        var current=await ReadAsync(ct);var grant=RoomGrant(current,origin.Grant);if(grant==null)return;
        var source=origin.NativeSource??await Source(origin.Node,await AccessScopeAsync(grant,ct),ct);var request=BrowserQuery(new TrackQuery(source,origin.Search),origin.Options);var preferences=room.Preferences;
        origin.ShuffleCancel?.Dispose();origin.ShuffleCancel=new(TimeSpan.FromMinutes(3));var token=origin.ShuffleCancel.Token;
        origin.ShuffleTask=Task.Run(()=>Cratebase.Core.Services.AutoShufflePool.BuildAsync(query,request,preferences,token),token);
    }
    private async Task<Track?> ContinueRoomAsync(Room room,CollabGrant target,CancellationToken ct,bool compatibleOnly=false)
    {
        var previous=room.Index>=0&&room.Index<room.Queue.Count?await tracks.GetByIdAsync(room.Queue[room.Index].TrackId,ct):room.LastAudible;
        if(room.Mode=="off"||room.Source is not {} origin||origin.Exhausted)return null;
        if(origin.SessionSourceId.HasValue)return await ContinueSessionSourceAsync(room,target,origin,ct);
        var state=await ReadAsync(ct);var from=RoomGrant(state,origin.Grant);
        if(from==null)return null;
        var source=origin.NativeSource??await Source(origin.Node,await AccessScopeAsync(from,ct),ct);
        var request=BrowserQuery(new TrackQuery(source,origin.Search,Limit:200),origin.Options);
        var total=(await query.TotalsAsync(request,ct)).Count;if(total==0){origin.Exhausted=true;return null;}
        if(room.Mode=="dj"||compatibleOnly)
        {
            var compatible=await CompatibleSourceTrackAsync(room,target,origin,from,request,ct);
            if(compatible!=null)return compatible;
            if(compatibleOnly)return null;
        }
        if(room.Mode=="shuffle")
        {
            await StartRoomShufflePreparationAsync(room,ct);if(origin.ShuffleTask==null)return null;var pool=await origin.ShuffleTask.WaitAsync(ct);
            var localRoots=(await roots.GetAllAsync(ct)).ToDictionary(r=>r.Id);
            var recoveries=0;
            while(pool.Take() is {} id)
            {
                if(!origin.Played.Add(id))continue;var candidate=await tracks.GetByIdAsync(id,ct);if(candidate==null||PlaybackIdentity.Same(previous,candidate)||!room.Preferences.Matches(candidate)||!await query.ContainsAsync(source,id,ct))continue;
                if(!localRoots.TryGetValue(candidate.LibraryRootId,out var root)||!Cratebase.Analysis.AudioSourceFile.HasData(LibraryServer.ContainedPath(root.Path,candidate.RelativePath)))
                {if(recoveries++>=8)continue;candidate=await RecoverNativeSourceTrackAsync(from,origin,candidate,request,ct);if(candidate==null||PlaybackIdentity.Same(previous,candidate))continue;}
                await PrepareWebRoomTrackAsync(from,target,candidate.Id,ct);return candidate;
            }
            origin.Exhausted=true;return null;
        }
        // Resolve the start in the same paginated ordering used by the browser.
        if(origin.Offset<0){origin.Offset=total;for(var offset=0;offset<total;offset+=200){var page=(await query.QueryAsync(request with{Offset=offset},ct)).ToArray();var found=Array.FindIndex(page,t=>t.Id==origin.Start);if(found>=0){origin.Offset=offset+found+1;break;}}}
        var remaining=total;var randomStart=Random.Shared.Next(total);var recoveryAttempts=0;
        while(remaining-->0)
        {
            var offset=room.Mode=="shuffle"?(randomStart+total-remaining-1)%total:origin.Offset++;
            if(offset>=total){origin.Exhausted=true;return null;}
            var candidate=(await query.QueryAsync(request with{Offset=offset,Limit=1},ct)).FirstOrDefault();
            if(candidate==null||!origin.Played.Add(candidate.Id)||PlaybackIdentity.Same(previous,candidate)||!room.Preferences.Matches(candidate))continue;
            var root=(await roots.GetAllAsync(ct)).FirstOrDefault(r=>r.Id==candidate.LibraryRootId);
            if(root==null||!Cratebase.Analysis.AudioSourceFile.HasData(LibraryServer.ContainedPath(root.Path,candidate.RelativePath)))
            {if(recoveryAttempts++>=8)continue;candidate=await RecoverNativeSourceTrackAsync(from,origin,candidate,request,ct);if(candidate==null||PlaybackIdentity.Same(previous,candidate))continue;}
            await PrepareWebRoomTrackAsync(from,target,candidate.Id,ct);return candidate;
        }
        origin.Exhausted=true;return null;
    }
}
