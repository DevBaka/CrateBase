using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    internal async Task PlayHomeAssistantRemoteAsync(CollabConnection peer,long track,long node,string? search,int offset,StreamCache cache,ServerSettings settings,CancellationToken ct)
    {
        if(peer.SessionSourceId is {} forwarded)
        {
            using var client=new CollaborationClient(this,tracks,roots,playlists);
            var authority=peer with{SessionSourceId=null};
            for(var retry=0;;retry++)
            {
                var remote=await client.RoomAsync(authority,ct);
                try{await client.SessionQueueAsync(authority,new(forwarded,track,"play",remote.Revision,Guid.NewGuid(),node,search,StartOffset:offset,ActorName:ParticipantName),ct);return;}
                catch(SharedEditConflictException) when(retry<2){}
            }
        }
        var current=await NativeRoomAsync(cache,settings,null,ct,DesktopRoomRoot);
        var root=current.RootId??(await EnsureTaggedCollectionAsync(create:true,ct:ct))!.RootId;
        var grant=await NativeGrant(ct,root);
        var local=await PrepareSessionRoomTrackAsync(root,peer.Id,track,ct);
        var descriptor=FindSessionSource(root,peer.Id)??throw new KeyNotFoundException("Session-Freigabe beendet.");
        var origin=new RoomSource(grant.Id,node,search??"",track,null){SessionSourceId=peer.Id,Offset=offset+1,Label=descriptor.Participant+" · "+descriptor.Name};
        for(var attempt=0;;attempt++)
        {
            current=await LocalRoom(grant,null,cache,settings,ct);
            try{await LocalRoom(grant,new("play",current.Revision,Guid.NewGuid(),local,PlaybackMode:current.PlaybackMode=="off"?"order":current.PlaybackMode,MixStyle:current.MixStyle),cache,settings,ct,origin);return;}
            catch(SharedEditConflictException) when(attempt<2){}
        }
    }
}
