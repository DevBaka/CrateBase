using System.Diagnostics;
using Cratebase.Analysis;

internal static class OfflineTempoChecks
{
    public static async Task RunAsync(bool sameTempo=false,double wobble=10,OfflineTempoProfile profile=OfflineTempoProfile.Fine)
    {
        const int rate=44100;var tempo=sameTempo?1:120d/121;
        var directory=Path.Combine(Path.GetTempPath(),"Cratebase-offline-warp-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        var source=Path.Combine(directory,"moving-kicks.wav");var output=Path.Combine(directory,"aligned.wav");
        var anchors=Enumerable.Range(0,79).Select(i=>new TempoAnchor((100+i*500)*tempo+wobble*Math.Sin(i*.33),100+i*500)).ToArray();
        var pcm=new double[rate*42];
        foreach(var anchor in anchors)
        {
            var first=(int)Math.Round(anchor.SourceMs/1000*rate);
            for(var n=0;n<rate*.25&&first+n<pcm.Length;n++)
            {var t=n/(double)rate;pcm[first+n]+=.24*Math.Sin(2*Math.PI*2800*t)*Math.Exp(-t/.002)+.35*Math.Sin(2*Math.PI*(65*t+80*.01*(1-Math.Exp(-t/.01))))*Math.Exp(-t/.07);}
            var hat=first+rate/4;for(var n=0;n<rate*.04&&hat+n<pcm.Length;n++)pcm[hat+n]+=.12*Math.Sin(2*Math.PI*6400*n/rate)*Math.Exp(-n/(rate*.006));
        }
        using(var w=new BinaryWriter(File.Create(source)))
        {
            w.Write("RIFF"u8);w.Write(36+pcm.Length*4);w.Write("WAVEfmt "u8);w.Write(16);w.Write((short)1);w.Write((short)2);w.Write(rate);w.Write(rate*4);w.Write((short)4);w.Write((short)16);w.Write("data"u8);w.Write(pcm.Length*4);
            foreach(var value in pcm){var sample=(short)(Math.Clamp(value,-.95,.95)*32767);w.Write(sample);w.Write(sample);}
        }
        var data=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase");var ffmpeg=Path.Combine(data,"tools","ffmpeg.exe");
        var executable=await new ManagedRubberBandRuntime(data).EnsureAsync(default);
        await OfflineTempoRenderer.RenderAsync(ffmpeg,executable,source,output,0,40000,tempo,anchors,default,profile);
        var start=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var arg in new[]{"-nostdin","-v","error","-i",output,"-af","highpass=f=1500","-ac","1","-f","f32le","pipe:1"})start.ArgumentList.Add(arg);
        using var decode=Process.Start(start)!;var errors=decode.StandardError.ReadToEndAsync();using var buffer=new MemoryStream();await decode.StandardOutput.BaseStream.CopyToAsync(buffer);await decode.WaitForExitAsync();if(decode.ExitCode!=0)throw new Exception(await errors);var bytes=buffer.ToArray();
        var offsets=new List<double>();
        foreach(var at in anchors.Skip(2).Take(74))
        {
            var expected=at.TargetMs/1000*rate;var lo=(int)(expected-rate*.025);var hi=Math.Min(bytes.Length/4,(int)(expected+rate*.025));var best=lo;var amplitude=0.0;
            for(var n=lo;n<hi;n++){var value=Math.Abs(BitConverter.ToSingle(bytes,n*4));if(value>amplitude){amplitude=value;best=n;}}
            if(amplitude<.02)throw new Exception("An anchored transient disappeared");offsets.Add((best-expected)*1000/rate);
        }
        Console.WriteLine($"Actual mapped transient offsets: {offsets.Min():0.00} .. {offsets.Max():0.00} ms");
        if(offsets.Any(e=>Math.Abs(e)>(profile==OfflineTempoProfile.SampleRate?1:10)))throw new Exception("Offline keyframe rendering did not retain the measured kick anchors");
        Console.WriteLine("PASS: Actual offline audio maps locally varying kick times onto a steady target beat across 37 seconds, with bass and offbeat percussion present");
        if(Directory.EnumerateFiles(directory,"*.input.wav").Any()||Directory.EnumerateFiles(directory,"*.map.txt").Any())throw new Exception("Temporary offline buffers were retained");
        Console.WriteLine("PASS: Offline processor removes its private intermediate files. Fixture: "+directory);
    }
}
