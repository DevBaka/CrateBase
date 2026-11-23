using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Cratebase.Core.Models;
using Cratebase.Core.Abstractions;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private long? HostRoomRoot;
    internal async Task<(Track? Track,string? Path,CollabRoomState State)?> ReadHostRoom(StreamCache cache,ServerSettings settings,CancellationToken ct)
    {
        if(!settings.AllowHostRoomPlayback||HostRoomRoot is not {} root)return null;
        await RenewSessionSourcesAsync(root,ct);
        var state=await ReadAsync(ct);var grant=state.Grants.FirstOrDefault(g=>g.RootId==root&&g.ExpiresUtc>DateTime.UtcNow&&g.Rights.Stream&&g.Rights.ListenTogether);
        if(grant==null)grant=await NativeGrant(ct,root);
        var response=await LocalRoom(grant,null,cache,settings,ct);var track=response.Track==null?null:await tracks.GetByIdAsync(response.Track.Id,ct);
        string? path=null;if(track!=null){var rootsList=await roots.GetAllAsync(ct);path=LibraryServer.ContainedPath(rootsList.First(r=>r.Id==track.LibraryRootId).Path,track.RelativePath);}
        await roomGate.WaitAsync(ct);try{if(response.Mix!=null&&rooms.TryGetValue(root,out var room)&&room.MixJob?.IsCompletedSuccessfully==true)path=room.MixJob.Result.File;}finally{roomGate.Release();}
        return (track,path,response);
    }
    internal async Task ControlHostRoom(RemotePlaybackCommand input,StreamCache cache,ServerSettings settings,CancellationToken ct)
    {
        if(HostRoomRoot is not {} root)return;
        var grant=(await ReadAsync(ct)).Grants.FirstOrDefault(g=>g.RootId==root&&g.ExpiresUtc>DateTime.UtcNow&&g.Rights.Stream&&g.Rights.ListenTogether)??await NativeGrant(ct,root);
        var state=await LocalRoom(grant,null,cache,settings,ct);
        var action=input.Action=="toggle"?(state.Playing?"pause":"resume"):input.Action=="play"?"resume":input.Action;
        if(action=="leave"){HostRoomRoot=null;return;}
        await LocalRoom(grant,new(action,state.Revision,Guid.NewGuid(),PositionMs:input.PositionMs),cache,settings,ct);
    }
    internal async Task QueueHostSelection(IReadOnlyList<long> ids,bool play,StreamCache cache,ServerSettings settings,CancellationToken ct)
    {
        if(HostRoomRoot is not {} root)throw new ArgumentException("Zuerst im Web-Hörraum als Ausgabe Host · Desktop-App auswählen.");
        var state=await ReadAsync(ct);var grant=state.Grants.FirstOrDefault(g=>g.RootId==root&&g.ExpiresUtc>DateTime.UtcNow&&g.Rights.Stream&&g.Rights.ListenTogether)??await NativeGrant(ct,root);
        var scope=await AccessScopeAsync(grant,ct);
        foreach(var id in ids.Distinct())
        {
            try{await ListeningTrack(id,grant,scope,ct);}catch(KeyNotFoundException)
            {
                CollabGrant? origin=null;
                foreach(var candidate in state.Grants.Where(g=>g.ExpiresUtc>DateTime.UtcNow&&g.Rights.Stream).Concat(nativeLibraryGrant==null?[]:new[]{nativeLibraryGrant}))try{await SharedTrack(id,candidate,await AccessScopeAsync(candidate,ct),ct);origin=candidate;break;}catch(KeyNotFoundException){}
                if(origin==null)throw new ArgumentException("Track liegt in keiner freigegebenen Quelle. Musikordner oder Collection zuerst freigeben.");
                roomSources[(root,id)]=origin.Id;
            }
        }
        foreach(var id in ids.Distinct()){var room=await LocalRoom(grant,null,cache,settings,ct);await LocalRoom(grant,new(play?"play":"enqueue",room.Revision,Guid.NewGuid(),id),cache,settings,ct);play=false;}
    }
    private async Task<CollabRoomState> LocalRoom(CollabGrant grant,CollabRoomCommand? command,StreamCache cache,ServerSettings settings,CancellationToken ct,object? source=null)
    {
        var context=new DefaultHttpContext();context.RequestAborted=ct;context.Request.Method=command==null?"GET":"POST";
        context.Response.Body=new MemoryStream();
        if(source!=null)context.Items["room-source"]=source;
        if(command!=null){context.Request.ContentType="application/json";context.Request.Body=new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(command));}
        await HandleRoomAsync(context,grant,await AccessScopeAsync(grant,ct),cache,settings);if(context.Response.StatusCode==409)throw new SharedEditConflictException();if(context.Response.StatusCode>=400)throw new IOException("Hörraum-Aktion abgewiesen.");context.Response.Body.Position=0;
        return await JsonSerializer.DeserializeAsync<CollabRoomState>(context.Response.Body,new JsonSerializerOptions(JsonSerializerDefaults.Web),ct)??throw new IOException("Hörraum nicht verfügbar.");
    }
}
