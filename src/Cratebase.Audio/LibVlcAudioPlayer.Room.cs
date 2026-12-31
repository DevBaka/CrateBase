using LibVLCSharp.Shared;
using Cratebase.Analysis;
namespace Cratebase.Audio;
public sealed partial class LibVlcAudioPlayer
{
    private ContinuousRoomPcmStream? roomPcm;
    private double roomClockOffsetMs;private long nativeClockMs=-1,nativeClockAt;
    private long roomWaitingForAudio,roomObservedNativeMs=-1;
    public double? RoomPresentationPositionMs
    {
        get
        {
            if(roomPcm==null||_disposed)return null;var time=_mediaPlayer.Time;if(time<0)return null;
            var now=System.Diagnostics.Stopwatch.GetTimestamp();if(time!=nativeClockMs){nativeClockMs=time;nativeClockAt=now;}
            var elapsed=_mediaPlayer.State==VLCState.Playing?Math.Min(300,System.Diagnostics.Stopwatch.GetElapsedTime(nativeClockAt,now).TotalMilliseconds):0;
            return Math.Max(0,roomClockOffsetMs+time+elapsed);
        }
    }
    public bool EnableContinuousRoom{get;set;}=true;
    public string RoomFfmpegPath{get;set;}=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","tools","ffmpeg.exe");
    public bool ContinuousRoomAvailable=>EnableContinuousRoom&&!_enableVideo&&File.Exists(RoomFfmpegPath);
    public int RoomInputOpenCount{get;private set;}
    public void SetRoomContinuation(string? path,double endMs,double currentMs,double nextMs,DateTime serverUtc)=>roomPcm?.ScheduleNext(path,endMs,currentMs,nextMs,serverUtc);
    public void UpdateRoomSource(string path,double positionMs,DateTime serverUtc,bool playing,bool discontinuity=false)
    {
        if(!ContinuousRoomAvailable)throw new InvalidOperationException("Continuous room input is not configured");
        if(roomPcm?.Error is {} error){StopRoomInput();throw new IOException("Room audio decoder: "+error);}
        if(roomPcm!=null&&!discontinuity)
        {
            // Metadata can keep advancing while a failed rawaud input emits nothing.
            // Only a genuinely running native clock counts as a successful start.
            var nativeTime=_mediaPlayer.Time;
            if(!playing||_mediaPlayer.State==VLCState.Playing&&nativeTime>roomObservedNativeMs)roomWaitingForAudio=0;
            else if(roomWaitingForAudio==0)roomWaitingForAudio=System.Diagnostics.Stopwatch.GetTimestamp();
            else if(System.Diagnostics.Stopwatch.GetElapsedTime(roomWaitingForAudio).TotalSeconds>8)
            {StopRoomInput();throw new IOException("Shared audio input did not start delivering audio.");}
            roomObservedNativeMs=nativeTime;
        }
        if(roomPcm==null||discontinuity)
        {
            Interlocked.Increment(ref _loadGeneration);_pendingStartMs=null;
            StopRoomInput();_mediaPlayer.Stop();_currentMedia?.Dispose();_streamInput?.Dispose();
            _mediaPlayer.Volume=(int)(_volume*100);
            roomPcm=new(RoomFfmpegPath,path,positionMs,serverUtc,playing);
            roomObservedNativeMs=-1;
            roomWaitingForAudio=playing?System.Diagnostics.Stopwatch.GetTimestamp():0;
            nativeClockMs=-1;
            _streamInput=new StreamMediaInput(roomPcm);_currentMedia=new Media(_libVlc,_streamInput);
            foreach(var option in new[]{":no-video",":demux=rawaud",":rawaud-fourcc=fl32",":rawaud-samplerate=44100",":rawaud-channels=2",":file-caching=500",":live-caching=500"})_currentMedia.AddOption(option);
            _mediaPlayer.Media=_currentMedia;RoomInputOpenCount++;
        }
        else roomPcm.Update(path,positionMs,serverUtc,playing);
        roomClockOffsetMs=positionMs-roomPcm.ClockMillisecondsAt(serverUtc);
    }
    private void StopRoomInput(){roomPcm?.Dispose();roomPcm=null;roomWaitingForAudio=0;}
}
