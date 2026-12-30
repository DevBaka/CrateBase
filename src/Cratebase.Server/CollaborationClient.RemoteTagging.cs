using System.Text.Json;
using System.Text.Json.Serialization;
using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed record RemoteTagResult(Track Local,CollabPersonalTags Tags,bool ReviewPending);
public sealed partial class Collaboration
{
    internal readonly SemaphoreSlim RemoteTaggingGate=new(1,1);
}
public sealed partial class CollaborationClient
{
    public async Task<RemoteTagResult> SetRemoteFlagAsync(CollabConnection peer,CollabTrack source,string field,bool? desired=null,CancellationToken ct=default)
    {
        if(!TrackMetadata.Fields.Any(f=>f.Key==field&&f.Kind==MetadataKind.Boolean))throw new ArgumentException("Unbekannter Tag.");
        var host=peer.Cached?.HostId??throw new IOException("Quellkatalog fehlt.");
        await store.RemoteTaggingGate.WaitAsync(ct);try{
            var own=(await store.ReadAsync(ct)).PersonalTags.GetValueOrDefault(Collaboration.TrackIdentity(host,source.Id))??new();
            var node=JsonSerializer.SerializeToNode(own)!.AsObject();
            System.Reflection.PropertyInfo Property(string key)=>typeof(CollabPersonalTags).GetProperties().Single(p=>p.Name.Equals(key,StringComparison.OrdinalIgnoreCase));
            void Set(string key,bool value){var property=Property(key);node[property.GetCustomAttributes(typeof(JsonPropertyNameAttribute),false).Cast<JsonPropertyNameAttribute>().FirstOrDefault()?.Name??property.Name]=value;}
            var enabled=desired??!(Property(field).GetValue(own) is true);Set(field,enabled);
            var love=new[]{"sadlove","happylove"};var remix=new[]{"remixrap","remixmetal","remixpop","remixothers","remixschlager"};
            if(enabled&&(love.Contains(field)||remix.Contains(field))){Set(love.Contains(field)?"love":"remixbootleg",true);foreach(var other in (love.Contains(field)?love:remix).Where(v=>v!=field))Set(other,false);}
            if(field is "love" or "remixbootleg")foreach(var child in field=="love"?love:remix)Set(child,false);
            var tags=node.Deserialize<CollabPersonalTags>()!;
            await SavePersonalAsync(host,source,tags,ct,peer);
            var saved=await store.ReadAsync(ct);var id=saved.ImportedTracks.GetValueOrDefault(host+":"+source.Id);var local=id>0?await tracks.GetByIdAsync(id,ct):null;
            if(local==null)throw new IOException("Eigene Kopie konnte nicht übernommen werden. Markierung nicht abgeschlossen.");
            var pending=false;
            try{await PublishReviewAsync(peer,source.Id,tags,ct);}catch(Exception ex) when(ex is HttpRequestException or IOException or UnauthorizedAccessException){pending=true;await store.ChangeAsync(s=>s.PendingReviews[peer.Id.ToString("N")+":"+source.Id]=tags,ct);}
            return new(local,tags,pending);
        }finally{store.RemoteTaggingGate.Release();}
    }
}
