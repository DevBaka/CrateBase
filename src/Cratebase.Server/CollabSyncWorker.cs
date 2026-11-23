using System.Collections.Concurrent;
using Cratebase.Core.Abstractions;
namespace Cratebase.Server;

public sealed class CollabSyncWorker(Collaboration store,ITrackRepository tracks,ILibraryRootRepository roots,IPlaylistRepository playlists):IAsyncDisposable
{
    private readonly CancellationTokenSource stop=new();private Task? loop;
    public ConcurrentDictionary<Guid,string> Status {get;}=new();
    public void Start(){loop??=Task.Run(Run);}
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
    public async ValueTask DisposeAsync(){stop.Cancel();if(loop!=null)await loop;stop.Dispose();}
}
