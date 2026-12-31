using Cratebase.Core.Models;
using Cratebase.Core.Abstractions;
namespace Cratebase.App.Desktop.ViewModels;
public sealed partial class WorkspacePlayer
{
    private Func<string,double?,Task>? roomControl;private string? roomPath;private bool roomInitialSeek,roomPendingJump,roomManualJump;private double lastRoomPosition;private long lastRoomPoll,lastRoomCorrection,roomPositionedLoad;private bool lastRoomPlaying;
    public bool FollowingRoom=>roomControl!=null;
    private string? roomAudioSession;
    private bool roomNativeFallback;
    public bool UsingNativeRoomFallback=>roomNativeFallback;
    public double? LocalRoomPositionMs(long trackId)=>FollowingRoom&&CurrentTrack?.Id==trackId&&_audio is IContinuousRoomAudioPlayer clock?clock.RoomPresentationPositionMs:null;
    private void UpdateRoomClock()
    {
        if(!FollowingRoom||CurrentTrack==null||lastRoomPoll==0)return;
        var elapsed=lastRoomPlaying?System.Diagnostics.Stopwatch.GetElapsedTime(lastRoomPoll).TotalMilliseconds:0;
        Position=Math.Clamp((LocalRoomPositionMs(CurrentTrack.Id)??(lastRoomPosition+elapsed))/1000,0,Math.Max(0,Duration));
    }
    public void FollowRoom(Track? track,string? path,double positionMs,bool playing,Func<string,double?,Task>? control,DateTime? serverUtc=null,string? sessionKey=null,RoomAudioContinuation? continuation=null)
    {
        if(control==null){roomNativeFallback=false;if(roomControl!=null){_waveformRequest?.Cancel();_audio.Stop();roomControl=null;roomPath=null;CurrentTrack=null;_queue=[];_queueIndex=-1;Title="Musik für die eigene Session auswählen";Artist="";Waveform=null;Position=0;Duration=0;OnPropertyChanged(nameof(CurrentTrack));OnPropertyChanged(nameof(CanNext));OnPropertyChanged(nameof(CanPrevious));PlaybackStatus=_audio.State;WaveformStatus="Hörraum verlassen";OnPropertyChanged(nameof(FollowingRoom));}return;}
        _continuation=null;roomControl=control;OnPropertyChanged(nameof(FollowingRoom));
        if(track==null||path==null){_waveformRequest?.Cancel();_audio.Stop();roomPath=null;CurrentTrack=null;lastRoomPoll=0;Position=0;Duration=0;Waveform=null;PlaybackStatus=_audio.State;return;}
        if(!roomNativeFallback&&_audio is IContinuousRoomAudioPlayer {ContinuousRoomAvailable:true} continuous)
        {
            try
            {
            var changed=CurrentTrack?.Id!=track.Id||roomPath==null;
            if(changed){_queue=[track];_queueIndex=0;CurrentTrack=track;Title=track.DisplayTitle;Artist=track.DisplayArtist;OnPropertyChanged(nameof(CurrentTrack));OnPropertyChanged(nameof(CanNext));OnPropertyChanged(nameof(CanPrevious));Waveform=null;_=LoadRoomWaveformAsync(track);}
            continuous.UpdateRoomSource(path,positionMs,serverUtc??DateTime.UtcNow,playing,roomManualJump||sessionKey!=roomAudioSession);roomManualJump=false;roomAudioSession=sessionKey;roomPath=path;
            continuous.SetRoomContinuation(continuation?.Path,continuation?.AtPositionMs??0,positionMs,continuation?.PositionMs??0,serverUtc??DateTime.UtcNow);
            _audio.Volume=(float)(Volume/100*studioGain);
            if(playing&&_audio.State!=PlaybackState.Playing)_audio.Play();else if(!playing&&_audio.State==PlaybackState.Playing)_audio.Pause();
            lastRoomPoll=System.Diagnostics.Stopwatch.GetTimestamp();lastRoomPosition=positionMs;lastRoomPlaying=playing;
            PlaybackStatus=_audio.State;Duration=track.DurationMs/1000.0;UpdateRoomClock();return;
            }
            catch(Exception ex) when(ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Room metadata and the output clock are independent of decoded audio.
                // Keep following the same authoritative room, but stop reopening a broken
                // PCM pipeline on every poll. The ordinary decoder already supports this file.
                roomNativeFallback=true;roomPath=null;roomInitialSeek=false;roomAudioSession=null;
                _audio.Stop();
                ReportError?.Invoke("Gemeinsamer Audiostream nicht verfügbar; normale Wiedergabe übernimmt: "+ex.Message);
                OnPropertyChanged(nameof(UsingNativeRoomFallback));
            }
        }
        if(roomPath!=path||CurrentTrack?.Id!=track.Id)
        {
            var changedTrack=CurrentTrack?.Id!=track.Id||roomPath==null;
            _queue=[track];_queueIndex=0;CurrentTrack=track;Title=track.DisplayTitle;Artist=track.DisplayArtist;
            OnPropertyChanged(nameof(CurrentTrack));OnPropertyChanged(nameof(CanNext));OnPropertyChanged(nameof(CanPrevious));
            if(playing&&_audio is IPositionedAudioPlayer positioned)
            {
                positioned.LoadAt(path,TimeSpan.FromMilliseconds(Math.Max(0,positionMs)));_audio.Volume=(float)(Volume/100*studioGain);_audio.Play();roomInitialSeek=false;
                roomPositionedLoad=lastRoomCorrection=System.Diagnostics.Stopwatch.GetTimestamp();
            }
            else{_audio.Load(path);_audio.Volume=0;_audio.Play();roomInitialSeek=true;roomPositionedLoad=0;}
            roomPath=path;
            if(changedTrack){Waveform=null;_=LoadRoomWaveformAsync(track);}
        }
        var stamp=System.Diagnostics.Stopwatch.GetTimestamp();var elapsed=lastRoomPoll==0?0:System.Diagnostics.Stopwatch.GetElapsedTime(lastRoomPoll,stamp).TotalMilliseconds;
        var jumped=lastRoomPoll!=0&&Math.Abs(positionMs-(lastRoomPosition+(lastRoomPlaying?elapsed:0)))>2500;
        if(jumped)roomPendingJump=true;
        var drift=Math.Abs(_audio.Position.TotalMilliseconds-positionMs);
        if((roomPositionedLoad==0||System.Diagnostics.Stopwatch.GetElapsedTime(roomPositionedLoad,stamp).TotalSeconds>=1)&&_audio.Duration.TotalMilliseconds>0&&(roomInitialSeek||roomPendingJump&&drift>1000||drift>8000&&(lastRoomCorrection==0||System.Diagnostics.Stopwatch.GetElapsedTime(lastRoomCorrection,stamp).TotalSeconds>30))){_audio.Seek(TimeSpan.FromMilliseconds(positionMs));roomInitialSeek=false;roomPendingJump=false;lastRoomCorrection=stamp;_audio.Volume=(float)(Volume/100*studioGain);}
        if(drift<=1000)roomPendingJump=false;
        lastRoomPoll=stamp;lastRoomPosition=positionMs;lastRoomPlaying=playing;
        var warming=roomPositionedLoad!=0&&System.Diagnostics.Stopwatch.GetElapsedTime(roomPositionedLoad,stamp).TotalSeconds<1;
        if(!roomInitialSeek){if(playing&&!warming&&_audio.State!=PlaybackState.Playing)_audio.Play();else if(!playing&&_audio.State==PlaybackState.Playing)_audio.Pause();}
        PlaybackStatus=_audio.State;Position=positionMs/1000;Duration=track.DurationMs/1000.0;
    }
    private async Task LoadRoomWaveformAsync(Track track)
    {
        _waveformRequest?.Cancel();using var request=new CancellationTokenSource();_waveformRequest=request;
        try
        {
            var roots=await _roots.GetAllAsync(request.Token);request.Token.ThrowIfCancellationRequested();
            var root=roots.FirstOrDefault(r=>r.Id==track.LibraryRootId)??throw new DirectoryNotFoundException("Track-Ordner nicht erreichbar.");
            // The room may play a rendered transition; display the original track's timeline.
            await LoadTrackWaveformAsync(track,Path.Combine(root.Path,track.RelativePath),request.Token);
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(ReferenceEquals(_waveformRequest,request))WaveformStatus="Waveform nicht verfügbar: "+ex.Message;}
        finally{if(ReferenceEquals(_waveformRequest,request)){IsWaveformLoading=false;_waveformRequest=null;}}
    }
    private void RoomAction(string action,double? position=null){if(roomControl!=null)_=RunRoomAction(action,position);}
    private async Task RunRoomAction(string action,double? position){try{if(action is "seek" or "next" or "previous")roomManualJump=true;if(roomControl!=null)await roomControl(action,position);}catch(Exception ex){roomManualJump=false;ReportError?.Invoke("Hörraum: "+ex.Message);}}
}
