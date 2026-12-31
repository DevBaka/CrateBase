using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http;

namespace Cratebase.Server;

public sealed partial class Collaboration
{
    private readonly ConcurrentDictionary<(Guid Peer,long Remote),long> peerPresentationTracks=new();
    private readonly ConcurrentDictionary<(Guid Peer,string Key),LiveTransition> peerTransitionWaves=new();
    private readonly SemaphoreSlim peerTransitionLoadGate=new(1,1);
    private long nextPeerPresentationId;
    private long PeerPresentationId(CollabConnection peer,long remote,long local=0)
    {
        if(local>0){peerPresentationTracks[(peer.Id,remote)]=local;return local;}
        if(peerAudioTracks.TryGetValue((peer.Id,remote),out local)){peerPresentationTracks[(peer.Id,remote)]=local;return local;}
        return peerPresentationTracks.GetOrAdd((peer.Id,remote),_=>Interlocked.Decrement(ref nextPeerPresentationId));
    }
    private long PeerSourceId(CollabConnection peer,long presented)
    {
        var entry=peerPresentationTracks.FirstOrDefault(p=>p.Key.Peer==peer.Id&&p.Value==presented);
        if(entry.Key.Remote>0)return entry.Key.Remote;
        entry=peerAudioTracks.FirstOrDefault(p=>p.Key.Peer==peer.Id&&p.Value==presented);
        if(entry.Key.Remote>0)return entry.Key.Remote;
        throw new ArgumentException("Die entfernte Trackzuordnung hat sich geändert. Übergang neu laden.");
    }
    private async Task<LiveTransition> ReadPeerTransitionAsync(CollabConnection peer,CancellationToken ct)
    {
        using var client=new CollaborationClient(this,tracks,roots,playlists);
        var summary=await client.ReadTransitionAsync(peer,true,ct);
        if(summary.Plan is not {} plan)return summary;
        if(!peerTransitionWaves.TryGetValue((peer.Id,plan.Key),out var full))
        {
            await peerTransitionLoadGate.WaitAsync(ct);
            try
            {
                if(!peerTransitionWaves.TryGetValue((peer.Id,plan.Key),out full))
                {
                    full=await client.ReadTransitionAsync(peer,false,ct);
                    if(full.Plan is {} complete)
                    {
                        if(peerTransitionWaves.Count>=8)foreach(var old in peerTransitionWaves.Keys.Take(4))peerTransitionWaves.TryRemove(old,out _);
                        peerTransitionWaves[(peer.Id,complete.Key)]=full;
                    }
                }
            }
            finally{peerTransitionLoadGate.Release();}
        }
        if(full.Plan?.Key==plan.Key)full=full with{Plan=plan,Status=summary.Status,Settings=summary.Settings??full.Settings,AwaitingApproval=summary.AwaitingApproval};
        return full with{Plan=full.Plan is {} source?source with{TrackId=PeerPresentationId(peer,source.TrackId),NextTrackId=PeerPresentationId(peer,source.NextTrackId)}:null};
    }
    private async Task<bool> ProxyTransitionRouteAsync(HttpContext context,CollabGrant grant,CancellationToken ct)
    {
        var peer=await SharedRoomOwnerAsync(grant.RootId,ct);if(peer==null)return false;
        using var client=new CollaborationClient(this,tracks,roots,playlists);
        var endpoint=(context.Request.Path.Value??"").Replace("/api/collab/v1/","",StringComparison.Ordinal);
        if(endpoint is not("automix" or "automix-wave")&&!endpoint.StartsWith("room-mix/",StringComparison.Ordinal)&&!endpoint.StartsWith("mix-preview/",StringComparison.Ordinal))return false;
        if(endpoint=="automix")
        {
            var transition=await ReadPeerTransitionAsync(peer,ct);
            if(context.Request.Query["desktop"]=="1"){await context.Response.WriteAsJsonAsync(transition,ct);return true;}
            var room=await client.RoomAsync(peer,ct);
            var active=room.Mix is {} mix?mix with{TrackId=PeerPresentationId(peer,mix.TrackId),NextTrackId=PeerPresentationId(peer,mix.NextTrackId)}:null;
            await context.Response.WriteAsJsonAsync(new{style=room.MixStyle,status=transition.Status,active,plan=transition.Plan,waveA=transition.WaveA,waveB=transition.WaveB,durationA=transition.DurationA,durationB=transition.DurationB,djSettings=transition.Settings,awaitingApproval=transition.AwaitingApproval},ct);return true;
        }
        var query=QueryString.Create(context.Request.Query.Where(q=>q.Key!="source").SelectMany(q=>q.Value.Select(v=>new KeyValuePair<string,string?>(q.Key,v))));
        using var response=await client.ForwardSessionAsync(peer,endpoint+query,HttpMethod.Get,null,context.Request.Headers.Range.ToString(),ct);
        context.Response.StatusCode=(int)response.StatusCode;
        foreach(var header in response.Headers.Concat(response.Content.Headers))if(header.Key is "Content-Type" or "Content-Length" or "Content-Range" or "Accept-Ranges")context.Response.Headers[header.Key]=header.Value.ToArray();
        await response.Content.CopyToAsync(context.Response.Body,ct);return true;
    }
}
public sealed partial class CollaborationClient
{
    private sealed record TransitionWire(RoomMixInfo? Plan,float[][]? WaveA,float[][]? WaveB,long? DurationA,long? DurationB,string? Status,LiveDjSettings? Settings=null,bool AwaitingApproval=false,Cratebase.Core.Models.WaveformData? DetailA=null,Cratebase.Core.Models.WaveformData? DetailB=null,LiveDjSettings? DjSettings=null);
    public async Task<LiveTransition> ReadTransitionAsync(CollabConnection peer,bool summary=false,CancellationToken ct=default)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(summary?10:60));
        using var response=await Send(peer,summary?"automix?summary=1":"automix?desktop=1",deadline.Token);
        var wire=await Metadata<TransitionWire>(response,deadline.Token);
        static bool Valid(float[][]? columns)=>columns==null||columns.Length<=300000&&columns.All(c=>c is {Length:3}&&c.All(float.IsFinite));
        if(!Valid(wire.WaveA)||!Valid(wire.WaveB)||wire.DurationA<0||wire.DurationB<0||wire.Plan is {} p&&(p.TrackId==0||p.NextTrackId==0||p.Key.Length is 0 or >128))throw new IOException("Ungültige entfernte Übergangsdaten.");
        return new(wire.Plan,wire.WaveA??[],wire.WaveB??[],wire.DurationA??0,wire.DurationB??0,wire.Status??"Übergang wird vorbereitet.",wire.Settings??wire.DjSettings,wire.AwaitingApproval,wire.DetailA,wire.DetailB);
    }
}
