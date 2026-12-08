using Dapper;
namespace Cratebase.Data.Repositories;
public sealed partial class LibraryQuery {
 public async Task<IReadOnlyDictionary<long,IReadOnlySet<string>>> PersonalFlagsAsync(IReadOnlyCollection<long> ids,CancellationToken ct=default){
  using var connection=factory.CreateConnection();var result=new Dictionary<long,HashSet<string>>();
  foreach(var chunk in ids.Distinct().Chunk(400)){
   var rows=await connection.QueryAsync<(long Id,string Field)>(new CommandDefinition("SELECT DISTINCT t.id, own.field FROM track t JOIN personal_track_tag own ON own.track_id=t.id OR (t.content_sha256 IS NOT NULL AND own.track_id IN(SELECT copy.id FROM track copy WHERE copy.content_sha256=t.content_sha256)) WHERE t.id IN @ids",new{ids=chunk},cancellationToken:ct));
   foreach(var row in rows){if(!result.TryGetValue(row.Id,out var fields))result[row.Id]=fields=[];fields.Add(row.Field);}
  }return result.ToDictionary(p=>p.Key,p=>(IReadOnlySet<string>)p.Value);
 }
}
