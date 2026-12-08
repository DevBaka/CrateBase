using System.Reflection;
using System.Runtime.InteropServices;
using Cratebase.Audio;
using Cratebase.Analysis;
using LibVLCSharp.Shared;
internal static class ContinuousRoomChecks
{
    public static async Task SoakAsync(int seconds,bool scheduled=false)
    {
        if(seconds is <30 or >28800)throw new ArgumentException("Soak length 30..28800 seconds");
        const int rate=44100;var dir=Path.Combine(Path.GetTempPath(),"Cratebase-room-soak-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);var paths=new string[5];
        double Value(long frame){uint code=unchecked((uint)(frame%(rate*10))*747796405u+2891336453u);code=((code>>((int)(code>>28)+4))^code)*277803737u;return (short)(((code>>22)^code)&16383)/32768d;}
        for(var part=0;part<5;part++)
        {
            var file=paths[part]=Path.Combine(dir,part+".wav");using var w=new BinaryWriter(File.Create(file));var frames=rate*12;w.Write("RIFF"u8);w.Write(36+frames*4);w.Write("WAVEfmt "u8);w.Write(16);w.Write((short)1);w.Write((short)2);w.Write(rate);w.Write(rate*4);w.Write((short)4);w.Write((short)16);w.Write("data"u8);w.Write(frames*4);
            for(var i=0;i<frames;i++){var v=(short)(Value(i+part*2*rate)*32768);w.Write(v);w.Write(v);}
        }
        Core.Initialize();using var player=new LibVlcAudioPlayer{EnableContinuousRoom=true};var media=(MediaPlayer)typeof(LibVlcAudioPlayer).GetField("_mediaPlayer",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(player)!;
        long captured=0,nonFinite=0,firstCallback=0;double maximum=0,deficit=0;var gate=new object();
        media.SetAudioFormat("S16N",rate,2);media.SetAudioCallbacks((_,ptr,count,pts)=>{var stamp=System.Diagnostics.Stopwatch.GetTimestamp();var nativeSamples=new short[count*2];Marshal.Copy(ptr,nativeSamples,0,nativeSamples.Length);var buffer=Array.ConvertAll(nativeSamples,v=>v/32768f);lock(gate){if(firstCallback==0)firstCallback=stamp;deficit=Math.Max(deficit,System.Diagnostics.Stopwatch.GetElapsedTime(firstCallback,stamp).TotalMilliseconds-captured*1000d/rate);for(var i=0;i<count;i+=16){if(!float.IsFinite(buffer[i*2]))nonFinite++;else maximum=Math.Max(maximum,Math.Abs(buffer[i*2]-Value(captured+i)));}captured+=count;}},null,null,null,null);
        var origin=DateTime.UtcNow;player.UpdateRoomSource(paths[0],0,origin,true);player.Volume=1;player.Play();var reports=0;
        if(scheduled)player.SetRoomContinuation(paths[1],2000,0,0,origin);
        for(var part=1;part*2<=seconds;part++)
        {
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(0,part*2+(scheduled?.75:0)-(DateTime.UtcNow-origin).TotalSeconds)));var now=DateTime.UtcNow;var position=(now-origin).TotalMilliseconds-part*2000;player.UpdateRoomSource(paths[part%5],position,now,true);
            if(scheduled)player.SetRoomContinuation(paths[(part+1)%5],2000,position,0,now);
            if(nonFinite>0)throw new Exception($"Native output contains {nonFinite} non-finite samples after {part*2}s / {captured} frames");
            if(part%30==0){lock(gate)Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new{seconds=part*2,changes=part,frames=captured,maxError=maximum,maxAudioDeficitMs=deficit,opens=player.RoomInputOpenCount,memoryMiB=System.Diagnostics.Process.GetCurrentProcess().PrivateMemorySize64/1048576,handles=System.Diagnostics.Process.GetCurrentProcess().HandleCount}));reports++;}
        }
        player.Stop();if(!double.IsFinite(maximum)||maximum>.001||captured<(seconds-2)*rate||player.RoomInputOpenCount!=1)throw new Exception($"Soak failed: error {maximum}, frames {captured}, opens {player.RoomInputOpenCount}");
        if(scheduled&&deficit>150)throw new Exception($"Scheduled playback starved for {deficit:0}ms");
        Console.WriteLine($"PASS: {seconds} seconds / {seconds/2} source handoffs, exact native PCM, one open input, {reports} memory samples. Fixture: {dir}");
    }
    public static async Task RunAsync(bool native=false,bool pause=false,bool scheduled=false,bool delayedControl=false)
    {
        var dir=Path.Combine(Path.GetTempPath(),"Cratebase-room-pcm-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        const int rate=44100;var ffmpeg=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","tools","ffmpeg.exe");
        var paths=Enumerable.Range(0,5).Select(index=>Path.Combine(dir,index+".wav")).ToArray();
        // Nonperiodic samples expose a dropped/repeated block even if it happens
        // to be an exact number of cycles of a test sine wave.
        double Sample(int globalFrame){uint code=unchecked((uint)globalFrame*747796405u+2891336453u);code=((code>>((int)(code>>28)+4))^code)*277803737u;code=(code>>22)^code;return (short)(code&16383)/32768.0;}
        for(var part=0;part<paths.Length;part++)
        {
            var frames=rate*((scheduled||delayedControl)&&part<4?2:12-part*2);using var w=new BinaryWriter(File.Create(paths[part]));w.Write("RIFF"u8);w.Write(36+frames*4);w.Write("WAVEfmt "u8);w.Write(16);w.Write((short)1);w.Write((short)2);w.Write(rate);w.Write(rate*4);w.Write((short)4);w.Write((short)16);w.Write("data"u8);w.Write(frames*4);
            for(var i=0;i<frames;i++){var value=(short)(Sample(i+part*2*rate)*32768);w.Write(value);w.Write(value);}
        }
        if(!native)
        {
            var origin=DateTime.UtcNow;using var input=new ContinuousRoomPcmStream(ffmpeg,paths[0],0,origin,true,paced:false);
            var all=new MemoryStream();var buffer=new byte[2048*8];var switched=0;
            while(all.Length<rate*10*8)
            {
                var currentFrames=all.Length/8;
                if(switched<4&&currentFrames>=(switched+1)*2*rate){switched++;input.Update(paths[switched],(currentFrames-switched*2*rate)*1000d/rate,origin.AddSeconds(currentFrames/(double)rate),true);}
                var count=await Task.Run(()=>input.Read(buffer,0,(int)Math.Min(buffer.Length,rate*10*8-all.Length))).WaitAsync(TimeSpan.FromSeconds(10));if(count==0)throw new Exception(input.Error??"PCM stream ended");all.Write(buffer,0,count);
            }
            var pcm=all.ToArray();var maximum=0.0;
            for(var i=0;i<pcm.Length/8;i++)maximum=Math.Max(maximum,Math.Abs(BitConverter.ToSingle(pcm,i*8)-Sample(i)));
            if(maximum>.0001)throw new Exception($"Continuous source handoff changed samples: max error {maximum}");
            Console.WriteLine("PASS: Five decoded source files share one exact PCM timeline with no missing/repeated samples at handoffs");
        }
        else
        {
            Core.Initialize();using var player=new LibVlcAudioPlayer{EnableContinuousRoom=true,RoomFfmpegPath=ffmpeg};
            var media=(MediaPlayer)typeof(LibVlcAudioPlayer).GetField("_mediaPlayer",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(player)!;
            var samples=new List<float>();var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            long firstCallback=0;double longestGap=0,pausedWallMs=0;
            media.SetAudioFormat("S16N",rate,2);media.SetAudioCallbacks((_,ptr,count,pts)=>{var stamp=System.Diagnostics.Stopwatch.GetTimestamp();if(firstCallback==0)firstCallback=stamp;var nativeSamples=new short[count*2];Marshal.Copy(ptr,nativeSamples,0,nativeSamples.Length);var values=Array.ConvertAll(nativeSamples,v=>v/32768f);lock(samples){var elapsed=System.Diagnostics.Stopwatch.GetElapsedTime(firstCallback,stamp).TotalMilliseconds-Volatile.Read(ref pausedWallMs);longestGap=Math.Max(longestGap,elapsed-samples.Count*500d/rate);samples.AddRange(values);if(samples.Count>=rate*10*2)ready.TrySetResult();}},null,null,null,null);
            var origin=DateTime.UtcNow;player.UpdateRoomSource(paths[0],0,origin,true);player.Volume=1;player.Play();
            if(scheduled)player.SetRoomContinuation(paths[1],2000,0,0,origin);
            var pausedSeconds=0.0;
            for(var part=1;part<5;part++)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(0,part*2+pausedSeconds+(scheduled||delayedControl?.75:0)-(DateTime.UtcNow-origin).TotalSeconds)));var now=DateTime.UtcNow;var position=(now-origin).TotalMilliseconds-pausedSeconds*1000-part*2000;player.UpdateRoomSource(paths[part],position,now,true);
                if(scheduled&&part<4)player.SetRoomContinuation(paths[part+1],2000,position,0,now);
                if(pause&&part==1)
                {
                    player.UpdateRoomSource(paths[part],position,now,false);player.Pause();await Task.Delay(300);int before;lock(samples)before=samples.Count;await Task.Delay(700);int after;lock(samples)after=samples.Count;
                    if(after-before>rate/5)throw new Exception("Paused continuous input kept emitting audio");
                    var resumed=DateTime.UtcNow;pausedSeconds+=(resumed-now).TotalSeconds;Volatile.Write(ref pausedWallMs,pausedSeconds*1000);player.UpdateRoomSource(paths[part],position,resumed,true);player.Play();
                }
            }
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));player.Stop();
            float[] pcm;lock(samples)pcm=samples.ToArray();var maximum=0.0;
            for(var i=0;i<Math.Min(rate*10,pcm.Length/2);i++)maximum=Math.Max(maximum,Math.Abs(pcm[i*2]-Sample(i)));
            if(!double.IsFinite(maximum)||maximum>.001||player.RoomInputOpenCount!=1)throw new Exception($"Native room pipeline discontinuity: error {maximum}, input opens {player.RoomInputOpenCount}");
            Console.WriteLine("PASS: Actual LibVLC output spans five source changes sample-continuously with only one media input open");
            Console.WriteLine("PASS: Native audio captured in memory; no test sound reaches speakers");
            if(pause)Console.WriteLine("PASS: Pause/resume preserves the sample sequence and does not reopen the audio input");
            if(scheduled){if(longestGap>150)throw new Exception($"A delayed room update exhausted delivered native audio by {longestGap:0} ms");Console.WriteLine($"PASS: Scheduled next sources tolerate 750-ms-late room updates; maximum deficit of cumulative delivered audio against wall time {longestGap:0} ms");}
            if(delayedControl){if(longestGap<300)throw new Exception("Negative control did not expose the late source update");Console.WriteLine($"PASS: Negative control without prefetch exposes {longestGap:0} ms of audio starvation from the same late room updates");}
        }
        Console.WriteLine("Fixture: "+dir);
    }
}

