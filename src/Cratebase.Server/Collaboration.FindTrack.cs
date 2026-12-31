using Microsoft.AspNetCore.Http;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private async Task FindTrackByHash(HttpContext context,CollabGrant grant,Cratebase.Core.Models.PlaylistNode[] scope,CancellationToken ct)
    {
        if(!grant.Rights.Stream)throw new UnauthorizedAccessException();var hash=context.Request.Query["hash"].ToString();
        if(hash.Length!=64||!hash.All(Uri.IsHexDigit))throw new ArgumentException("Ungültiger Dateifingerabdruck.");
        var saved=await ReadAsync(ct);var candidates=(await query.ContentTrackIdsAsync(hash,ct)).Concat(saved.FileHashes.Where(p=>p.Value.Equals(hash,StringComparison.OrdinalIgnoreCase)).Select(p=>p.Key)).Distinct();
        foreach(var id in candidates){try{var track=await SharedTrack(id,grant,scope,ct);await context.Response.WriteAsJsonAsync(SharedDto(track,saved),ct);return;}catch(KeyNotFoundException){}}
        throw new KeyNotFoundException("Keine passende Datei innerhalb dieser Freigabe.");
    }
}
public sealed partial class CollaborationClient
{
    internal async Task<CollabTrack?> FindTrackAsync(CollabConnection peer,string hash,CancellationToken ct)
    {using var response=await Send(peer,"find-track?hash="+Uri.EscapeDataString(hash),ct,allowMissing:true);return response.StatusCode==System.Net.HttpStatusCode.NotFound?null:await Metadata<CollabTrack>(response,ct);}
}
