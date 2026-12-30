using System.Text.Json;
using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class LibraryServer
{
    public void EnableHeadlessHomeAssistant()=>DesktopIntegrationControl=HeadlessHomeAssistantControl;
    private async Task<object> HeadlessHomeAssistantControl(JsonElement input,CancellationToken ct)
    {
        var store=Collaboration??throw new InvalidOperationException("Collaboration nicht verfügbar.");
        var action=input.GetProperty("action").GetString();
        var fields=TrackMetadata.Fields.Where(f=>f.Kind==MetadataKind.Boolean).ToArray();
        if(action=="catalog")return new{tags=fields.Select(f=>new{key=f.Key,label=f.Label}),playlists=(await playlists.GetAllNodesAsync(ct)).Where(n=>n.NodeType==PlaylistNodeType.Playlist).Select(n=>new{id=n.Id,name=n.Name})};
        var root=store.DesktopRoomRoot??(await store.EnsureTaggedCollectionAsync(create:true,ct:ct))!.RootId;
        var room=await ReadListeningRoomAsync(root,ct:ct);
        if(action=="load")
        {
            var source=input.GetProperty("query").Deserialize<TrackQuery>(HaJson)??throw new ArgumentException("Quelle fehlt.");
            room=await store.NativePlayAsync(new(input.GetProperty("trackId").GetInt64(),source,room.PlaybackMode=="off"?"order":room.PlaybackMode),_cache,activeSettings!,ct);
        }
        else if(action is "tag" or "playlist")
        {
            if(room.Track==null||input.GetProperty("trackId").GetInt64()!=room.Track.Id)throw new ArgumentException("Song inzwischen gewechselt.");
            var track=room.Track.ToLocal();track.Id=room.Track.Id;
            if(action=="playlist")await playlists.AddTracksAsync(input.GetProperty("playlistId").GetInt64(),[track.Id],ct);
            else
            {
                var field=input.GetProperty("field").GetString()??"";var definition=fields.SingleOrDefault(f=>f.Key==field)??throw new ArgumentException("Unbekannter Tag.");
                var own=(await query.PersonalFlagsAsync([track.Id],ct)).GetValueOrDefault(track.Id);
                var enabled=own?.Contains(field)!=true;
                await query.SetFlagAsync([track.Id],field,enabled,ct);await query.RecordPersonalFlagAsync([track.Id],field,enabled,ct);await store.EnsureTaggedMembershipAsync(track.Id,field,enabled,ct);
                room=await ReadListeningRoomAsync(root,ct:ct);
            }
        }
        else if(action is "next" or "previous" or "toggle" or "play" or "pause" or "seek")
        {
            var position=action=="seek"?input.GetProperty("position").GetDouble()*1000:(double?)null;
            if(position is {} value&&(!double.IsFinite(value)||value<0))throw new ArgumentException("Ungültiger Suchsprung.");
            room=await ReadListeningRoomAsync(root,new(action=="play"?"resume":action,room.Revision,Guid.NewGuid(),PositionMs:position),ct);
        }
        else if(action!="state")throw new ArgumentException("Dieser Server hat keinen lokalen Audioausgang. Lautstärke am abspielenden PC oder Browser regeln.");
        var current=room.Track?.ToLocal();if(current!=null)current.Id=room.Track!.Id;
        var personal=current==null?null:(await query.PersonalFlagsAsync([current.Id],ct)).GetValueOrDefault(current.Id);
        return new{trackId=current?.Id,title=current?.DisplayTitle??"Noch kein Song",artist=current?.DisplayArtist??"",playing=room.Playing,positionMs=room.PositionMs,durationMs=current?.DurationMs??0,volume=100,volumeAvailable=false,shared=true,pending=false,
            tags=fields.Select(f=>{var active=current!=null&&typeof(Track).GetProperty(f.Binding)?.GetValue(current) is true;var own=personal?.Contains(f.Key)==true;return new{key=f.Key,label=f.Label,own,peer=active&&!own};})};
    }
}
