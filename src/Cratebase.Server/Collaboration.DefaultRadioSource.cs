using Cratebase.Core.Models;
using Cratebase.Core.Services;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
 private async Task EnsureDefaultRadioSource(Room room,Track current,CollabGrant target,ServerSettings settings,CancellationToken ct){
  if(room.Mode!="dj")return;
  var implicitCollection=room.Source==null||room.Source is {NativeSource:null,SessionSourceId:null,Label:"Hörraum-Collection"};
  if(!implicitCollection)return;
  if(!string.IsNullOrWhiteSpace(settings.DefaultDjFolder)&&Directory.Exists(settings.DefaultDjFolder)){
   var folder=Path.GetFullPath(settings.DefaultDjFolder);var source=new LibraryTarget(LibraryTargetKind.Directory,"Gesamter Musikordner · neue Titel bevorzugt",Path:folder);
   if((await query.TotalsAsync(new(source),ct)).Count>0){
    await NativeGrant(ct,target.RootId);var own=nativeLibraryGrant!;
    var origin=new RoomSource(own.Id,0,"",current.Id,null){NativeSource=source,Label=source.Name,Offset=0};
    if(room.HistorySessionId is {} session){var history=await new ListeningSessionStore(state,playlists,tracks).ReadAsync(session,ct);if(history!=null)origin.Played.UnionWith(history.Entries.Select(e=>e.TrackId));}
    room.Source?.ShuffleCancel?.Cancel();room.Source=origin;
    // Implicit collection suggestions are replaced with folder suggestions;
    // explicitly requested queue entries retain their place.
    for(var i=room.Queue.Count-1;i>room.Index;i--)if(room.Queue[i].Automatic)room.Queue.RemoveAt(i);
    room.MixCancel?.Cancel();room.MixJob=null;room.MixKey=null;room.MixActive=false;room.Revision++;
    return;
   }
  }
  room.Source??=new RoomSource(target.Id,target.RootId,"",current.Id,null){Label="Hörraum-Collection"};
 }
}
