using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private async Task<Track?> RecoverNativeSourceTrackAsync(CollabGrant from,RoomSource source,Track selected,TrackQuery querySource,CancellationToken ct)
    {
        // Only the authenticated owner's own native library can recover relocated
        // files globally. Remote folder grants never acquire additional scope.
        if(from.Id!=nativeLibraryGrant?.Id||source.NativeSource==null)return null;
        var result=await new MissingTrackVersionResolver(query,roots).FindAsync(selected,querySource,ct,true);
        if(result.Track!=null){
            var root=(await roots.GetAllAsync(ct)).FirstOrDefault(r=>r.Id==result.Track.LibraryRootId);
            if(root==null||!Cratebase.Analysis.AudioSourceFile.HasData(LibraryServer.ContainedPath(root.Path,result.Track.RelativePath)))return null;
            source.Played.Add(selected.Id);source.Played.Add(result.Track.Id);
        }
        return result.Track;
    }
}
