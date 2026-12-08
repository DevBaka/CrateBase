using Cratebase.Core.Abstractions;
using LibVLCSharp.Shared;

namespace Cratebase.Audio;

/// <summary>
/// IAudioPlayer-Implementierung über LibVLC (s. IAudioPlayer-Doku für die Begründung).
/// <see cref="global::LibVLCSharp.Shared.Core.Initialize"/> muss einmal pro Prozess aufgerufen
/// worden sein, bevor diese Klasse instanziiert wird (passiert in Cratebase.App.Desktop/Program.cs).
///
/// Wichtig für Aufrufer: <see cref="PlaybackEnded"/> und <see cref="PositionChanged"/> feuern auf
/// einem internen LibVLC-Thread, nicht auf dem UI-Thread – Handler müssen selbst zurück auf den
/// UI-Thread marshalen (z.B. via Avalonia Dispatcher.UIThread.Post).
/// </summary>
public sealed partial class LibVlcAudioPlayer : IAudioPlayer,IPositionedAudioPlayer,IContinuousRoomAudioPlayer,IVisualAudioClock
{
    private readonly LibVLC _libVlc = new();
    private readonly MediaPlayer _mediaPlayer;
    private Media? _currentMedia;
    private StreamMediaInput? _streamInput;
    private bool _disposed;
    private readonly bool _enableVideo;
    private float _volume=1;private long? _pendingStartMs;private long _loadGeneration,_completingStart;private bool _positionedPlayRequested;

    public LibVlcAudioPlayer(bool enableVideo=false)
    {
        _enableVideo=enableVideo;
        _mediaPlayer = new MediaPlayer(_libVlc);
        _mediaPlayer.EnableMouseInput=false;_mediaPlayer.EnableKeyInput=false;
        _mediaPlayer.EndReached += (_, _) => PlaybackEnded?.Invoke(this, EventArgs.Empty);
        _mediaPlayer.TimeChanged += (_, _) => PositionChanged?.Invoke(this, EventArgs.Empty);
        _mediaPlayer.Paused+=(_,_)=>CompletePositionedStart();
    }

    public PlaybackState State => _mediaPlayer.State switch
    {
        VLCState.Playing => PlaybackState.Playing,
        VLCState.Paused => PlaybackState.Paused,
        _ => PlaybackState.Stopped,
    };

    public TimeSpan Position => TimeSpan.FromMilliseconds(Math.Max(0, _mediaPlayer.Time));

    public TimeSpan Duration => TimeSpan.FromMilliseconds(Math.Max(0, _mediaPlayer.Length));
    public IntPtr VideoWindowHandle {get=>_mediaPlayer.Hwnd;set=>_mediaPlayer.Hwnd=value;}
    public bool HasVideoOutput=>_mediaPlayer.VoutCount>0;
    public (string Id,string Name)[] OutputDevices()=>_libVlc.AudioOutputDevices(OperatingSystem.IsWindows()?"mmdevice":"pulse").Select(d=>(d.DeviceIdentifier,d.Description)).ToArray();
    public void SelectOutputDevice(string id)=>_mediaPlayer.SetOutputDevice(null!,id);

    public float Volume
    {
        get => _volume;
        set { _volume=Math.Clamp(value,0,1);_mediaPlayer.Volume=_pendingStartMs.HasValue?0:(int)(_volume*100); }
    }

    public event EventHandler? PlaybackEnded;
    public event EventHandler? PositionChanged;

    public void Load(string absoluteFilePath)
        =>LoadCore(absoluteFilePath,null);
    private void LoadCore(string absoluteFilePath,TimeSpan? start)
    {
        Interlocked.Increment(ref _loadGeneration);_pendingStartMs=null;_positionedPlayRequested=false;
        StopRoomInput();
        _mediaPlayer.Stop();
        _pendingStartMs=start is {TotalMilliseconds:>0} positionMs?(long)positionMs.TotalMilliseconds:null;
        _mediaPlayer.Volume=_pendingStartMs.HasValue?0:(int)(_volume*100);
        _currentMedia?.Dispose();
        _streamInput?.Dispose();_streamInput=null;
        _currentMedia = new Media(_libVlc, absoluteFilePath, FromType.FromPath);
        if(!_enableVideo)_currentMedia.AddOption(":no-video");
        if(start is {} position)_currentMedia.AddOption(":start-time="+position.TotalSeconds.ToString("0.######",System.Globalization.CultureInfo.InvariantCulture));
        if(_pendingStartMs.HasValue)_currentMedia.AddOption(":start-paused");
        _mediaPlayer.Media = _currentMedia;
    }
    private void CompletePositionedStart()
    {
        if(_pendingStartMs is not {} target)return;var generation=Interlocked.Read(ref _loadGeneration);
        if(Interlocked.Exchange(ref _completingStart,generation)==generation)return;
        // Some VLC demuxers emit preroll before honoring start-time. Seek while
        // muted and release only once the requested clock has settled.
        _=Task.Run(async()=>
        {
            if(_disposed||generation!=Interlocked.Read(ref _loadGeneration))return;
            _mediaPlayer.Time=target;
            for(var attempt=0;attempt<30;attempt++)
            {
                await Task.Delay(100);if(_disposed||generation!=Interlocked.Read(ref _loadGeneration))return;
                if(_mediaPlayer.Time>=target-100){_pendingStartMs=null;_mediaPlayer.Volume=(int)(_volume*100);if(_positionedPlayRequested)_mediaPlayer.Play();return;}
            }
        });
    }
    public void LoadAt(string absoluteFilePath,TimeSpan position)
    {
        if(position<TimeSpan.Zero)throw new ArgumentOutOfRangeException(nameof(position));
        LoadCore(absoluteFilePath,position);
        // The input option is supplemented by a muted asynchronous seek for
        // demuxers that emit preroll before honoring it.
    }

    /// <summary>Authenticated peer HTTP is opened by our client, never via a key in the URL.</summary>
    public void LoadStream(Stream stream)
    {
        Interlocked.Increment(ref _loadGeneration);_pendingStartMs=null;
        StopRoomInput();
        _mediaPlayer.Stop();_currentMedia?.Dispose();_streamInput?.Dispose();
        _mediaPlayer.Volume=(int)(_volume*100);
        _streamInput=new StreamMediaInput(stream);_currentMedia=new Media(_libVlc,_streamInput);
        _currentMedia.AddOption(":no-video");_mediaPlayer.Media=_currentMedia;
    }

    public void Play() { _positionedPlayRequested=true;if(_pendingStartMs.HasValue&&_mediaPlayer.State==VLCState.Paused)CompletePositionedStart();else _mediaPlayer.Play(); }

    public void Pause() { _positionedPlayRequested=false;_mediaPlayer.SetPause(true); }

    public void Stop() {Interlocked.Increment(ref _loadGeneration);_pendingStartMs=null;_positionedPlayRequested=false;StopRoomInput();_mediaPlayer.Stop();}

    public void Seek(TimeSpan position) => _mediaPlayer.Time = (long)position.TotalMilliseconds;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopRoomInput();
        _mediaPlayer.Dispose();
        _currentMedia?.Dispose();
        _streamInput?.Dispose();
        _libVlc.Dispose();
    }
}
