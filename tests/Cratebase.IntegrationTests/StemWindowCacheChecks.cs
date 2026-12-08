using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cratebase.Analysis;
internal static class StemWindowCacheChecks
{
    public static async Task RunAsync()
    {
        var data=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase");
        var directory=Path.Combine(Path.GetTempPath(),"Cratebase-window-reuse-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        var files=new[]{Path.Combine(directory,"a.wav"),Path.Combine(directory,"b.wav")};
        var cache=Path.Combine(data,"live-analysis");Directory.CreateDirectory(cache);
        for(var i=0;i<2;i++)
        {
            // Invalid audio proves a cache hit never decodes/re-separates it.
            await File.WriteAllTextAsync(files[i],"cache-only fixture "+i);var info=new FileInfo(files[i]);
            var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"probe-window-v5|{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|0|1000")));
            var window=new StemEnergyWindow(0,250,Enumerable.Range(0,4).Select(_=>new[]{.1,.1,.01,0.0}).ToArray());
            await File.WriteAllTextAsync(Path.Combine(cache,"window-"+key+".json"),JsonSerializer.Serialize(new StemVocalReport(1,"cache-fixture","cpu",0,[window])));
        }
        var probe=new StemVocalProbe(data,new Cratebase.Server.ServerSettings().FfmpegPath);
        var result=await probe.AnalyzeAsync(files[0],files[1],0,1000,0,1000,CancellationToken.None);
        if(result.Windows.Length!=2||result.ElapsedSeconds!=0||result.Model!="cache-fixture")throw new Exception("Independent source windows were not reused");
        Console.WriteLine("PASS: Independently cached track windows form a new pair without decoding or model inference");
        var subset=await probe.AnalyzeAsync(files[0],files[1],150,850,225,925,CancellationToken.None);
        if(subset.ElapsedSeconds!=0||subset.Windows[0].StartMs!=150||subset.Windows[1].StartMs!=225||subset.Windows[0].Energy.Length!=3||subset.Windows[0].Energy[0][0]!=.1)throw new Exception("A covered subsection was decoded again or shifted to an old start");
        Console.WriteLine("PASS: Different outro/intro subranges reuse the already analyzed source without decoding invalid fixture audio");
        var originalInfo=new FileInfo(files[0]);
        var shiftedKey=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"probe-window-v5|{originalInfo.FullName}|{originalInfo.Length}|{originalInfo.LastWriteTimeUtc.Ticks}|800|1800")));
        var shiftedWindow=new StemEnergyWindow(800,250,Enumerable.Range(0,4).Select(_=>new[]{.1,.1,.01,0.0}).ToArray());
        await File.WriteAllTextAsync(Path.Combine(cache,"window-"+shiftedKey+".json"),JsonSerializer.Serialize(new StemVocalReport(1,"cache-fixture","cpu",0,[shiftedWindow])));
        await probe.AnalyzeAsync(files[0],files[1],800,1800,0,1000,CancellationToken.None);
        var covered=await probe.AnalyzeAsync(files[0],files[1],500,1500,0,1000,CancellationToken.None);
        if(covered.ElapsedSeconds!=0||covered.Windows[0].StartMs!=500||covered.Windows[0].Energy.Length!=4)throw new Exception("Overlapping cached source windows did not supply the requested shifted span");
        Console.WriteLine("PASS: Overlapping cached windows jointly cover a new range without decoding or model inference");
        string Identity(string path){var info=new FileInfo(path);return $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";}
        var spanKey=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"stem-spans-v3-sample-clock|{Identity(files[0])}|{Identity(files[1])}|0|150000|0|150000")));
        var spanWindows=new[]{.1,.9}.Select(level=>new StemEnergyWindow(0,250,Enumerable.Range(0,600).Select(_=>new[]{level,.1,.01,0.0}).ToArray())).ToArray();
        await File.WriteAllTextAsync(Path.Combine(cache,"span-"+spanKey+".json"),JsonSerializer.Serialize(new StemVocalReport(1,"span-fixture","cpu",123,spanWindows)));
        await probe.AnalyzeAsync(files[0],files[1],0,150000,0,150000,CancellationToken.None);
        var spanReuse=await probe.AnalyzeAsync(files[0],files[1],30000,31000,40000,41000,CancellationToken.None);
        if(spanReuse.ElapsedSeconds!=0||spanReuse.Windows[0].Energy[0][0]!=.1||spanReuse.Windows[1].Energy[0][0]!=.9)throw new Exception("A long two-track report did not retain the correct track's cached evidence");
        Console.WriteLine("PASS: A cached long two-track analysis supplies later excerpts while preserving A/B provenance and original source timing");
        var start=new System.Diagnostics.ProcessStartInfo(new Cratebase.Server.ServerSettings().FfmpegPath){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
        foreach(var arg in new[]{"-nostdin","-v","error","-y","-f","lavfi","-i","sine=frequency=120:sample_rate=44100:duration=1","-ac","2",files[1]})start.ArgumentList.Add(arg);
        using(var encoder=System.Diagnostics.Process.Start(start)!){var error=encoder.StandardError.ReadToEndAsync();await encoder.WaitForExitAsync();if(encoder.ExitCode!=0)throw new Exception(await error);}
        var partial=await probe.AnalyzeAsync(files[0],files[1],0,1000,0,1000,CancellationToken.None,new Progress<string>(Console.WriteLine));
        if(partial.Windows[0].Energy[0][0]!=.1||partial.Model=="cache-fixture"||partial.Windows[1].Energy.Length<4)throw new Exception("Partial cache did not retain A while separating only the new B");
        Console.WriteLine("PASS: Actual model inference separates a new incoming window while reusing an outgoing window that cannot be decoded");
        await File.AppendAllTextAsync(files[0]," changed source");
        try{await probe.AnalyzeAsync(files[0],files[1],0,1000,0,1000,CancellationToken.None);throw new Exception("Changed source used stale window evidence");}
        catch(IOException){Console.WriteLine("PASS: Changed source fingerprint invalidates its cached window and attempts a fresh decode");}
    }
}
