namespace Cratebase.Server;

public sealed partial class CollaborationClient
{
    public async Task<OwnProfileReceipt> PairOwnProfileAsync(CollabConnection peer,string code,CancellationToken ct=default)
    {
        var state=await store.ReadAsync(ct);if(peer.Cached==null||state.OwnProfiles.Count>0&&!state.OwnProfiles.ContainsKey(peer.Cached.HostId))throw new InvalidOperationException("Dieses Gerät ist bereits mit einem anderen persönlichen Profil verbunden.");
        using var response=await Send(peer,"own-profile/pair",ct,HttpMethod.Post,new OwnProfilePair(code,state.HostId,store.ParticipantName,state.CustomTagNames));
        var receipt=await Metadata<OwnProfileReceipt>(response,ct);
        if(receipt.Host!=peer.Cached.HostId||receipt.Key.Length!=64||!receipt.Key.All(Uri.IsHexDigit)||!Collaboration.ValidOwnLabels(receipt.Labels))throw new IOException("Ungültige Gerätebestätigung.");
        // Existing local tags remain pending for the first merge. No HostId is cloned.
        await store.ChangeAsync(s=>{s.OwnProfiles[receipt.Host]=new(peer.Id,receipt.Key);foreach(var flag in s.OwnProfileFlags.Values)s.OwnProfilePending[flag.Key]=flag with{Revision=0};if(receipt.Labels!=null)s.CustomTagNames=new(receipt.Labels);},ct);
        return receipt;
    }
    internal async Task<OwnProfilePage> SyncOwnProfilePage(CollabConnection peer,OwnProfilePost post,CancellationToken ct)
    {using var response=await Send(peer,"own-profile/sync",ct,HttpMethod.Post,post);return await Metadata<OwnProfilePage>(response,ct);}
    internal async Task<Dictionary<string,string>> RenameOwnProfileTag(CollabConnection peer,string key,string name,CancellationToken ct)
    {using var response=await Send(peer,"own-profile/labels",ct,HttpMethod.Post,new Dictionary<string,string>{{key,name}});var labels=await Metadata<Dictionary<string,string>>(response,ct);if(!Collaboration.ValidOwnLabels(labels))throw new IOException("Ungültige Tagnamen.");return labels;}
    internal async Task DisconnectOwnProfile(CollabConnection peer,CancellationToken ct){using var response=await Send(peer,"own-profile/disconnect",ct,HttpMethod.Post,new{});}
    internal async Task<OwnProfileTrack> ResolveOwnProfileTrack(CollabConnection peer,OwnProfileTrack track,CancellationToken ct)
    {using var response=await Send(peer,"own-profile/resolve",ct,HttpMethod.Post,track);return await Metadata<OwnProfileTrack>(response,ct);}
}

public sealed partial class Collaboration
{
    public async Task DisconnectOwnProfileAsync(CancellationToken ct=default)
    {
        await ownProfileGate.WaitAsync(ct);
        try
        {
            var current=await ReadAsync(ct);using var client=new CollaborationClient(this,tracks,roots,playlists);
            foreach(var link in current.OwnProfiles.Values)
            {
                var peer=current.Connections.Single(p=>p.Id==link.Peer) with{Key=link.Key,SessionSourceId=null};
                try{await client.DisconnectOwnProfile(peer,ct);}catch(UnauthorizedAccessException){/* Already revoked at home. */}
            }
            await ChangeAsync(s=>{s.OwnProfiles.Clear();s.OwnProfilePending.Clear();s.OwnProfileRevision=Math.Max(s.OwnProfileRevision,s.OwnProfileFlags.Values.Select(f=>f.Revision).DefaultIfEmpty().Max());},ct);
        }
        finally{ownProfileGate.Release();}
    }
    public async Task SynchronizeOwnProfileAsync(CancellationToken ct=default)
    {
        await ownProfileGate.WaitAsync(ct);
        try
        {
            await CollectOwnChangesCore(ct);
            var current=await ReadAsync(ct);if(current.OwnProfiles.Count==0)return;
            foreach(var pair in current.OwnProfiles)
            {
                var link=pair.Value;var connection=current.Connections.FirstOrDefault(p=>p.Id==link.Peer)??throw new IOException("Eigener Profil-PC ist nicht verbunden.");
                using var client=new CollaborationClient(this,tracks,roots,playlists);
                var peer=connection with{Key=link.Key,SessionSourceId=null};var conflicts=link.Conflicts;
                try
                {
                    for(var round=0;round<20;round++)
                    {
                        current=await ReadAsync(ct);link=current.OwnProfiles[pair.Key];var outgoing=current.OwnProfilePending.Values.Take(100).ToArray();
                        var page=await client.SyncOwnProfilePage(peer,new(link.Cursor,outgoing),ct);
                        if(page.Flags.Length>300||page.Flags.Any(f=>!ValidOwnFlag(f))||page.Cursor<link.Cursor||!ValidOwnLabels(page.Labels))throw new IOException("Ungültige Profilantwort.");
                        conflicts+=page.Conflicts.Length;
                        // Apply before acknowledging the cursor. A crash midway
                        // through a page must cause a safe replay after restart.
                        foreach(var flag in page.Flags)
                        {
                            var pending=(await ReadAsync(ct)).OwnProfilePending.GetValueOrDefault(flag.Key);
                            if(pending==null||outgoing.Contains(pending)&&page.Accepted.Concat(page.Conflicts).Contains(flag.Key))await ApplyOwnFlag(flag,ct);
                        }
                        await ChangeAsync(s=>
                        {
                            foreach(var key in page.Accepted.Concat(page.Conflicts))
                                if(s.OwnProfilePending.TryGetValue(key,out var pending)&&outgoing.Any(f=>f==pending))s.OwnProfilePending.Remove(key);
                            foreach(var flag in page.Flags)
                                if(!s.OwnProfilePending.ContainsKey(flag.Key))s.OwnProfileFlags[flag.Key]=flag;
                            if(page.Labels!=null)s.CustomTagNames=new(page.Labels);
                            s.OwnProfiles[pair.Key]=link with{Cursor=page.Cursor,Conflicts=conflicts,Status=conflicts>0?$"{conflicts} Konflikt(e): Stand des Profil-PCs übernommen":"Eigene Tags synchronisiert · "+DateTime.Now.ToString("t")};
                        },ct);
                        if(!page.More&&(await ReadAsync(ct)).OwnProfilePending.Count==0)break;
                    }
                }
                catch(Exception ex) when(ex is IOException or HttpRequestException or UnauthorizedAccessException or OperationCanceledException)
                {
                    if(!ct.IsCancellationRequested)await ChangeAsync(s=>s.OwnProfiles[pair.Key]=link with{Status="Ausstehend / offline: "+ex.Message},ct);
                    throw;
                }
            }
        }
        finally{ownProfileGate.Release();}
    }
}
