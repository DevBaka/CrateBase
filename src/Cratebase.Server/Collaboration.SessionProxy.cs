using System.Text.Json;
using Microsoft.AspNetCore.Http;
namespace Cratebase.Server;
public sealed record SessionQueueRequest(Guid SourceId,long TrackId,string Action,long Revision,Guid Operation,long? Node=null,string? Search=null,string? Options=null,int StartOffset=-1,Guid? ClientId=null,string? ActorName=null,string? PlaybackMode=null,string? MixStyle=null);
public sealed partial class Collaboration
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(Guid Source,long Remote),long> sessionAliases=new();
    internal async Task HandleSessionProxyAsync(HttpContext context,CollabGrant grant,Guid sourceId,string endpoint,ServerSettings settings,Action changed)
    {
        if(!grant.Rights.Stream||!grant.Rights.ListenTogether)throw new UnauthorizedAccessException();
        var ct=context.RequestAborted;var source=FindSessionSource(grant.RootId,sourceId)??throw new KeyNotFoundException("Session-Quelle nicht mehr verfügbar.");
        var peer=await SessionSourcePeerAsync(grant.RootId,sourceId,ct);using var client=new CollaborationClient(this,tracks,roots,playlists);
        if(endpoint=="catalog"&&HttpMethods.IsGet(context.Request.Method))
        {var catalog=await client.CatalogAsync(peer,ct);await context.Response.WriteAsJsonAsync(catalog with{Name=source.Participant+" · "+source.Name,ViewerId=grant.Id,Rights=catalog.Rights with{EditPlaylists=false,ListenTogether=false,ApplyLibraryTags=false,QueueLinks=false}},ct);return;}
        if(endpoint=="reviews")
        {
            if(!long.TryParse(context.Request.Query["track"],out var remote))throw new ArgumentException("Track fehlt.");
            await client.TrackAsync(peer,remote,ct);
            if(HttpMethods.IsGet(context.Request.Method))
            {var current=await ReadAsync(ct);var local=sessionAliases.GetValueOrDefault((sourceId,remote));await context.Response.WriteAsJsonAsync(current.SharedReviews.Where(r=>local>0&&r.RootId==grant.RootId&&r.TrackId==local).Select(r=>r with{TrackId=remote}).ToArray(),ct);return;}
            if(!HttpMethods.IsPost(context.Request.Method)){context.Response.StatusCode=405;return;}
            var localId=await PrepareSessionRoomTrackAsync(grant.RootId,sourceId,remote,ct);
            context.Request.QueryString=QueryString.Create(context.Request.Query.Where(q=>q.Key!="track").SelectMany(q=>q.Value.Select(v=>new KeyValuePair<string,string?>(q.Key,v))).Append(new("track",localId.ToString(System.Globalization.CultureInfo.InvariantCulture))));
            await HandleReviewsAsync(context,grant,await AccessScopeAsync(grant,ct),changed);changed();return;
        }
        if(endpoint=="review-snapshot"&&HttpMethods.IsGet(context.Request.Method))
        {var current=await ReadAsync(ct);var aliases=sessionAliases.Where(p=>p.Key.Source==sourceId).ToDictionary(p=>p.Value,p=>p.Key.Remote);var all=current.SharedReviews.Where(r=>r.RootId==grant.RootId&&aliases.ContainsKey(r.TrackId)).Select(r=>r with{TrackId=aliases[r.TrackId]}).ToArray();var offset=int.TryParse(context.Request.Query["offset"],out var n)?Math.Max(0,n):0;await context.Response.WriteAsJsonAsync(new CollabReviewPage(all.Skip(offset).Take(200).ToArray(),all.Length),ct);return;}
        if(endpoint=="feed"&&HttpMethods.IsGet(context.Request.Method))
        {var current=await ReadAsync(ct);var aliases=sessionAliases.Where(p=>p.Key.Source==sourceId).GroupBy(p=>p.Value).ToDictionary(p=>p.Key,p=>p.First().Key.Remote);await context.Response.WriteAsJsonAsync(current.Activities.Where(a=>a.RootId==grant.RootId&&aliases.ContainsKey(a.TrackId)).OrderByDescending(a=>a.AtUtc).Take(200).Select(a=>a with{TrackId=aliases[a.TrackId]}).ToArray(),ct);return;}
        var allowed=endpoint is "metadata" or "tracks" or "snapshot" or "track-tools" or "find-track"||new[]{"track/","hash/","file/","stream/"}.Any(p=>endpoint.StartsWith(p,StringComparison.Ordinal)&&long.TryParse(endpoint[p.Length..],out _));
        if(!allowed||!HttpMethods.IsGet(context.Request.Method)){context.Response.StatusCode=403;return;}
        var query=QueryString.Create(context.Request.Query.Where(q=>q.Key!="source").SelectMany(q=>q.Value.Select(v=>new KeyValuePair<string,string?>(q.Key,v))));
        using var response=await client.ForwardSessionAsync(peer,endpoint+query,HttpMethod.Get,null,context.Request.Headers.Range.ToString(),ct);
        context.Response.StatusCode=(int)response.StatusCode;
        foreach(var header in response.Headers.Concat(response.Content.Headers))if(header.Key.Equals("Content-Type",StringComparison.OrdinalIgnoreCase)||header.Key.Equals("Content-Length",StringComparison.OrdinalIgnoreCase)||header.Key.Equals("Content-Range",StringComparison.OrdinalIgnoreCase)||header.Key.Equals("Accept-Ranges",StringComparison.OrdinalIgnoreCase)||header.Key.Equals("X-Cratebase-Sha256",StringComparison.OrdinalIgnoreCase))context.Response.Headers[header.Key]=header.Value.ToArray();
        await response.Content.CopyToAsync(context.Response.Body,ct);
    }
    private async Task HandleSessionQueueAsync(HttpContext context,CollabGrant grant,StreamCache cache,ServerSettings settings)
    {
        if(!HttpMethods.IsPost(context.Request.Method)||!grant.Rights.Stream||!grant.Rights.ListenTogether)throw new UnauthorizedAccessException();
        var ct=context.RequestAborted;var input=await context.Request.ReadFromJsonAsync<SessionQueueRequest>(ct)??throw new ArgumentException("Track fehlt.");
        if(input.Action is not("play" or "enqueue")||input.Operation==Guid.Empty)throw new ArgumentException("Ungültige Raumaktion.");
        if(input.PlaybackMode!=null&&input.PlaybackMode is not("off" or "order" or "shuffle" or "dj"))throw new ArgumentException("Ungültiger Wiedergabemodus.");
        if(input.MixStyle!=null&&input.MixStyle is not("off" or "short" or "smooth" or "genre"))throw new ArgumentException("Ungültiger Automix-Stil.");
        var id=await PrepareSessionRoomTrackAsync(grant.RootId,input.SourceId,input.TrackId,ct);
        var descriptor=FindSessionSource(grant.RootId,input.SourceId)!;
        var origin=new RoomSource(grant.Id,input.Node??0,input.Search??"",input.TrackId,input.Options){SessionSourceId=input.SourceId,Offset=input.StartOffset<0?-1:input.StartOffset+1,Label=descriptor.Participant+" · "+descriptor.Name};
        var result=await LocalRoom(grant,new(input.Action,input.Revision,input.Operation,id,ClientId:input.ClientId,ActorName:input.ActorName,PlaybackMode:input.PlaybackMode,MixStyle:input.MixStyle),cache,settings,ct,input.Action=="play"?origin:null);await context.Response.WriteAsJsonAsync(result,ct);
    }
}
