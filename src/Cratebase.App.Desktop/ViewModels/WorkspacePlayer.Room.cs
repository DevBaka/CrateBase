using Cratebase.Core.Models;
using Cratebase.Core.Abstractions;
namespace Cratebase.App.Desktop.ViewModels;
public sealed partial class WorkspacePlayer
{
    private Func<string,double?,Task>? roomControl;private string? roomPath;private bool roomInitialSeek;private double lastRoomPosition;private long lastRoomPoll,lastRoomCorrection;private bool lastRoomPlaying;
    public bool FollowingRoom=>roomControl!=null;
    public void FollowRoom(Track? track,string? path,double positionMs,bool playing,Func<string,double?,Task>? control)
    {
        if(control==null){if(roomControl!=null){_waveformRequest?.Cancel();_audio.Stop();roomControl=null;roomPath=null;CurrentTrack=null;_queue=[];_queueIndex=-1;Title="Musik für die eigene Session auswählen";Artist="";Waveform=null;Position=0;Duration=0;OnPropertyChanged(nameof(CurrentTrack));OnPropertyChanged(nameof(CanNext));OnPropertyChanged(nameof(CanPrevious));PlaybackStatus=_audio.State;WaveformStatus="Hörraum verlassen";OnPropertyChanged(nameof(FollowingRoom));}return;}
        _continuation=null;roomControl=control;OnPropertyChanged(nameof(FollowingRoom));
        if(track==null||path==null){_waveformRequest?.Cancel();_audio.Stop();roomPath=null;Waveform=null;PlaybackStatus=_audio.State;return;}
        if(roomPath!=path||CurrentTrack?.Id!=track.Id)
        {
            var changedTrack=CurrentTrack?.Id!=track.Id||roomPath==null;
            _queue=[track];_queueIndex=0;CurrentTrack=track;Title=track.DisplayTitle;Artist=track.DisplayArtist;
            OnPropertyChanged(nameof(CurrentTrack));OnPropertyChanged(nameof(CanNext));OnPropertyChanged(nameof(CanPrevious));
            _audio.Load(path);_audio.Volume=0;_audio.Play();roomPath=path;roomInitialSeek=true;
            if(changedTrack){Waveform=null;_=LoadRoomWaveformAsync(track);}
        }
        var stamp=System.Diagnostics.Stopwatch.GetTimestamp();var elapsed=lastRoomPoll==0?0:System.Diagnostics.Stopwatch.GetElapsedTime(lastRoomPoll,stamp).TotalMilliseconds;
        var jumped=lastRoomPoll!=0&&Math.Abs(positionMs-(lastRoomPosition+(lastRoomPlaying?elapsed:0)))>2500;
        var drift=Math.Abs(_audio.Position.TotalMilliseconds-positionMs);
        if(_audio.Duration.TotalMilliseconds>0&&(roomInitialSeek||jumped&&drift>1000||drift>8000&&(lastRoomCorrection==0||System.Diagnostics.Stopwatch.GetElapsedTime(lastRoomCorrection,stamp).TotalSeconds>30))){_audio.Seek(TimeSpan.FromMilliseconds(positionMs));roomInitialSeek=false;lastRoomCorrection=stamp;_audio.Volume=(float)(Volume/100);}
        lastRoomPoll=stamp;lastRoomPosition=positionMs;lastRoomPlaying=playing;
        if(!roomInitialSeek){if(playing&&_audio.State!=PlaybackState.Playing)_audio.Play();else if(!playing&&_audio.State==PlaybackState.Playing)_audio.Pause();}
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
    private async Task RunRoomAction(string action,double? position){try{if(roomControl!=null)await roomControl(action,position);}catch(Exception ex){ReportError?.Invoke("Hörraum: "+ex.Message);}}
}
