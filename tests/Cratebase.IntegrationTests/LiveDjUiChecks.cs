using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Cratebase.App.Desktop.Controls;
using Cratebase.App.Desktop.ViewModels;
using Cratebase.App.Desktop.Views;
using Cratebase.Core.Abstractions;
using Cratebase.Core.Models;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Server;
using System.Reflection;
internal static class LiveDjUiChecks
{
    public static void Run()
    {
        AppBuilder.Configure<Cratebase.App.Desktop.App>().UseHeadless(new(){UseHeadlessDrawing=false}).UseSkia().SetupWithoutStarting();LibVLCSharp.Shared.Core.Initialize();
        var dir=Path.Combine(Path.GetTempPath(),"Cratebase-live-ui-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        var factory=new SqliteConnectionFactory(Path.Combine(dir,"test.db"));DatabaseInitializer.EnsureCreated(factory);
        var roots=new LibraryRootRepository(factory);var tracks=new TrackRepository(factory);var lists=new PlaylistRepository(factory);var query=new LibraryQuery(factory);var state=new WorkspaceStateStore(factory);
        Check(!DesktopAutomixPreference.ReadAsync(state).GetAwaiter().GetResult().Enabled,"Fresh installation does not start a shared automix session unexpectedly");
        var modes=new[]{"order","shuffle","dj"};
        Check(modes.All(m=>DesktopAutomixPreference.NextMode(DesktopAutomixPreference.NextMode(DesktopAutomixPreference.NextMode(m)))==m)&&DesktopAutomixPreference.NextMode("shuffle")=="dj","Playback mode cycles through order, shuffle and DJ and always returns to its starting mode");
        new DesktopAutomixPreference(true,42,"short").SaveAsync(state).GetAwaiter().GetResult();
        var restored=DesktopAutomixPreference.ReadAsync(new WorkspaceStateStore(factory)).GetAwaiter().GetResult();
        Check(restored.Enabled&&restored.Root==42&&restored.Style=="short","Automix activation, chosen room and mix style survive reloading workspace state");
        (restored with{Enabled=false}).SaveAsync(state).GetAwaiter().GetResult();
        Check(DesktopAutomixPreference.ReadAsync(state).GetAwaiter().GetResult() is {Enabled:false,Root:42,Style:"short"},"Disabling automix retains the chosen room and transition style");
        var audio=new FakeAudio();using var player=new WorkspacePlayer(audio,roots,new EmptyWave(),new EmptyCache(),new EmptyStripes());
        var notified=new HashSet<string?>();player.PropertyChanged+=(_,e)=>notified.Add(e.PropertyName);
        var roomTrack=new Track{Id=42,Title="Room clock",DurationMs=240000};
        player.FollowRoom(roomTrack,"unused-room-fixture.wav",12000,true,(_,_)=>Task.CompletedTask,sessionKey:"stable");
        Check(player.Time=="00:12 / 04:00"&&Math.Abs(player.Progress-.05)<.0001&&notified.Contains(nameof(player.Time))&&notified.Contains(nameof(player.Progress)),"Shared room clock notifies time and waveform bindings even when native live duration is zero");
        Thread.Sleep(130);typeof(WorkspacePlayer).GetMethod("UpdateRoomClock",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(player,null);
        Check(player.Position>12.1&&player.Position<12.8,"Shared playhead advances between room polls independently of the native stream clock");
        audio.RoomPresentationPositionMs=14500;typeof(WorkspacePlayer).GetMethod("UpdateRoomClock",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(player,null);
        Check(player.Position==14.5,"Local playback clock overrides a stale room snapshot for the main waveform");audio.RoomPresentationPositionMs=null;
        player.FollowRoom(roomTrack,"unused-room-fixture.wav",15000,false,(_,_)=>Task.CompletedTask,sessionKey:"stable");
        Thread.Sleep(110);typeof(WorkspacePlayer).GetMethod("UpdateRoomClock",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(player,null);
        Check(player.Position==15,"Paused shared room playhead stays fixed");player.FollowRoom(null,null,0,false,null);
        player.Volume=80;player.SetStudioGain(.25);Check(Math.Abs(audio.Volume-.2)<.001,"Studio duck preserves the user's master volume and attenuates the actual program output");player.Volume=40;Check(Math.Abs(audio.Volume-.1)<.001,"Remote/master fader edits retain the active studio attenuation");player.SetStudioGain(1);Check(Math.Abs(audio.Volume-.4)<.001,"Ending an announcement restores the current master fader rather than an obsolete saved volume");
        var server=new LibraryServer(tracks,roots,lists,query,new Cratebase.Scanning.TargetActions(tracks,roots,lists,new Cratebase.Tagging.TagLibTagReader(),query),new JsonFavoriteProfileStore(Path.Combine(dir,"favorites.json")),Path.Combine(dir,"streams"),collaborationState:state);
        var window=new LiveDjWindow(server,player,()=>(null,new(new(LibraryTargetKind.Collection,"Collection"))));
        window.Show();Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var peaks=Enumerable.Range(0,1600).Select(i=>new[]{.1f+(float)Math.Abs(Math.Sin(i*.07))*.5f,.2f,.15f}).ToArray();
        var plan=new RoomMixInfo("fixture",2,new(180000,210000,240000,0),128.0/130,"short","Phrasenanalyse",1,300,400,128,130,32,.45,["Beat 1 geschätzt – vorhören"],KickReturnsB:[0,64000]);
        var detail=new WaveformData{Columns=Enumerable.Range(0,60000).Select(i=>new WaveformColumn((float)Math.Abs(Math.Sin(i*.17))*.5f,(float)Math.Abs(Math.Sin(i*.07))*.4f,.12f)).ToArray()};
        typeof(LiveDjWindow).GetField("data",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(window,new LiveTransition(plan,peaks,peaks,300000,210000,"Bereit",DetailA:detail,DetailB:detail));
        typeof(LiveDjWindow).GetField("draft",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(window,plan.Markers);
        typeof(LiveDjWindow).GetMethod("Draw",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(window,[true]);
        foreach(var size in new[]{new Size(1100,850),new Size(850,650)})
        {window.Measure(size);window.Arrange(new Rect(size));window.UpdateLayout();var waves=window.GetLogicalDescendants().OfType<WaveformView>().ToArray();Check(waves.Length==4&&waves.All(w=>w.Bounds.Width>300),"Studio retains two detail waveforms and two overviews at "+size);Check(waves.Any(w=>w.EnableZoom&&w.Markers?.Count==3&&w.SnapStep>0),"Outgoing transition markers retain beat snapping and zoom");}
        Check(window.GetLogicalDescendants().OfType<WaveformView>().Any(w=>w.Markers?.Any(m=>m.Label=="Kick nach Break"&&!m.Draggable)==true),"Detected incoming kick returns appear separately from editable entry markers");
        window.Measure(new Size(1100,850));window.Arrange(new Rect(0,0,1100,850));using(var image=new RenderTargetBitmap(new PixelSize(1100,850),new Vector(96,96))){image.Render(window);image.Save(Path.Combine(dir,"live-studio.png"),new PngBitmapEncoderOptions());}
        var detailWave=window.GetLogicalDescendants().OfType<WaveformView>().First(w=>w.EnableZoom);Check(detailWave.Waveform!.Columns.Count==60000,"Detail lane retains full analysis resolution rather than the 1,600-column overview");
        var detailWaves=window.GetLogicalDescendants().OfType<WaveformView>().Where(w=>w.EnableZoom).ToArray();Check(Math.Abs(detailWaves[0].ViewLength*300000-detailWaves[1].ViewLength*210000/plan.Tempo)<1,"Different track lengths retain the same tempo-adjusted time scale in both waveform lanes");
        var bitmapField=typeof(WaveformView).GetField("_rgbBitmap",BindingFlags.NonPublic|BindingFlags.Instance)!;var before=bitmapField.GetValue(detailWave);detailWave.Progress=.8;using(var frame=new RenderTargetBitmap(new PixelSize(1100,850),new Vector(96,96)))frame.Render(window);
        Check(before!=null&&ReferenceEquals(before,bitmapField.GetValue(detailWave)),"Moving the time marker reuses the RGB raster instead of rescanning the audio envelope");
        typeof(LiveDjWindow).GetField("data",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(window,new LiveTransition(null,[],[],0,0,"Nächster Übergang wird analysiert"));
        typeof(LiveDjWindow).GetField("draft",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(window,null);
        typeof(LiveDjWindow).GetMethod("Draw",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(window,[true]);
        Check(window.GetLogicalDescendants().OfType<WaveformView>().All(w=>w.Waveform==null&&(w.Markers?.Count??0)==0),"Waiting for the next track pair clears stale waveforms and markers instead of displaying the previous mix");
        window.Close();server.DisposeAsync().AsTask().GetAwaiter().GetResult();Console.WriteLine("Studio UI fixture: "+dir);
    }
    private static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS: "+message);}
    private sealed class FakeAudio:IAudioPlayer,IContinuousRoomAudioPlayer{public double? RoomPresentationPositionMs{get;set;}public bool ContinuousRoomAvailable=>true;public void UpdateRoomSource(string path,double positionMs,DateTime serverUtc,bool playing,bool discontinuity=false){}public PlaybackState State=>PlaybackState.Stopped;public TimeSpan Position=>TimeSpan.Zero;public TimeSpan Duration=>TimeSpan.Zero;public float Volume{get;set;}public event EventHandler? PlaybackEnded{add{}remove{}}public event EventHandler? PositionChanged{add{}remove{}}public void Load(string p){}public void Play(){}public void Pause(){}public void Stop(){}public void Seek(TimeSpan t){}public void Dispose(){}}
    private sealed class EmptyWave:IWaveformGenerator{public Task<WaveformData?> GenerateAsync(string path,CancellationToken ct=default)=>Task.FromResult<WaveformData?>(null);}
    private sealed class EmptyCache:IWaveformCache{public Task<WaveformData?> TryLoadAsync(Track t,CancellationToken ct=default)=>Task.FromResult<WaveformData?>(null);public Task SaveAsync(Track t,WaveformData w,CancellationToken ct=default)=>Task.CompletedTask;}
    private sealed class EmptyStripes:ITrackWaveformSource{public Task<WaveformData?> TryLoadAsync(Track t,CancellationToken ct=default)=>Task.FromResult<WaveformData?>(null);}
}
