using Cratebase.Core.Services;
using Cratebase.Core.Models;
using Microsoft.AspNetCore.Http;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private sealed record HistorySave(Guid SessionId);
    private async Task HandleListeningHistoryAsync(HttpContext context,CollabGrant grant,PlaylistNode[] scope,Action changed)
    {
        if(!grant.Rights.ListenTogether||!grant.Rights.Stream)throw new UnauthorizedAccessException();var ct=context.RequestAborted;var store=new ListeningSessionStore(state,playlists,tracks);
        if(HttpMethods.IsPost(context.Request.Method))
        {
            if(!grant.Rights.EditPlaylists)throw new UnauthorizedAccessException("Playlist-Bearbeitung ist nicht freigegeben.");var input=await context.Request.ReadFromJsonAsync<HistorySave>(ct)??throw new ArgumentException("Session fehlt.");var session=await store.ReadAsync(input.SessionId,ct);if(session==null||session.Session.RoomRoot!=grant.RootId)throw new KeyNotFoundException("Session nicht freigegeben.");
            var allowed=new List<long>();foreach(var id in session.Entries.Select(e=>e.TrackId).Distinct())try{await SharedTrack(id,grant,scope,ct);allowed.Add(id);}catch(KeyNotFoundException){}
            var playlist=await store.SavePlaylistAsync(input.SessionId,grant.RootId,allowed,ct);changed();await context.Response.WriteAsJsonAsync(new{playlistId=playlist,saved=allowed.Count,skipped=session.Entries.Select(e=>e.TrackId).Distinct().Count()-allowed.Count},ct);return;
        }
        if(Guid.TryParse(context.Request.Query["session"],out var selected)){var session=await store.ReadAsync(selected,ct);if(session==null||session.Session.RoomRoot!=grant.RootId)throw new KeyNotFoundException("Session nicht freigegeben.");await context.Response.WriteAsJsonAsync(session,ct);return;}
        await context.Response.WriteAsJsonAsync((await store.ListAsync(ct)).Where(s=>s.RoomRoot==grant.RootId).OrderByDescending(s=>s.StartedUtc),ct);
    }
}
