using Cratebase.Audio;
using LibVLCSharp.Shared;
using System.Reflection;
using System.Runtime.InteropServices;

internal static class RoomAudioStartChecks
{
    public static async Task RunAsync()
    {
        Core.Initialize();var dir=Path.Combine(Path.GetTempPath(),"Cratebase-native-start-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        var file=Path.Combine(dir,"two-sections.wav");const int rate=44100;
        using(var w=new BinaryWriter(File.Create(file)))
        {
            w.Write("RIFF"u8);w.Write(36+20*rate*2);w.Write("WAVEfmt "u8);w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(rate);w.Write(rate*2);w.Write((short)2);w.Write((short)16);w.Write("data"u8);w.Write(20*rate*2);
            for(var n=0;n<20*rate;n++)w.Write((short)(9000*Math.Sin(2*Math.PI*(n<10*rate?440:1760)*n/rate)));
        }
        using var audio=new LibVlcAudioPlayer();
        var native=(MediaPlayer)typeof(LibVlcAudioPlayer).GetField("_mediaPlayer",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(audio)!;
        var first=new TaskCompletionSource<float[]>(TaskCreationOptions.RunContinuationsAsynchronously);var captured=new List<float>();
        native.SetAudioFormat("S16N",rate,2);
        native.SetAudioCallbacks((_,samples,count,pts)=>
        {
            try
            {
                if(first.Task.IsCompleted||native.State!=VLCState.Playing)return;var nativeSamples=new short[Math.Min((int)count*2,4096)];Marshal.Copy(samples,nativeSamples,0,nativeSamples.Length);var data=Array.ConvertAll(nativeSamples,v=>v/32768f);
                lock(captured){if(data.Any(v=>Math.Abs(v)>.00001))captured.AddRange(data.Take(Math.Max(0,4096-captured.Count)));if(captured.Count>=4096)first.TrySetResult(captured.ToArray());}
            }catch(Exception ex){first.TrySetException(ex);}
        },null,null,null,null);
        audio.LoadAt(file,TimeSpan.FromSeconds(12.5));audio.Play();
        var pcm=await first.Task.WaitAsync(TimeSpan.FromSeconds(10));audio.Stop();
        double Power(double frequency){double re=0,im=0;for(var n=0;n<pcm.Length/2;n++){re+=pcm[n*2]*Math.Cos(2*Math.PI*frequency*n/rate);im+=pcm[n*2]*Math.Sin(2*Math.PI*frequency*n/rate);}return re*re+im*im;}
        if(Power(1760)<Power(440)*10)throw new Exception("Native room startup decoded the track beginning instead of its requested offset");
        Console.WriteLine("PASS: Native playback starts at the requested 12.5-second offset after its paused seek, not track zero");
        Console.WriteLine("PASS: Native output is captured in memory; no test sound is sent to a speaker");
    }
}

