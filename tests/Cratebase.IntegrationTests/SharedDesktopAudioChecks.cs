using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Cratebase.App.Desktop.Services;
using Cratebase.App.Desktop.ViewModels;
using Cratebase.Audio;
using Cratebase.Core.Models;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Scanning;
using Cratebase.Server;
using Cratebase.Tagging;
using LibVLCSharp.Shared;

internal static class SharedDesktopAudioChecks
{
    public static void Run()
    {
        AppBuilder.Configure<Cratebase.App.Desktop.App>().UseHeadless(new()).SetupWithoutStarting();
        var task=RunAsync();var deadline=DateTime.UtcNow.AddMinutes(3);
        while(!task.IsCompleted){Dispatcher.UIThread.RunJobs();if(DateTime.UtcNow>deadline)throw new TimeoutException("Shared desktop audio");Thread.Sleep(5);}
        task.GetAwaiter().GetResult();
    }
    private sealed class Fixture:IAsyncDisposable
    {
        public required string Dir;public required LibraryServer Server;public required LibraryQuery Query;public required TrackRepository Tracks;public required LibraryRootRepository Roots;public required PlaylistRepository Lists;public required WorkspaceStateStore State;
        public LibVlcAudioPlayer? Audio;public WorkspacePlayer? Player;public long Frames,LastAudioAt,MaxAudioGap;
        public static async Task<Fixture> Create(bool native)
        {
            var dir=Path.Combine(Path.GetTempPath(),"Cratebase-shared-native-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
            var factory=new SqliteConnectionFactory(Path.Combine(dir,"library.db"));DatabaseInitializer.EnsureCreated(factory);
            var tracks=new TrackRepository(factory);var roots=new LibraryRootRepository(factory);var lists=new PlaylistRepository(factory);var query=new LibraryQuery(factory);var state=new WorkspaceStateStore(factory);
            LibVlcAudioPlayer? audio=null;WorkspacePlayer? player=null;Fixture? fixture=null;
            if(native)
            {
                Core.Initialize();audio=new(){RoomFfmpegPath=new ServerSettings().FfmpegPath};
                var media=(MediaPlayer)typeof(LibVlcAudioPlayer).GetField("_mediaPlayer",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(audio)!;
                media.SetAudioFormat("S16N",44100,2);media.SetAudioCallbacks((_,ptr,count,pts)=>{var samples=new short[count*2];Marshal.Copy(ptr,samples,0,samples.Length);if(samples.Any(v=>v!=0)&&fixture!=null){Interlocked.Add(ref fixture.Frames,count);var stamp=Stopwatch.GetTimestamp();var previous=Interlocked.Exchange(ref fixture.LastAudioAt,stamp);if(previous>0){var gap=stamp-previous;long old;do{old=Interlocked.Read(ref fixture.MaxAudioGap);if(old>=gap)break;}while(Interlocked.CompareExchange(ref fixture.MaxAudioGap,gap,old)!=old);}}},null,null,null,null);
                player=new(audio,roots,new Cratebase.Analysis.FfmpegWaveformGenerator(new ServerSettings().FfmpegPath,256),new Cratebase.Analysis.FileWaveformCache(Path.Combine(dir,"waves")),new NoStripes(),tracks);
            }
            var server=new LibraryServer(tracks,roots,lists,query,new TargetActions(tracks,roots,lists,new TagLibTagReader(),query),new JsonFavoriteProfileStore(Path.Combine(dir,"favorites.json")),Path.Combine(dir,"streams"),new LibraryRevision(factory),player==null?null:new DesktopPlaybackBridge(player),state);
            fixture=new(){Dir=dir,Server=server,Tracks=tracks,Roots=roots,Lists=lists,Query=query,State=state,Audio=audio,Player=player};
            // The joining PC has no published web server or incoming port.
            await server.EnsureNativeClientAsync();return fixture;
        }
        public async ValueTask DisposeAsync(){await Server.DisposeAsync();Player?.Dispose();Audio?.Dispose();}
    }
    private sealed class NoStripes:Cratebase.Core.Abstractions.ITrackWaveformSource
    {public Task<WaveformData?> TryLoadAsync(Track track,CancellationToken ct=default)=>Task.FromResult<WaveformData?>(null);}
    private static async Task RunAsync()
    {
        await using var host=await Fixture.Create(false);await using var guest=await Fixture.Create(true);
        var store=host.Server.Collaboration!;var group=await store.CreateAsync("Shared Collection");await store.EnableSharedAsync(group.RootId,Path.Combine(host.Dir,"collection"));
        var folder=Path.Combine(host.Dir,"Music");Directory.CreateDirectory(folder);var path=Path.Combine(folder,"tone.wav");
        using(var writer=new BinaryWriter(File.Create(path))){const int samples=44100*60;writer.Write("RIFF"u8);writer.Write(36+samples*2);writer.Write("WAVEfmt "u8);writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(44100);writer.Write(88200);writer.Write((short)2);writer.Write((short)16);writer.Write("data"u8);writer.Write(samples*2);for(var n=0;n<samples;n++)writer.Write((short)(12000*Math.Sin(n*2*Math.PI*220/44100)));}
        var root=await host.Roots.AddOrGetAsync(folder,"Music");var id=await host.Tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="tone.wav",Title="Already playing at host",Artist="Fixture",Format="wav",DurationMs=60000,FileSizeBytes=new FileInfo(path).Length});
        var address=host.Server.Address.Replace("[::]","127.0.0.1");
        var setup=await host.Server.CreatePcHostAsync(address,"Host",[(await host.Server.PcShareChoicesAsync()).Single(c=>c.Target.Path==folder).Key]);
        await host.Server.SetListeningModeAsync(true,true,selectedRoot:group.RootId);
        await host.Server.PlayListeningSourceAsync(id,new(new(LibraryTargetKind.Directory,"Music",Path:folder)));
        await Task.Delay(1500);
        var joined=await guest.Server.JoinPcHostAsync(setup.Invitation!,"Empty laptop",["personal"],collectionDirectory:Path.Combine(guest.Dir,"collection"));
        var localRoot=await guest.Server.Collaboration!.LocalSessionRootAsync(joined.Peer!);
        await Wait(()=>guest.Player!.CurrentTrack?.Title=="Already playing at host");
        await Wait(()=>Interlocked.Read(ref guest.Frames)>4410);
        await Wait(()=>guest.Player!.Waveform?.HasData==true);
        Check(guest.Player!.FollowingRoom&&guest.Audio!.RoomInputOpenCount>0,"Joining an already playing room reaches the real continuous desktop audio input");
        Check(guest.Frames>4410&&guest.Player.Waveform?.HasData==true,"Shared join delivers nonzero PCM to the native output callback and loads the waveform");
        var before=Interlocked.Read(ref guest.Frames);await Task.Delay(1500);Check(guest.Frames>before+22050,"Shared audio continues beyond the first buffer while the background follower polls the owner");
        await store.SetTransferLimitsAsync(new(64,128));
        var staging=Path.Combine(guest.Dir,"slow-background");Directory.CreateDirectory(staging);
        using var backgroundClient=new CollaborationClient(guest.Server.Collaboration!,guest.Tracks,guest.Roots,guest.Lists);
        var folderPeer=(await guest.Server.Collaboration!.ReadAsync()).Connections.Single(p=>p.Cached?.SourceKind=="folder");
        using var backgroundStop=new CancellationTokenSource();
        var backgroundCopy=backgroundClient.ImportTrackAsync(folderPeer,folderPeer.Cached!,await backgroundClient.TrackAsync(folderPeer,id),staging,backgroundStop.Token);
        var nextPath=Path.Combine(folder,"next.wav");
        using(var writer=new BinaryWriter(File.Create(nextPath))){const int samples=44100*60;writer.Write("RIFF"u8);writer.Write(36+samples*2);writer.Write("WAVEfmt "u8);writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(44100);writer.Write(88200);writer.Write((short)2);writer.Write((short)16);writer.Write("data"u8);writer.Write(samples*2);for(var n=0;n<samples;n++)writer.Write((short)(12000*Math.Sin(n*2*Math.PI*330/44100)));}
        var nextId=await host.Tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="next.wav",Title="After synthetic mix",Artist="Fixture",Format="wav",DurationMs=60000,FileSizeBytes=new FileInfo(nextPath).Length});
        await host.Server.QueueLiveTracksAsync(group.RootId,[nextId],new(new(LibraryTargetKind.Directory,"Music",Path:folder)));
        var owner=await host.Server.ReadListeningRoomAsync(group.RootId);
        var room=((System.Collections.IDictionary)typeof(Collaboration).GetField("rooms",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(store)!)[group.RootId]!;
        void Set(string name,object value)=>room.GetType().GetField(name)!.SetValue(room,value);
        var mixStart=(int)Math.Max(4000,Math.Ceiling(owner.PositionMs+4000));
        var mix=new RoomMixInfo(new string('B',64),nextId,new(mixStart,mixStart+3000,mixStart+6000,0),1,"genre","Synthetic decoder handoff",id,BpmA:120,BpmB:120,BeatSyncVerified:true);
        Set("MixStyle","genre");Set("MixNext",nextId);Set("MixKey",mix.Key);Set("MixActive",true);Set("ContinuityEntry",owner.Queue[owner.Index].Id);
        Set("MixJob",Task.FromResult(new RoomMixResult(mix,path,[[.2f,.3f,.4f]],[[.3f,.4f,.5f]],60000,60000)));
        var warmEnd=DateTime.UtcNow.AddSeconds(12);
        while((await guest.Server.ReadListeningRoomAsync(localRoot)).NextTrack==null){if(DateTime.UtcNow>warmEnd)throw new TimeoutException("Incoming prefetch");await Task.Delay(100);}
        owner=await host.Server.ReadListeningRoomAsync(group.RootId);
        await host.Server.ReadListeningRoomAsync(group.RootId,new("seek",owner.Revision,Guid.NewGuid(),PositionMs:mixStart+3000));
        await Task.Delay(1200);Interlocked.Exchange(ref guest.MaxAudioGap,0);before=Interlocked.Read(ref guest.Frames);
        await Wait(()=>guest.Player.CurrentTrack?.Title=="After synthetic mix");await Task.Delay(1500);
        var gapMs=Interlocked.Read(ref guest.MaxAudioGap)*1000d/Stopwatch.Frequency;
        Check(guest.Frames>before+44100&&gapMs<1000&&!backgroundCopy.IsCompleted,"Native shared output crosses mix-end during a slow background file transfer without a one-second audio stall (largest callback gap "+gapMs.ToString("F0")+" ms)");
        backgroundStop.Cancel();try{await backgroundCopy;}catch(OperationCanceledException){}
        await guest.Server.ReleaseAudioDeviceAsync("desktop");guest.Player.FollowRoom(null,null,0,false,null);
        guest.Audio!.EnableContinuousRoom=false;before=Interlocked.Read(ref guest.Frames);
        await guest.Server.SelectAudioDeviceAsync(new("desktop",localRoot));
        await Wait(()=>Interlocked.Read(ref guest.Frames)>before+4410);
        Check(true,"The positioned native fallback also produces nonzero audio when joining mid-song");
        await guest.Server.ReleaseAudioDeviceAsync("desktop");guest.Player.FollowRoom(null,null,0,false,null);
        var broken=Path.Combine(guest.Dir,"unusable-ffmpeg.exe");await File.WriteAllTextAsync(broken,"not an executable");
        guest.Audio.EnableContinuousRoom=true;guest.Audio.RoomFfmpegPath=broken;before=Interlocked.Read(ref guest.Frames);
        await guest.Server.SelectAudioDeviceAsync(new("desktop",localRoot));
        await Wait(()=>Interlocked.Read(ref guest.Frames)>before+4410);
        Check(guest.Player.UsingNativeRoomFallback&&guest.Player.FollowingRoom,"An installed but unusable shared PCM decoder falls back to actual native audio instead of displaying a silent running timeline");
        Console.WriteLine("Shared audio fixtures: "+guest.Dir);
    }
    private static async Task Wait(Func<bool> condition){var end=DateTime.UtcNow.AddSeconds(12);while(!condition()){if(DateTime.UtcNow>end)throw new TimeoutException("Native shared audio did not arrive");await Task.Delay(25);}}
    private static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS: "+text);}
}
