using System.Text.Json;
using Microsoft.AspNetCore.Http;
namespace Cratebase.Server;
public sealed record ListeningRoomChoice(long RootId,string Name,bool Playing){public override string ToString()=>Name+(Playing?" · spielt":" · bereit");}
public sealed partial class Collaboration
{
    public long? DesktopRoomRoot=>HostRoomRoot;
    public async Task<ListeningRoomChoice[]> ListeningRoomsAsync(CancellationToken ct=default)
    {
        var data=await ReadAsync(ct);await roomGate.WaitAsync(ct);try{return data.Collections.Where(c=>c.Shared).Select(c=>new ListeningRoomChoice(c.RootId,c.Name,rooms.TryGetValue(c.RootId,out var room)&&room.Playing)).ToArray();}finally{roomGate.Release();}
    }
    public async Task<CollabPresence[]> DesktopParticipantsAsync(long root,CancellationToken ct=default)
    {
        var context=new DefaultHttpContext();context.RequestAborted=ct;context.Request.Method="GET";context.Response.Body=new MemoryStream();
        await HandlePresenceAsync(context,await NativeGrant(ct,root));context.Response.Body.Position=0;
        return await JsonSerializer.DeserializeAsync<CollabPresence[]>(context.Response.Body,new JsonSerializerOptions(JsonSerializerDefaults.Web),ct)??[];
    }
    public async Task<JsonElement> DesktopLinkAsync(long root,string? url,bool cancel,StreamCache cache,ServerSettings settings,Action changed,CancellationToken ct=default)
    {
        var context=new DefaultHttpContext();context.RequestAborted=ct;context.Response.Body=new MemoryStream();context.Request.Method=url!=null||cancel?"POST":"GET";
        if(context.Request.Method=="POST"){context.Request.ContentType="application/json";context.Request.Body=new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(new{url,cancel}));}
        await HandleLinkAsync(context,await NativeGrant(ct,root),settings,cache,changed);context.Response.Body.Position=0;
        using var document=await JsonDocument.ParseAsync(context.Response.Body,cancellationToken:ct);return document.RootElement.Clone();
    }
}
