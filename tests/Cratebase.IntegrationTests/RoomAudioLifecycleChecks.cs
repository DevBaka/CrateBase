using System.Reflection;
using System.Runtime.InteropServices;
using Cratebase.Analysis;
using Cratebase.Audio;
using LibVLCSharp.Shared;

internal static class RoomAudioLifecycleChecks
{
    public static async Task RunAsync()
    {
        var dir=Path.Combine(Path.GetTempPath(),"Cratebase-room-lifecycle-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        var good=Path.Combine(dir,"valid.wav");var bad=Path.Combine(dir,"invalid.wav");await File.WriteAllTextAsync(bad,"invalid audio");const int rate=44100;
        using(var writer=new BinaryWriter(File.Create(good)))
        {
            var frames=rate*8;writer.Write("RIFF"u8);writer.Write(36+frames*2);writer.Write("WAVEfmt "u8);writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(rate);writer.Write(rate*2);writer.Write((short)2);writer.Write((short)16);writer.Write("data"u8);writer.Write(frames*2);
            for(var n=0;n<frames;n++)writer.Write((short)(9000*Math.Sin(2*Math.PI*440*n/rate)));
        }
        var ffmpeg=new Cratebase.Server.ServerSettings().FfmpegPath;
        var paused=new ContinuousRoomPcmStream(ffmpeg,good,0,DateTime.UtcNow,false);
        var reader=Task.Run(()=>{var buffer=new byte[8192];while(paused.Read(buffer,0,buffer.Length)>0){};});
        await Task.Delay(500);Check(!reader.IsCompleted,"Paused input reaches its bounded prebuffer instead of decoding the whole source");
        await paused.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));await reader.WaitAsync(TimeSpan.FromSeconds(3));Check(true,"Disposal releases a blocked reader and its owned decoder");
        Core.Initialize();using var player=new LibVlcAudioPlayer{EnableContinuousRoom=true,RoomFfmpegPath=ffmpeg};
        var media=(MediaPlayer)typeof(LibVlcAudioPlayer).GetField("_mediaPlayer",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(player)!;
        long samples=0;media.SetAudioFormat("S16N",rate,2);media.SetAudioCallbacks((_,ptr,count,pts)=>{var buffer=new short[count*2];Marshal.Copy(ptr,buffer,0,buffer.Length);if(buffer.Any(v=>v!=0))Interlocked.Add(ref samples,count);},null,null,null,null);
        player.LoadAt(good,TimeSpan.FromSeconds(2));player.Play();
        player.UpdateRoomSource(good,3000,DateTime.UtcNow,true,true);player.Play();await Wait(()=>Interlocked.Read(ref samples)>rate/2);
        Check(player.RoomInputOpenCount==1&&player.Volume==1,"Switching from a pending positioned load to live audio cancels its stale seek/mute operation");
        var presented=player.RoomPresentationPositionMs;
        Check(presented.HasValue&&Math.Abs(presented.Value-(3000+media.Time))<400,"Live presentation clock maps the native audio timestamp back to the song position");
        player.UpdateRoomSource(bad,0,DateTime.UtcNow,true,true);player.Play();
        var field=typeof(LibVlcAudioPlayer).GetField("roomPcm",BindingFlags.Instance|BindingFlags.NonPublic)!;
        await Wait(()=>((ContinuousRoomPcmStream?)field.GetValue(player))?.Error!=null);
        try{player.UpdateRoomSource(good,0,DateTime.UtcNow,true);throw new Exception("Decoder failure was hidden");}catch(IOException){}
        var before=Interlocked.Read(ref samples);player.UpdateRoomSource(good,1000,DateTime.UtcNow,true);player.Play();await Wait(()=>Interlocked.Read(ref samples)>before+rate/2);
        Check(player.RoomInputOpenCount==3,"A failed decoder is reported and released; the next valid update can recover playback");
        player.Stop();await Task.Delay(300);before=Interlocked.Read(ref samples);await Task.Delay(400);Check(Interlocked.Read(ref samples)==before,"Stop releases the live input and emits no later audio");
        Console.WriteLine("Lifecycle fixture: "+dir);
    }
    private static async Task Wait(Func<bool> condition){var until=DateTime.UtcNow.AddSeconds(8);while(!condition()){if(DateTime.UtcNow>=until)throw new Exception("Audio lifecycle operation timed out");await Task.Delay(25);}}
    private static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);}
}
