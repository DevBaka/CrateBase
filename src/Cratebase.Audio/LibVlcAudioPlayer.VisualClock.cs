namespace Cratebase.Audio;
public sealed partial class LibVlcAudioPlayer {
 private long visualClockNative=-1,visualClockStamp,visualClockGeneration=-1;private Cratebase.Core.Abstractions.PlaybackState visualClockState;
 public double VisualPositionMs {get{
  if(RoomPresentationPositionMs is {} room)return room;
  var value=Math.Max(0,_mediaPlayer.Time);var stamp=System.Diagnostics.Stopwatch.GetTimestamp();var generation=Interlocked.Read(ref _loadGeneration);var state=State;
  if(value!=visualClockNative||visualClockGeneration!=generation||visualClockState!=state){visualClockState=state;visualClockNative=value;visualClockStamp=stamp;visualClockGeneration=generation;}
  var elapsed=state==Cratebase.Core.Abstractions.PlaybackState.Playing?Math.Min(300,System.Diagnostics.Stopwatch.GetElapsedTime(visualClockStamp,stamp).TotalMilliseconds):0;
  return value+elapsed;
 }}
}
