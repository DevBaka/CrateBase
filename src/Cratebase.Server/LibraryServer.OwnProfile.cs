namespace Cratebase.Server;
public sealed partial class LibraryServer
{
    public async Task<OwnProfileReceipt> PairOwnProfileAsync(Guid peer,string code,CancellationToken ct=default)
    {
        await EnsureNativeClientAsync(ct);var store=Collaboration!;var connection=(await store.ReadAsync(ct)).Connections.Single(p=>p.Id==peer);
        using var client=new CollaborationClient(store,tracks,roots,playlists);var result=await client.PairOwnProfileAsync(connection,code,ct);StartPeerSynchronization();return result;
    }
}
