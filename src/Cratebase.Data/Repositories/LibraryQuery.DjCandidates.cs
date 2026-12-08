using Cratebase.Core.Models;
using Dapper;
namespace Cratebase.Data.Repositories;
public sealed partial class LibraryQuery
{
    public async Task<IReadOnlyList<Track>> DjCandidatesAsync(TrackQuery request,double bpm,IReadOnlyCollection<long> excluded,int limit=2048,CancellationToken ct=default)
    {
        if(!double.IsFinite(bpm)||bpm is <40 or >300)throw new ArgumentException("Ungültiges DJ-Tempo.");
        request=await ResolveAsync(request,ct);var (filter,args)=Filter(request);args.Add("djTargetBpm",bpm);args.Add("djLimit",Math.Clamp(limit,1,4096));args.Add("djExcluded",System.Text.Json.JsonSerializer.Serialize(excluded));
        var columns=request.Source.Kind==LibraryTargetKind.PersonalCollection?PersonalProjection(TrackRepository.SelectColumns):TrackRepository.SelectColumns;
        using var connection=factory.CreateConnection();
        return (await connection.QueryAsync<Track>(new CommandDefinition($"SELECT {columns} {filter} AND t.bpm IS NOT NULL AND t.id NOT IN(SELECT CAST(value AS INTEGER) FROM json_each(@djExcluded)) ORDER BY ABS(t.bpm-@djTargetBpm),t.id LIMIT @djLimit",args,cancellationToken:ct))).ToArray();
    }
}
