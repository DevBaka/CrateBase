using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string,int> roomDurations=new();
    private async Task<Track> RoomDuration(Track track,ServerSettings settings,CancellationToken ct)
    {
        // Imported DJ metadata is often rounded to whole seconds. The audio
        // handoff needs the actual file duration even when metadata is nonzero.
        var root=(await roots.GetAllAsync(ct)).FirstOrDefault(r=>r.Id==track.LibraryRootId);if(root==null)return track;
        var path=LibraryServer.ContainedPath(root.Path,track.RelativePath);var file=new FileInfo(path);if(!file.Exists)return track;
        if(track.Bpm is >300 or <=0&&new Cratebase.Tagging.TagLibTagReader().Read(path)?.Bpm is {} repairedBpm&&repairedBpm is >=40 and <=300){track.Bpm=repairedBpm;await tracks.UpdateBatchAsync([track],ct);}
        var key=$"{path}|{file.Length}|{file.LastWriteTimeUtc.Ticks}";
        if(roomDurations.TryGetValue(key,out var cached)){track.DurationMs=cached;return track;}
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct);budget.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            var seconds=await new Cratebase.Analysis.SetVideoFrames(settings.FfmpegPath).DurationAsync(path,budget.Token);
            if(double.IsFinite(seconds)&&seconds is >0 and <=86400)
            {track.DurationMs=(int)Math.Round(seconds*1000);if(roomDurations.Count>4096)roomDurations.Clear();roomDurations[key]=track.DurationMs;}
        }
        catch(IOException){}
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){}
        return track;
    }
}
