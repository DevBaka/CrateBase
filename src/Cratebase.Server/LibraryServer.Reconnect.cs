namespace Cratebase.Server;
public sealed partial class LibraryServer
{
    public async Task RestoreDesktopSessionAsync(bool? legacyShared=null,long? legacyRoot=null,CancellationToken ct=default)
    {
        await EnsureNativeClientAsync(ct);var store=Collaboration!;var saved=await store.ReadAsync(ct);
        var enabled=saved.DesktopShared??legacyShared;
        if(enabled==false)return;
        var joined=saved.Collections.LastOrDefault(c=>c.Shared&&saved.GroupOwners.TryGetValue(c.Id,out var owner)&&owner!=saved.HostId&&saved.Mirrors.Any(m=>m.CollectionId==c.Id&&saved.ReciprocalInvitations.ContainsKey(m.PeerId)))?.RootId;
        var root=saved.PreferredDesktopRoom??joined??legacyRoot;
        if(root==null||!saved.Collections.Any(c=>c.RootId==root&&c.Shared))return;
        // Keep the intended room even while the owner is offline. The existing
        // audio/source workers reconnect without creating another room or invite.
        await SetListeningModeAsync(true,store.HostPublicPresence,ct,root);
    }
}
