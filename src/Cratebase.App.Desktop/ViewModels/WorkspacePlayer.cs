using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Threading;
using Cratebase.Core.Models;
using Cratebase.Core.Abstractions;

namespace Cratebase.App.Desktop.ViewModels;

public sealed partial class WorkspacePlayer : ObservableObject, IDisposable
{
    private readonly IAudioPlayer _audio;
    public double VisualPositionMs=>pendingResumePosition is {} savedPosition?savedPosition:_audio is IVisualAudioClock visual?visual.VisualPositionMs:Position*1000;
    private readonly ILibraryRootRepository _roots;
    private readonly IWaveformGenerator _generator;
    private readonly IWaveformCache _cache;
    private readonly ITrackWaveformSource _stripes;
    private readonly ITrackRepository? _tracks;
    public event Action<Track>? TrackStarted;
    public void StopAutoShuffle(){_continuation=null;OnPropertyChanged(nameof(CanNext));}
    private Func<CancellationToken,Task<Track?>>? _continuation;private readonly SemaphoreSlim _continuationGate=new(1,1);
    public async Task StartAutoShuffleAsync(Track first,Func<CancellationToken,Task<Track?>> continuation){await PlayAsync(first,[first]);_continuation=continuation;OnPropertyChanged(nameof(CanNext));}
    public bool ShuffleEnabled {get;set;}
    private readonly HashSet<long> _shufflePlayed=new();
    public void SetContinuation(Func<CancellationToken,Task<Track?>> continuation){_continuation=continuation;OnPropertyChanged(nameof(CanNext));}
    private IReadOnlyList<Track> _queue = [];
    private int _queueIndex=-1;
    public IReadOnlyList<Track> Queue=>_queue;
    public int QueueIndex=>_queueIndex;
    public void SeekToMilliseconds(long value)
    {
        if(FollowingRoom){RoomAction("seek",value);return;}
        var max=CurrentTrack?.DurationMs>0?CurrentTrack.DurationMs:Math.Max(0,Duration*1000);
        var position=Math.Clamp((double)value,0,max);_audio.Seek(TimeSpan.FromMilliseconds(position));Position=position/1000;
    }
    private CancellationTokenSource? _waveformRequest;
    public Track? CurrentTrack { get; private set; }
    public Task<WaveformData?> TryLoadTraktorWaveformAsync(Track track,CancellationToken ct=default)=>_stripes.TryLoadAsync(track,ct);
    [ObservableProperty] public partial PlaybackState PlaybackStatus { get; set; }
    public bool CanNext => _continuation!=null||FollowingRoom||_queueIndex>=0&&_queueIndex<_queue.Count-1;
    public bool CanPrevious => FollowingRoom||_queueIndex>0;
    public Action<string>? ReportError { get; set; }
    public event Action<Track>? AvailabilityChanged;
    [ObservableProperty] public partial string Title { get; set; } = "Track zum Vorhören doppelklicken";
    [ObservableProperty] public partial string Artist { get; set; } = "";
    [ObservableProperty,NotifyPropertyChangedFor(nameof(Time),nameof(Progress))] public partial double Position { get; set; }
    [ObservableProperty,NotifyPropertyChangedFor(nameof(Time),nameof(Progress))] public partial double Duration { get; set; }
    private readonly DispatcherTimer roomClock=new(){Interval=TimeSpan.FromMilliseconds(16)};
    [ObservableProperty] public partial double Volume { get; set; } = 80;
    [ObservableProperty] public partial WaveformData? Waveform { get; set; }
    [ObservableProperty] public partial bool IsWaveformLoading { get; set; }
    [ObservableProperty] public partial string WaveformStatus { get; set; } = "Waveform erscheint beim Laden eines Tracks";
    public string Time => $"{TimeSpan.FromSeconds(Math.Max(0,Position)):mm\\:ss} / {TimeSpan.FromSeconds(Math.Max(0,Duration)):mm\\:ss}";
    public double Progress => Duration > 0 ? Position / Duration : 0;
    public WorkspacePlayer(IAudioPlayer audio, ILibraryRootRepository roots, IWaveformGenerator generator,IWaveformCache cache,ITrackWaveformSource stripes,ITrackRepository? tracks=null)
    {
        _audio=audio; _roots=roots; _generator=generator; _cache=cache; _stripes=stripes;
        _tracks=tracks;
        audio.Volume=.8f;
        audio.PositionChanged += PositionChanged; audio.PlaybackEnded += PlaybackEnded;
        roomClock.Tick+=(_,_)=>UpdateRoomClock();roomClock.Start();
    }
    private void PositionChanged(object? sender,EventArgs e) => Dispatcher.UIThread.Post(() => { PlaybackStatus=_audio.State;if(FollowingRoom)return; Position=pendingResumePosition/1000d??_audio.Position.TotalSeconds; Duration=_audio.Duration.TotalSeconds>0?_audio.Duration.TotalSeconds:(CurrentTrack?.DurationMs??0)/1000d; });
    private void PlaybackEnded(object? sender,EventArgs e) => Dispatcher.UIThread.Post(() => {PlaybackStatus=_audio.State;if(!FollowingRoom)NextCommand.Execute(null);});
    private double studioGain=1;
    public void SetStudioGain(double gain){studioGain=Math.Clamp(gain,0,1);_audio.Volume=(float)(Volume/100*studioGain);}
    partial void OnVolumeChanged(double value) => _audio.Volume=(float)(value/100*studioGain);
    public async Task PlayAsync(Track track,IReadOnlyList<Track> queue)
    {
        roomNativeFallback=false;
        if(roomControl!=null){await roomControl("leave",null);roomControl=null;roomPath=null;}
        _continuation=null;_shufflePlayed.Clear();
        var snapshot=queue.ToArray();var index=Array.FindIndex(snapshot,t=>t.Id==track.Id);
        if(index<0) {snapshot=[track,..snapshot];index=0;}
        await PlayQueueAsync(snapshot,index,1);
    }
    private async Task SetAvailabilityAsync(Track track,bool reachable,CancellationToken ct)
    {
        if(reachable&&track.MissingSinceUtc==null)return;
        var missing=reachable?(DateTime?)null:track.MissingSinceUtc??DateTime.UtcNow;
        try {if(_tracks!=null)await _tracks.SetFileAvailabilityAsync(track.Id,reachable,ct);}
        catch(OperationCanceledException){throw;}
        catch(Exception ex){ReportError?.Invoke("Dateistatus konnte nicht gespeichert werden: "+ex.Message);}
        track.MissingSinceUtc=missing;
        AvailabilityChanged?.Invoke(track);
    }
    private long? pendingResumePosition;
    public Task RestorePlaybackAsync(Track track,IReadOnlyList<Track> queue,long position,bool playing)=>PlayQueueAsync(queue.ToArray(),queue.ToList().FindIndex(t=>t.Id==track.Id),1,autoPlay:playing,resumeMs:position,reportStart:false);
    private async Task PlayQueueAsync(Track[] queue,int start,int direction,Track? previous=null,bool autoPlay=true,long resumeMs=0,bool reportStart=true)
    {
        _waveformRequest?.Cancel();
        using var request=new CancellationTokenSource(); _waveformRequest=request;
        try
        {
            var roots=await _roots.GetAllAsync(request.Token);
            request.Token.ThrowIfCancellationRequested();
            _queue=queue;
            Track? track=null;string? path=null;
            for(var index=start;index>=0&&index<queue.Length;index+=direction)
            {
                request.Token.ThrowIfCancellationRequested();
                var candidate=queue[index];_queueIndex=index;if(PlaybackIdentity.Same(previous,candidate))continue;
                OnPropertyChanged(nameof(CanNext));OnPropertyChanged(nameof(CanPrevious));
                try
                {
                    var root=roots.FirstOrDefault(r=>r.Id==candidate.LibraryRootId);
                    if(root==null)throw new DirectoryNotFoundException("Bibliotheksordner ist nicht erreichbar.");
                    var candidatePath=Path.Combine(root.Path,candidate.RelativePath);
                    // Probe actual read access as well as existence; do not alter the source file.
                    await Task.Run(()=> {using var stream=new FileStream(candidatePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);},request.Token).WaitAsync(request.Token);
                    request.Token.ThrowIfCancellationRequested();
                    var positioned=_audio as IPositionedAudioPlayer;if(resumeMs>0&&positioned!=null)positioned.LoadAt(candidatePath,TimeSpan.FromMilliseconds(resumeMs));else _audio.Load(candidatePath);pendingResumePosition=null;if(autoPlay){_audio.Play();if(resumeMs>0&&positioned==null)_audio.Seek(TimeSpan.FromMilliseconds(resumeMs));}else pendingResumePosition=resumeMs;Position=resumeMs/1000d;
                    await SetAvailabilityAsync(candidate,true,request.Token);
                    request.Token.ThrowIfCancellationRequested();
                    track=candidate;path=candidatePath;break;
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
                {
                    await SetAvailabilityAsync(candidate,false,request.Token);
                    ReportError?.Invoke($"Datei nicht erreichbar · übersprungen: {candidate.DisplayTitle}");
                }
            }
            if(track==null)
            {
                PlaybackStatus=_audio.State;
                ReportError?.Invoke("Keine weiteren erreichbaren Dateien in dieser Wiedergabeliste. Nicht erreichbare Tracks wurden markiert.");
                return;
            }
            request.Token.ThrowIfCancellationRequested();
            _shufflePlayed.Add(track.Id);CurrentTrack=track; Title=track.DisplayTitle; Artist=track.DisplayArtist; Waveform=null;if(reportStart)TrackStarted?.Invoke(track);
            PlaybackStatus=_audio.State;
            OnPropertyChanged(nameof(CurrentTrack)); OnPropertyChanged(nameof(CanNext)); OnPropertyChanged(nameof(CanPrevious));
            await LoadTrackWaveformAsync(track,path!,request.Token);
        }
        catch(OperationCanceledException) { }
        catch(Exception ex)
        {
            if(ReferenceEquals(_waveformRequest,request)) { WaveformStatus="Waveform nicht verfügbar: "+ex.Message; ReportError?.Invoke(ex.Message); }
        }
        finally { if(ReferenceEquals(_waveformRequest,request)) { IsWaveformLoading=false; _waveformRequest=null; } }
    }

    private async Task LoadTrackWaveformAsync(Track track,string path,CancellationToken ct)
    {
            IsWaveformLoading=true; WaveformStatus="Traktor-STRIPE wird gesucht …";
            WaveformData? waveform=null;
            try { waveform=await _stripes.TryLoadAsync(track,ct); }
            catch(IOException) { } catch(UnauthorizedAccessException) { } catch(System.Xml.XmlException) { }
            ct.ThrowIfCancellationRequested();
            var info=new FileInfo(path!);
            var fingerprint=new Track { Id=track.Id,LibraryRootId=track.LibraryRootId,RelativePath=track.RelativePath,FileSizeBytes=info.Length,FileModifiedAtUtc=info.LastWriteTimeUtc };
            if(waveform?.HasData!=true)
            {
                waveform=await _cache.TryLoadAsync(fingerprint,ct);
                if(waveform?.HasData==true) WaveformStatus="RGB-Waveform · Cratebase-Cache";
                else
                {
                    WaveformStatus="RGB-Waveform wird generiert …";
                    waveform=await _generator.GenerateAsync(path!,ct);
                    ct.ThrowIfCancellationRequested();
                    if(waveform?.HasData==true)
                    {
                        Waveform=waveform; WaveformStatus="RGB-Waveform · Cratebase";
                        try { await _cache.SaveAsync(fingerprint,waveform,ct); }
                        catch(IOException ex) { ReportError?.Invoke("Waveform sichtbar, Cache konnte nicht gespeichert werden: "+ex.Message); }
                        catch(UnauthorizedAccessException ex) { ReportError?.Invoke("Waveform sichtbar, Cache konnte nicht gespeichert werden: "+ex.Message); }
                    }
                }
            }
            else WaveformStatus="Traktor-STRIPE · schreibgeschützt geladen";
            ct.ThrowIfCancellationRequested();
            Waveform=waveform;
            if(waveform?.HasData!=true) WaveformStatus="Keine Waveform verfügbar";
    }
    [RelayCommand] private void Toggle() { if(_audio.State==PlaybackState.Playing) Pause(); else Play(); }
    [RelayCommand] private void Play() { if(FollowingRoom){RoomAction("resume");return;} if(CurrentTrack!=null){_audio.Play();if(pendingResumePosition is {} position){_audio.Seek(TimeSpan.FromMilliseconds(position));pendingResumePosition=null;}} PlaybackStatus=_audio.State; }
    [RelayCommand] private void Pause() { if(FollowingRoom){RoomAction("pause");return;} _audio.Pause(); PlaybackStatus=_audio.State; }
    [RelayCommand] private void Stop() { if(FollowingRoom)RoomAction("pause"); _waveformRequest?.Cancel();_audio.Stop(); PlaybackStatus=_audio.State; }
    [RelayCommand(AllowConcurrentExecutions=true)] private async Task NextAsync() => await StepAsync(1);
    [RelayCommand(AllowConcurrentExecutions=true)] private async Task PreviousAsync() => await StepAsync(-1);
    private async Task StepAsync(int step)
    {
        if(FollowingRoom){RoomAction(step>0?"next":"previous");return;}
        var index=_queueIndex+step;
        if(step>0&&ShuffleEnabled){var choices=Enumerable.Range(0,_queue.Count).Where(i=>!_shufflePlayed.Contains(_queue[i].Id)&&!PlaybackIdentity.Same(CurrentTrack,_queue[i])).ToArray();index=choices.Length>0?choices[Random.Shared.Next(choices.Length)]:_queue.Count;}
        else while(index>=0&&index<_queue.Count&&PlaybackIdentity.Same(CurrentTrack,_queue[index])){_shufflePlayed.Add(_queue[index].Id);index+=step;}
        if(index>=0 && index<_queue.Count) await PlayQueueAsync(_queue.ToArray(),index,step,CurrentTrack);
        else if(step>0&&_continuation!=null)
        {
            await _continuationGate.WaitAsync();try{if(_continuation==null)return;Track? next;do{next=await _continuation(CancellationToken.None);}while(next!=null&&(PlaybackIdentity.Same(CurrentTrack,next)||ShuffleEnabled&&_shufflePlayed.Contains(next.Id)));if(next==null){_continuation=null;OnPropertyChanged(nameof(CanNext));ReportError?.Invoke("Keine weiteren unterschiedlichen Tracks in dieser Quelle.");return;}await PlayQueueAsync([.._queue,next],_queue.Count,1,CurrentTrack);}finally{_continuationGate.Release();}
        }
    }
    [RelayCommand] private void Seek(double fraction) {if(FollowingRoom){RoomAction("seek",Math.Clamp(fraction,0,1)*Duration*1000);return;}_audio.Seek(TimeSpan.FromSeconds(Math.Clamp(fraction,0,1)*Duration));}
    public void Dispose() { roomClock.Stop();_waveformRequest?.Cancel(); _audio.PositionChanged-=PositionChanged; _audio.PlaybackEnded-=PlaybackEnded; }
}
