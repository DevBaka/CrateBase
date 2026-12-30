using Microsoft.AspNetCore.Http;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private async Task HandlePairAsync(HttpContext context,CollabGrant grant)
    {
        if(!HttpMethods.IsPost(context.Request.Method)||grant.TransportKey==null||!grant.Rights.Download){context.Response.StatusCode=403;return;}
        var ct=context.RequestAborted;var request=await context.Request.ReadFromJsonAsync<CollabPairRequest>(ct)??throw new ArgumentException("Rückverbindung fehlt.");
        var collection=(await ReadAsync(ct)).Collections.FirstOrDefault(c=>c.Id==request.SharedId&&c.RootId==grant.RootId&&c.Shared)??throw new UnauthorizedAccessException();
        if(request.Invitation.SharedId!=collection.Id||!request.Invitation.Encrypted)throw new ArgumentException("Falsche gemeinsame Collection.");
        using var client=new CollaborationClient(this,tracks,roots,playlists);
        var peer=await client.ConnectAsync(request.Invitation.Name??grant.Label,request.Invitation,false,ct);
        await ChangeAsync(s=>{if(!s.Mirrors.Any(m=>m.CollectionId==collection.Id&&m.PeerId==peer.Id))s.Mirrors.Add(new(collection.Id,peer.Id));},ct);
        await client.ConnectLibraryAsync(peer,request.Invitation,ct);await context.Response.WriteAsJsonAsync(new{ok=true},ct);
    }
}
