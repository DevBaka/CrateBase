using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Cratebase.Core.Models;

namespace Cratebase.Server;

public sealed partial class Collaboration
{
    private readonly ConcurrentDictionary<(Guid Peer,long Track),long> peerAudioTracks=new();
    private readonly ConcurrentDictionary<(Guid Peer,long Track),string> peerAudioVersions=new();
    private readonly ConcurrentDictionary<(long Root,string Key),string> peerMixFiles=new();
    private readonly SemaphoreSlim peerAudioGate=new(1,1);
    private readonly SemaphoreSlim peerMixGate=new(1,1);
    private readonly object peerWarmGate=new();
    private readonly Dictionary<(Guid Peer,long Track),(Task Task,DateTime Started)> peerWarmups=[];
    private void WarmPeerNext(CollabConnection peer,CollabTrack? next)
    {
        if(next==null||peerAudioTracks.ContainsKey((peer.Id,next.Id)))return;
        lock(peerWarmGate)
        {
            var identity=(peer.Id,next.Id);
            if(peerWarmups.TryGetValue(identity,out var existing)&&(!existing.Task.IsCompleted||DateTime.UtcNow-existing.Started<TimeSpan.FromSeconds(5)))return;
            foreach(var old in peerWarmups.Where(p=>p.Value.Task.IsCompleted).Select(p=>p.Key).ToArray())peerWarmups.Remove(old);
            if(peerWarmups.Count>=4)return;
            // Download while A/mix is playing, never from the audio callback or
            // the room status poll. PreparePeerAudio owns a bounded timeout/cache.
            peerWarmups[identity]=(Task.Run(async()=>
            {
                try{await PreparePeerAudioAsync(peer,next);}
                catch(Exception ex) when(ex is IOException or HttpRequestException or UnauthorizedAccessException or KeyNotFoundException or OperationCanceledException){/* Retry on a later room poll; current audio stays untouched. */}
            }),DateTime.UtcNow);
        }
    }

    // Streaming permission is sufficient. This is a private, replaceable playback cache,
    // not an original download, personal tag or collection import.
    public async Task<Track> PreparePeerAudioAsync(CollabConnection peer,CollabTrack remote,CancellationToken ct=default)
    {
        if(peer.Cached?.Rights.Stream!=true)throw new UnauthorizedAccessException("Diese Quelle erlaubt keine Wiedergabe.");
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromMinutes(3));ct=deadline.Token;
        using var client=new CollaborationClient(this,tracks,roots,playlists);
        // A room exposes its effective mix-end as duration. That presentation
        // change must not invalidate an already prefetched copy of the same file.
        var identity=$"{peer.Cached.HostId:N}|{peer.Cached.RootId}|{remote.Id}|{remote.ContentHash}|{remote.Bytes}";
        await peerAudioGate.WaitAsync(ct);
        try
        {
            // Validate the actual listening capability even on a cache hit. The ordinary
            // track-metadata route intentionally excludes songs temporarily offered to a
            // room; its stream route accepts those authorized room songs as well.
            using var response=await client.StreamAsync(peer,remote.Id,320,ct);
            if(peerAudioVersions.GetValueOrDefault((peer.Id,remote.Id))==identity&&peerAudioTracks.TryGetValue((peer.Id,remote.Id),out var known)&&await tracks.GetByIdAsync(known,ct) is {} saved)
            {
                var existingRoot=(await roots.GetAllAsync(ct)).FirstOrDefault(r=>r.Id==saved.LibraryRootId);
                if(existingRoot!=null&&File.Exists(LibraryServer.ContainedPath(existingRoot.Path,saved.RelativePath)))return saved;
            }
            var directory=Path.Combine(WebStateDirectory,"remote-playback");Directory.CreateDirectory(directory);
            var root=await roots.AddOrGetAsync(directory,"Remote-Wiedergabecache",ct);await roots.MarkSessionCacheAsync(root.Id,ct);
            var file=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))+".mp3";
            var path=LibraryServer.ContainedPath(directory,file);
            if(!File.Exists(path))await CopyPeerAudioAsync(response,path,ct);
            File.SetLastWriteTimeUtc(path,DateTime.UtcNow);
            TrimPeerCache(directory,path);
            var info=new FileInfo(path);var local=remote.ToLocal();
            foreach(var field in taggedFields)field.Property.SetValue(local,false);
            local.LibraryRootId=root.Id;local.RelativePath=file;local.Format="mp3";local.BitrateKbps=Math.Min(remote.BitrateKbps??320,320);local.FileSizeBytes=info.Length;local.FileModifiedAtUtc=info.LastWriteTimeUtc;
            local.Id=await tracks.UpsertAsync(local,ct);peerAudioTracks[(peer.Id,remote.Id)]=local.Id;peerAudioVersions[(peer.Id,remote.Id)]=identity;
            var origin=new OwnProfileTrack(peer.Cached.HostId,remote.Id,remote.ContentHash);var ownProfile=await ReadAsync(ct);
            if(ownProfile.OwnProfiles.TryGetValue(peer.Cached.HostId,out var profileLink))
            {
                var authority=ownProfile.Connections.Single(p=>p.Id==profileLink.Peer) with{Key=profileLink.Key,SessionSourceId=null};
                using var profileDeadline=CancellationTokenSource.CreateLinkedTokenSource(ct);profileDeadline.CancelAfter(TimeSpan.FromSeconds(2));
                try{var resolved=await client.ResolveOwnProfileTrack(authority,origin,profileDeadline.Token);if(resolved.Host!=Guid.Empty&&resolved.Track>0&&(resolved.Hash==null||resolved.Hash.Length==64&&resolved.Hash.All(Uri.IsHexDigit)))origin=resolved;}
                catch(OperationCanceledException) when(!ct.IsCancellationRequested){/* A slow profile must not delay the audio handoff. Background tag sync can resolve it later. */}
                catch(Exception ex) when(ex is HttpRequestException or UnauthorizedAccessException or IOException){/* Playback still works if only the profile access was revoked/offline. */}
            }
            await ChangeAsync(s=>{s.OwnProfileTracks[local.Id]=origin;s.OwnProfileAliases[TrackIdentity(peer.Cached.HostId,remote.Id)]=new(origin,remote.ContentHash);},ct);
            ownProfile=await ReadAsync(ct);var ownKey=origin.Key;
            foreach(var field in taggedFields)if(ownProfile.OwnProfileFlags.TryGetValue(ownKey+"|"+field.Key,out var flag))await ApplyOwnFlag(flag,ct);
            return local;
        }
        finally{peerAudioGate.Release();}
    }
    private static async Task CopyPeerAudioAsync(HttpResponseMessage response,string path,CancellationToken ct)
    {
        using(response)
        {
            response.EnsureSuccessStatusCode();
            if(response.Content.Headers.ContentType?.MediaType!="audio/mpeg")throw new IOException("Die Freigabe liefert keinen Audiostream.");
            var length=response.Content.Headers.ContentLength;
            if(length is null or <=0 or >536870912)throw new IOException("Ungültige Audio-Streamgröße.");
            var part=path+"."+Guid.NewGuid().ToString("N")+".part";
            try
            {
                await using(var input=await response.Content.ReadAsStreamAsync(ct))
                await using(var output=new FileStream(part,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
                {
                    var buffer=new byte[65536];long total=0;int count;
                    while((count=await input.ReadAsync(buffer,ct))>0){total+=count;if(total>length)throw new IOException("Audiostream ist größer als angekündigt.");await output.WriteAsync(buffer.AsMemory(0,count),ct);}
                    if(total!=length)throw new IOException("Audiostream wurde unvollständig übertragen.");
                }
                ct.ThrowIfCancellationRequested();File.Move(part,path,true);
            }
            finally{if(File.Exists(part))File.Delete(part);}
        }
    }
    private async Task<string> PreparePeerMixAsync(long root,CollabConnection peer,RoomMixInfo mix,CancellationToken ct,bool preview=false)
    {
        var cacheKey=mix.Key+(preview?"-preview":"");
        if(peerMixFiles.TryGetValue((root,cacheKey),out var saved)&&File.Exists(saved))return saved;
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromMinutes(3));ct=deadline.Token;
        await peerMixGate.WaitAsync(ct);
        try
        {
        if(peerMixFiles.TryGetValue((root,cacheKey),out saved)&&File.Exists(saved))return saved;
        var directory=Path.Combine(WebStateDirectory,"remote-playback");Directory.CreateDirectory(directory);
        var file=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(peer.Id+"|"+cacheKey)))+".mp3";
        var path=LibraryServer.ContainedPath(directory,file);
        using var client=new CollaborationClient(this,tracks,roots,playlists);
        if(!File.Exists(path))await CopyPeerAudioAsync(await client.RoomMixAsync(peer,mix.Key,ct,preview),path,ct);
        TrimPeerCache(directory,path);
        peerMixFiles[(root,cacheKey)]=path;return path;
        }
        finally{peerMixGate.Release();}
    }
    private static void TrimPeerCache(string directory,string keep)
    {
        var files=new DirectoryInfo(directory).EnumerateFiles("*.mp3").OrderBy(f=>f.LastWriteTimeUtc).ToArray();var bytes=files.Sum(f=>f.Length);
        foreach(var old in files.Where(f=>f.FullName!=keep)){if(bytes<=1024L*1024*1024)break;try{var size=old.Length;old.Delete();bytes-=size;}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    internal async Task<CollabConnection?> SharedRoomOwnerAsync(long root,CancellationToken ct)
    {
        var current=await ReadAsync(ct);var group=current.Collections.FirstOrDefault(c=>c.RootId==root&&c.Shared);
        if(group==null||!current.GroupOwners.TryGetValue(group.Id,out var owner)||owner==current.HostId)return null;
        return current.Connections.LastOrDefault(p=>p.SessionSourceId==null&&p.Cached?.HostId==owner&&p.Cached.Rights.Stream&&p.Cached.Rights.ListenTogether&&current.Mirrors.Any(m=>m.CollectionId==group.Id&&m.PeerId==p.Id))
            ??throw new InvalidOperationException("Der Zugang zum Besitzer dieses gemeinsamen Hörraums ist nicht verbunden. Die bestehende PC-Verbindung aktualisieren und dem Hörraum erneut beitreten.");
    }
    private async Task RegisterPeerPlaybackScopeAsync(Track track,CollabGrant target,CancellationToken ct)
    {
        var root=(await roots.GetAllAsync(ct)).Single(r=>r.Id==track.LibraryRootId);
        var directory=Path.GetDirectoryName(LibraryServer.ContainedPath(root.Path,track.RelativePath))!;
        var origin=sessionTrackGrants.GetOrAdd(track.Id,_=>new(Guid.NewGuid(),"Remote-Wiedergabe",SourceId("peer-audio:"+directory),"",new(true),DateTime.MaxValue,Source:new(LibraryTargetKind.Directory,"Remote-Wiedergabe",Path:directory)));
        // This is a read-side alias of the owner's already authorized current track,
        // not an attempt to enqueue a local file in somebody else's room.
        foreach(var old in pendingRoomSources.Where(p=>p.Key.Room==target.RootId&&p.Value<DateTime.UtcNow)){pendingRoomSources.TryRemove(old.Key,out _);roomSources.TryRemove(old.Key,out _);}
        pendingRoomSources[(target.RootId,track.Id)]=DateTime.UtcNow.AddMinutes(5);
        roomSources[(target.RootId,track.Id)]=origin.Id;
    }
}
public sealed partial class CollaborationClient
{
    public Task<HttpResponseMessage> RoomMixAsync(CollabConnection peer,string key,CancellationToken ct=default,bool preview=false)
    {
        if(key.Length>128||key.Length==0||!key.All(c=>char.IsAsciiLetterOrDigit(c)||c=='-'))throw new ArgumentException("Ungültige Mixkennung.");
        return Send(peer,(preview?"mix-preview/":"room-mix/")+key+"?bitrate=320",ct);
    }
}
public sealed partial class LibraryServer
{
    public async Task PlayRemoteSourceAsync(CollabConnection peer,long track,long node,string? search,int offset,CancellationToken ct=default)
    {
        await EnsureNativeClientAsync(ct);var store=Collaboration!;
        var root=store.DesktopRoomRoot;
        if(root is {} selected&&await store.SharedRoomOwnerAsync(selected,ct) is {} owner)
        {
            using var client=new CollaborationClient(store,tracks,roots,playlists);
            peer=await client.ResolveRoomSourceAsync(owner,peer,ct);
        }
        else peer=store.AvailableSessionPeers.FirstOrDefault(p=>p.Cached?.HostId==peer.Cached?.HostId&&p.Cached?.RootId==peer.Cached?.RootId)??peer;
        await store.PlayHomeAssistantRemoteAsync(peer,track,node,search,offset,_cache,activeSettings!,ct);
    }
}
