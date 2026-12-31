using Dapper;
namespace Cratebase.Data.Repositories;
public sealed partial class LibraryQuery {
 public async Task<IReadOnlyList<Cratebase.Core.Abstractions.PersonalTagChange>> PersonalTagChangesAsync(long after,int limit=100,CancellationToken ct=default){
  using var connection=factory.CreateConnection();return (await connection.QueryAsync<(long Sequence,long TrackId,string Field,long Value)>(new CommandDefinition("SELECT sequence,track_id TrackId,field,value FROM personal_tag_change WHERE sequence>@after ORDER BY sequence LIMIT @limit",new{after,limit=Math.Clamp(limit,1,1000)},cancellationToken:ct))).Select(r=>new Cratebase.Core.Abstractions.PersonalTagChange(r.Sequence,r.TrackId,r.Field,r.Value!=0)).ToArray();
 }
 public async Task<IReadOnlyList<long>> ContentTrackIdsAsync(string hash,CancellationToken ct=default){
  using var connection=factory.CreateConnection();return (await connection.QueryAsync<long>(new CommandDefinition("SELECT id FROM track WHERE content_sha256=@hash",new{hash=hash.ToUpperInvariant()},cancellationToken:ct))).ToArray();
 }
 public async Task<IReadOnlyDictionary<long,IReadOnlySet<string>>> PersonalFlagsAsync(IReadOnlyCollection<long> ids,CancellationToken ct=default){
  using var connection=factory.CreateConnection();var result=new Dictionary<long,HashSet<string>>();
  foreach(var chunk in ids.Distinct().Chunk(400)){
   var rows=await connection.QueryAsync<(long Id,string Field)>(new CommandDefinition("SELECT DISTINCT t.id, own.field FROM track t JOIN personal_track_tag own ON own.track_id=t.id OR (t.content_sha256 IS NOT NULL AND own.track_id IN(SELECT copy.id FROM track copy WHERE copy.content_sha256=t.content_sha256)) WHERE t.id IN @ids",new{ids=chunk},cancellationToken:ct));
   foreach(var row in rows){if(!result.TryGetValue(row.Id,out var fields))result[row.Id]=fields=[];fields.Add(row.Field);}
  }return result.ToDictionary(p=>p.Key,p=>(IReadOnlySet<string>)p.Value);
 }
}
