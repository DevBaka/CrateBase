using Cratebase.Core.Abstractions;
using Cratebase.Core.Models;
namespace Cratebase.Core.Services;
public sealed class AutoShufflePool
{
    private readonly List<long> ids;private AutoShufflePool(List<long> values){ids=values;Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(ids));}
    public int Remaining=>ids.Count;
    public long? Take(){if(ids.Count==0)return null;var id=ids[^1];ids.RemoveAt(ids.Count-1);return id;}
    public static async Task<AutoShufflePool> BuildAsync(ILibraryQuery query,TrackQuery source,ShufflePreferences preferences,CancellationToken ct,IProgress<int>? progress=null)
    {
        preferences.Validate();var ids=new HashSet<long>();for(var offset=0;;offset+=1000){ct.ThrowIfCancellationRequested();var page=await query.QueryAsync(source with{Offset=offset,Limit=1000},ct);foreach(var track in page)if(preferences.Matches(track))ids.Add(track.Id);progress?.Report(offset+page.Count);if(page.Count<1000)break;}return new(ids.ToList());
    }
}
