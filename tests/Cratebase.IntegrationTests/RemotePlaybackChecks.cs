using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Cratebase.App.Desktop.Services;
using Cratebase.App.Desktop.ViewModels;
using Cratebase.Core.Abstractions;
using Cratebase.Core.Models;
using Cratebase.Data;
using Cratebase.Data.Repositories;

internal static class RemotePlaybackChecks
{
    public static void Run()
    {
        AppBuilder.Configure<Cratebase.App.Desktop.App>().UseHeadless(new()).SetupWithoutStarting();
        var folder=Path.Combine(Path.GetTempPath(),"Cratebase-remote-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        var factory=new SqliteConnectionFactory(Path.Combine(folder,"test.db"));DatabaseInitializer.EnsureCreated(factory);
        var roots=new LibraryRootRepository(factory);var tracks=new TrackRepository(factory);var root=Pump(roots.AddOrGetAsync(folder,"Test"));
        var queue=Enumerable.Range(0,3).Select(i=>new Track{LibraryRootId=root.Id,RelativePath=i+".wav",Title="Track "+i,DurationMs=180000}).ToArray();
        foreach(var track in queue){File.WriteAllBytes(Path.Combine(folder,track.RelativePath),[0]);track.Id=Pump(tracks.UpsertAsync(track));}
        var audio=new Audio();using var player=new WorkspacePlayer(audio,roots,null!,null!,new Stripes(),tracks);var bridge=new DesktopPlaybackBridge(player);
        Pump(bridge.LoadAsync(queue,1,45000,true,default));var state=Pump(bridge.ReadAsync(default));
        Check(state.TrackId==queue[1].Id&&state.Playing&&state.Queue.SequenceEqual(queue.Select(t=>t.Id))&&state.Index==1,"Desktop bridge loads the selected queue and exposes real player state");
        Check(audio.Position.TotalMilliseconds==45000,"Playback transfer resumes at the supplied position");
        Pump(bridge.CommandAsync(new("pause"),default));Check(!Pump(bridge.ReadAsync(default)).Playing,"Remote pause controls the desktop engine");
        Pump(bridge.CommandAsync(new("play"),default));Pump(bridge.CommandAsync(new("seek",90000),default));Pump(bridge.CommandAsync(new("volume",Volume:42),default));
        Check(audio.State==PlaybackState.Playing&&audio.Position.TotalSeconds==90&&Math.Abs(audio.Volume-.42)<.001,"Remote play, seeking and volume reach the existing audio engine");
        Pump(bridge.CommandAsync(new("next"),default));Until(()=>player.CurrentTrack?.Id==queue[2].Id);
        Pump(bridge.CommandAsync(new("previous"),default));Until(()=>player.CurrentTrack?.Id==queue[1].Id);
        Check(true,"Remote previous/next use the desktop queue");
        try{Pump(bridge.CommandAsync(new("pause",ExpectedTrackId:queue[0].Id),default));throw new Exception("Stale transfer paused another track");}catch(ArgumentException){Check(audio.State==PlaybackState.Playing,"A stale device handoff cannot pause a newly selected desktop track");}
        player.PauseCommand.Execute(null);Check(!Pump(bridge.ReadAsync(default)).Playing,"Changes made directly on desktop are visible to the remote client");
        var roomCommands=new List<string>();
        Task Control(RemotePlaybackCommand command,CancellationToken token){roomCommands.Add(command.Action);return Task.CompletedTask;}
        Pump(bridge.FollowRoomAsync(queue[0],Path.Combine(folder,queue[0].RelativePath),30000,true,Control,default));
        Check(player.FollowingRoom&&player.CurrentTrack?.Id==queue[0].Id&&audio.Position.TotalSeconds==30,"Host-room playback uses the existing desktop player and its current-track metadata");
        Until(()=>player.Waveform?.HasData==true);
        Check(player.Waveform!.Columns.Count>0,"Shared desktop playback loads the original track waveform without resetting room audio");
        var seeks=audio.SeekCount;Pump(bridge.FollowRoomAsync(queue[0],Path.Combine(folder,queue[0].RelativePath),32000,true,Control,default));
        Check(audio.SeekCount==seeks,"Small room-clock drift does not repeatedly seek or interrupt audio");
        Pump(bridge.FollowRoomAsync(queue[0],Path.Combine(folder,queue[0].RelativePath),90000,true,Control,default));Check(audio.Position.TotalSeconds==90,"Explicit room-position jumps still seek immediately");
        player.PauseCommand.Execute(null);player.NextCommand.Execute(null);player.SeekToMilliseconds(60000);Dispatcher.UIThread.RunJobs();
        Check(roomCommands.Contains("pause")&&roomCommands.Contains("next")&&roomCommands.Contains("seek"),"Desktop transport controls are routed back into the listening room");
        Pump(bridge.FollowRoomAsync(null,null,0,false,null,default));Check(!player.FollowingRoom&&audio.State==PlaybackState.Stopped,"Leaving host-room output releases the desktop player");
        Pump(player.RestorePlaybackAsync(queue[1],queue,67500,false));
        Check(audio.State!=PlaybackState.Playing&&player.CurrentTrack?.Id==queue[1].Id&&Math.Abs(player.VisualPositionMs-67500)<1,"Paused restart retains track and bookmark without starting audio");
        player.PlayCommand.Execute(null);Dispatcher.UIThread.RunJobs();
        Check(audio.State==PlaybackState.Playing&&audio.Position.TotalMilliseconds==67500,"Play after a paused restart seeks to the saved bookmark");
        Pump(player.RestorePlaybackAsync(queue[0],queue,42000,true));
        Check(audio.State==PlaybackState.Playing&&audio.Position.TotalMilliseconds==42000,"Playing restart resumes the saved source position");
        Pump(player.NextCommand.ExecuteAsync(null));Check(player.CurrentTrack?.Id==queue[1].Id,"Restored queue continues with its next track");
        var original=new Track{LibraryRootId=root.Id,RelativePath="original.wav",Title="Fight For Freedom (Original Mix)",Artist="Acor",DurationMs=338000,Bpm=155,MusicalKey="8m"};
        var duplicate=new Track{LibraryRootId=root.Id,RelativePath="copy.wav",Title=" Fight For Freedom (Original Mix) ",Artist="ACOR",DurationMs=338500,Bpm=154.99,MusicalKey="11d"};
        var remix=new Track{LibraryRootId=root.Id,RelativePath="remix.wav",Title="Fight For Freedom (Different Remix)",Artist="Acor",DurationMs=338000};
        foreach(var item in new[]{original,duplicate,remix}){File.WriteAllBytes(Path.Combine(folder,item.RelativePath),[0]);item.Id=Pump(tracks.UpsertAsync(item));}
        Check(PlaybackIdentity.Same(original,duplicate)&&!PlaybackIdentity.Same(original,remix),"Duplicate identity ignores BPM/key differences but preserves different remix versions");
        Pump(player.PlayAsync(original,[original,duplicate,remix]));Pump(player.NextCommand.ExecuteAsync(null));Check(player.CurrentTrack?.Id==remix.Id,"Desktop Next skips a different file/ID of the same recording");
        player.ShuffleEnabled=true;Pump(player.PlayAsync(original,[original,duplicate,remix]));Pump(player.NextCommand.ExecuteAsync(null));Check(player.CurrentTrack?.Id==remix.Id,"Desktop shuffle also avoids an adjacent duplicate instead of selecting its other file");player.ShuffleEnabled=false;
        var started=new List<long>();player.TrackStarted+=track=>started.Add(track.Id);var choices=0;
        Pump(player.StartAutoShuffleAsync(queue[0],ct=>Task.FromResult<Track?>(choices++==0?queue[1]:null)));
        Pump(player.NextCommand.ExecuteAsync(null));Check(player.CurrentTrack?.Id==queue[1].Id&&started.SequenceEqual(new[]{queue[0].Id,queue[1].Id}),"Desktop auto-shuffle continues beyond its loaded queue and emits actual track starts");
        Pump(player.NextCommand.ExecuteAsync(null));Check(!player.CanNext,"Exhausted auto-shuffle stops offering unavailable next tracks");

    }
    private static T Pump<T>(Task<T> task){Until(()=>task.IsCompleted);return task.GetAwaiter().GetResult();}
    private static void Pump(Task task){Until(()=>task.IsCompleted);task.GetAwaiter().GetResult();}
    private static void Until(Func<bool> condition){var end=DateTime.UtcNow.AddSeconds(8);while(!condition()){if(DateTime.UtcNow>end)throw new TimeoutException();Dispatcher.UIThread.RunJobs();Thread.Sleep(10);}Dispatcher.UIThread.RunJobs();}
    private static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    private sealed class Stripes:ITrackWaveformSource{public Task<WaveformData?> TryLoadAsync(Track track,CancellationToken ct=default)=>Task.FromResult<WaveformData?>(new(){Columns=[new(.1f,.2f,.3f)]});}
    private sealed class Audio:IAudioPlayer
    {
        public PlaybackState State{get;private set;}public TimeSpan Position{get;private set;}public TimeSpan Duration=>TimeSpan.FromSeconds(180);public float Volume{get;set;}
        public event EventHandler? PlaybackEnded{add{}remove{}}public event EventHandler? PositionChanged;
        public void Load(string path){Position=TimeSpan.Zero;}public void Play(){State=PlaybackState.Playing;PositionChanged?.Invoke(this,EventArgs.Empty);}public void Pause(){State=PlaybackState.Paused;PositionChanged?.Invoke(this,EventArgs.Empty);}public void Stop()=>State=PlaybackState.Stopped;
        public int SeekCount;public void Seek(TimeSpan value){SeekCount++;Position=value;PositionChanged?.Invoke(this,EventArgs.Empty);}public void Dispose(){}
    }
}
