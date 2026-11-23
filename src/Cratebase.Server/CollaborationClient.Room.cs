namespace Cratebase.Server;
public sealed partial class CollaborationClient
{
    public async Task UpdatePresenceAsync(CollabConnection peer,bool listening,CancellationToken ct=default)
    {using var response=await Send(peer,"presence",ct,HttpMethod.Post,new CollabPresencePost((await store.ReadAsync(ct)).HostId,Environment.MachineName,listening,"desktop"));Check(response);}
    public async Task<CollabRoomState> RoomAsync(CollabConnection peer,CancellationToken ct=default)
    {
        try{await RefreshSessionSourcesAsync(peer,ct);}catch(Exception ex) when(ex is HttpRequestException or IOException or UnauthorizedAccessException){/* A failed extra source never stops room audio. */}
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var response=await Send(peer,"room",timeout.Token);return await Metadata<CollabRoomState>(response,timeout.Token);
    }
    public async Task<CollabRoomState> RoomCommandAsync(CollabConnection peer,CollabRoomCommand command,CancellationToken ct=default)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var response=await Send(peer,"room",timeout.Token,HttpMethod.Post,command,operation:command.Operation);return await Metadata<CollabRoomState>(response,timeout.Token);
    }
}
