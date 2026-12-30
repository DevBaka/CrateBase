namespace Cratebase.Server;
public sealed partial class CollaborationClient
{
    public async Task UpdatePresenceAsync(CollabConnection peer,bool listening,CancellationToken ct=default)
    {using var response=await Send(peer,"presence",ct,HttpMethod.Post,new CollabPresencePost((await store.ReadAsync(ct)).HostId,store.ParticipantName,listening,"desktop",Public:store.HostPublicPresence,Sequence:DateTime.UtcNow.Ticks));Check(response);}
    internal async Task UpdateConnectionPresenceAsync(CollabConnection peer,bool following,CancellationToken ct)
    {
        var own=await store.ReadAsync(ct);var visible=store.HostPublicPresence;
        using var response=await Send(peer,"presence",ct,HttpMethod.Post,new CollabPresencePost(own.HostId,store.ParticipantName,following&&store.DesktopAudioActive,"desktop",visible,following?"room":"own",visible?store.DesktopTitle:null,visible?store.DesktopArtist:null,DateTime.UtcNow.Ticks));Check(response);
    }
    public async Task<CollabRoomState> RoomAsync(CollabConnection peer,CancellationToken ct=default)
    {
        // Session offers are refreshed independently; never delay the playback clock.
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var response=await Send(peer,"room",timeout.Token);return await Metadata<CollabRoomState>(response,timeout.Token);
    }
    public async Task<CollabRoomState> RoomCommandAsync(CollabConnection peer,CollabRoomCommand command,CancellationToken ct=default)
    {
        if(command.ActorName==null)command=command with{ClientId=(await store.ReadAsync(ct)).HostId,ActorName=store.HostPublicPresence?store.ParticipantName:"Privater Hörer"};
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var response=await Send(peer,"room",timeout.Token,HttpMethod.Post,command,operation:command.Operation);return await Metadata<CollabRoomState>(response,timeout.Token);
    }
}
