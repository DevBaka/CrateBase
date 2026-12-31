using System.Collections.Concurrent;
using Cratebase.Core.Abstractions;
namespace Cratebase.Server;

public sealed class CollabSyncWorker(Collaboration store,ITrackRepository tracks,ILibraryRootRepository roots,IPlaylistRepository playlists,Action? changed=null):IAsyncDisposable
{
    private readonly CancellationTokenSource stop=new();private Task? loop,sourcesLoop,profileLoop;
    public ConcurrentDictionary<Guid,string> Status {get;}=new();
    public void Start(){loop??=Task.Run(Run);sourcesLoop??=Task.Run(RefreshSources);profileLoop??=Task.Run(SyncProfile);}
    private async Task SyncProfile()
    {
        while(!stop.IsCancellationRequested)
        {
            try{var before=await store.ReadAsync(stop.Token);if(before.OwnProfiles.Count>0){using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);deadline.CancelAfter(TimeSpan.FromSeconds(25));var cursor=before.OwnProfiles.Values.Sum(p=>p.Cursor);await store.SynchronizeOwnProfileAsync(deadline.Token);if((await store.ReadAsync(stop.Token)).OwnProfiles.Values.Sum(p=>p.Cursor)!=cursor)changed?.Invoke();}}
            catch(OperationCanceledException) when(stop.IsCancellationRequested){break;}
            catch(Exception){}
            try{await Task.Delay(5000,stop.Token);}catch(OperationCanceledException){break;}
        }
    }
    private async Task RefreshSources()
    {
        using var client=new CollaborationClient(store,tracks,roots,playlists);
        while(!stop.IsCancellationRequested)
        {
            try{
                var peers=(await store.ReadAsync(stop.Token)).Connections.Where(p=>p.Cached?.Rights.ListenTogether==true).ToArray();
                await Parallel.ForEachAsync(peers,new ParallelOptions{MaxDegreeOfParallelism=3,CancellationToken=stop.Token},async(peer,ct)=>{
                    using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(12));
                    try{var root=await store.LocalSessionRootAsync(peer,timeout.Token);await client.UpdateConnectionPresenceAsync(peer,store.DesktopRoomRoot==root,timeout.Token);await client.RefreshSessionSourcesAsync(peer,timeout.Token);store.SessionSourceErrors.TryRemove(peer.Id,out _);}
                    catch(Exception ex) when(ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException){store.SessionSourceErrors[peer.Id]="Zusätzliche Quellen nicht erreichbar: "+ex.Message;}
                });
            }catch(OperationCanceledException) when(stop.IsCancellationRequested){break;}catch(Exception){}
            try{await Task.Delay(5000,stop.Token);}catch(OperationCanceledException){break;}
        }
    }
    private async Task Run()
    {
        using var client=new CollaborationClient(store,tracks,roots,playlists);
        while(!stop.IsCancellationRequested)
        {
            try
            {
                await store.NormalizeSharedAsync(stop.Token);
                await store.ReconcileTaggedCollectionAsync(stop.Token);
                var peers=(await store.ReadAsync(stop.Token)).Connections.ToArray();
                await Parallel.ForEachAsync(peers,new ParallelOptions{MaxDegreeOfParallelism=2,CancellationToken=stop.Token},async(peer,ct)=>
                {
                    try{await client.ReconcileAsync(peer,ct:ct);await client.SyncMirrorsAsync(peer,ct);await client.FlushReviewsAsync(peer,ct);await client.RefreshSharedReviewsAsync(peer,ct);Status[peer.Id]=(await store.ReadAsync(ct)).MirrorErrors.GetValueOrDefault(peer.Id)??"Synchronisiert · "+DateTime.Now.ToString("t");}
                    catch(OperationCanceledException) when(ct.IsCancellationRequested){}
                    catch(Exception ex){Status[peer.Id]="Offline/Prüfung nötig: "+ex.Message;}
                });
                await Task.Delay(TimeSpan.FromSeconds(30),stop.Token);
            }
            catch(OperationCanceledException) when(stop.IsCancellationRequested){break;}
            catch(Exception){try{await Task.Delay(10000,stop.Token);}catch(OperationCanceledException){break;}}
        }
    }
    public async ValueTask DisposeAsync(){stop.Cancel();if(loop!=null)await loop;if(sourcesLoop!=null)await sourcesLoop;if(profileLoop!=null)await profileLoop;stop.Dispose();}
}
