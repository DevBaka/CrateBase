using Cratebase.Core.Models;
namespace Cratebase.Core.Abstractions;

public sealed record RemotePlaybackState(long? TrackId,bool Playing,long PositionMs,long DurationMs,double Volume,IReadOnlyList<long> Queue,int Index);
public sealed record RemotePlaybackCommand(string Action,long? PositionMs=null,double? Volume=null,long? ExpectedTrackId=null);
public sealed record RemotePlaybackLoad(long[] Ids,int Index=0,long PositionMs=0,bool Playing=true);
public sealed record RoomAudioContinuation(string Path,double AtPositionMs,double PositionMs=0);
public interface IRemotePlayback
{
    Task FollowRoomClockAsync(Track? track,string? playbackPath,double positionMs,DateTime serverUtc,string? sessionKey,bool playing,Func<RemotePlaybackCommand,CancellationToken,Task>? control,CancellationToken ct,RoomAudioContinuation? continuation=null)=>FollowRoomAsync(track,playbackPath,positionMs,playing,control,ct);
    Task FollowRoomAsync(Track? track,string? playbackPath,double positionMs,bool playing,Func<RemotePlaybackCommand,CancellationToken,Task>? control,CancellationToken ct)=>Task.CompletedTask;
    string? VisualStatus=>null;
    bool IsFollowingRoom=>false;
    AudioVisualFrame ReadVisuals()=>AudioVisualFrame.Silent;
    Task<RemotePlaybackState> ReadAsync(CancellationToken ct);
    Task LoadAsync(IReadOnlyList<Track> queue,int index,long positionMs,bool playing,CancellationToken ct);
    Task CommandAsync(RemotePlaybackCommand command,CancellationToken ct);
}
