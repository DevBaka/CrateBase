using Cratebase.Core.Models;

namespace Cratebase.Core.Abstractions;

public interface ILibraryQuery
{
    async Task<bool> MatchesAsync(TrackQuery request,long id,CancellationToken ct=default)
    {for(var offset=0;;offset+=1000){var page=await QueryAsync(request with{Offset=offset,Limit=1000},ct);if(page.Any(t=>t.Id==id))return true;if(page.Count<1000)return false;}}
    async Task<IReadOnlyCollection<long>> ContainedIdsAsync(LibraryTarget source,IReadOnlyCollection<long> ids,CancellationToken ct=default)
    {var found=new List<long>();foreach(var id in ids)if(await ContainsAsync(source,id,ct))found.Add(id);return found;}
    IAsyncEnumerable<SharedLibraryBatch> ReadSharedSnapshotAsync(LibraryTarget source,CancellationToken ct=default)=>throw new NotSupportedException();
    Task<bool> ContainsAsync(LibraryTarget source,long trackId,CancellationToken ct=default)=>throw new NotSupportedException();
    Task<IReadOnlyList<Track>> QueryAsync(TrackQuery query, CancellationToken ct = default);
    async Task<IReadOnlyList<Track>> DjCandidatesAsync(TrackQuery query,double bpm,IReadOnlyCollection<long> excluded,int limit=2048,CancellationToken ct=default)
        =>(await QueryAsync(query with{Limit=limit,Offset=0},ct)).Where(t=>!excluded.Contains(t.Id)).OrderBy(t=>Math.Abs((t.Bpm??0)-bpm)).Take(limit).ToArray();
    Task<TrackTotals> TotalsAsync(TrackQuery query, CancellationToken ct = default);
    Task SetClubReadyAsync(IReadOnlyCollection<long> ids, bool value, CancellationToken ct = default);
    Task<IReadOnlyDictionary<long,IReadOnlySet<string>>> PersonalFlagsAsync(IReadOnlyCollection<long> ids,CancellationToken ct=default)=>Task.FromResult<IReadOnlyDictionary<long,IReadOnlySet<string>>>(new Dictionary<long,IReadOnlySet<string>>());
    Task RecordPersonalFlagAsync(IReadOnlyCollection<long> ids,string field,bool value,CancellationToken ct=default)=>Task.CompletedTask;
    Task<IReadOnlyList<PersonalTagChange>> PersonalTagChangesAsync(long after,int limit=100,CancellationToken ct=default)=>Task.FromResult<IReadOnlyList<PersonalTagChange>>([]);
    Task<IReadOnlyList<long>> ContentTrackIdsAsync(string hash,CancellationToken ct=default)=>Task.FromResult<IReadOnlyList<long>>([]);
    Task SetFlagAsync(IReadOnlyCollection<long> ids,string field,bool value,CancellationToken ct=default);
}

public sealed record PersonalTagChange(long Sequence,long TrackId,string Field,bool Value);
public enum CopyCollision { Skip, KeepBoth }
public sealed record TransferProgress(int Completed, int Total, string Message);
public interface ITargetActions
{
    Task AddAsync(LibraryTarget target, IReadOnlyList<Track> tracks, CopyCollision collision, IProgress<TransferProgress>? progress, CancellationToken ct);
}

