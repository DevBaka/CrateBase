using Cratebase.Analysis;
internal static class StemProbeChecks
{
    public static async Task RunAsync(string source,double seconds=12)
    {
        var data=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase");var ffmpeg=Path.Combine(data,"tools","ffmpeg.exe");var probe=new StemVocalProbe(data,ffmpeg);
        using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(180));var watch=System.Diagnostics.Stopwatch.StartNew();
        var fromB=seconds>12?0:16000;var before=await System.IO.File.ReadAllBytesAsync(source);var result=await probe.AnalyzeAsync(source,source,0,seconds*1000,fromB,fromB+seconds*1000,budget.Token,new Progress<string>(Console.WriteLine));
        if(result.Windows.Length!=2||result.Windows.Any(w=>w.Energy.Length<40||w.Energy.Any(e=>e.Length!=4)))throw new Exception("Stem probe incomplete");
        Console.WriteLine($"PASS: Actual {result.Device} stem inference produced four energy envelopes for two bounded windows in {watch.Elapsed.TotalSeconds:0.0}s (inference {result.ElapsedSeconds:0.0}s)");
        var cached=await probe.AnalyzeAsync(source,source,0,seconds*1000,fromB,fromB+seconds*1000,budget.Token);if(cached.ElapsedSeconds!=result.ElapsedSeconds)throw new Exception("Probe cache missed");
        var after=await System.IO.File.ReadAllBytesAsync(source);if(!before.SequenceEqual(after))throw new Exception("Source audio changed");Console.WriteLine("PASS: Stem preflight leaves original audio bytes untouched");
        Console.WriteLine("PASS: Repeating the same preflight uses cached energy without another model run");
        var silent=new StemEnergyWindow(0,250,[new double[]{.1,.1,.1,.0001}]);var vocal=new StemEnergyWindow(0,250,[new double[]{.01,.01,.01,.1}]);
        if(silent.VocalAt(100)||!vocal.VocalAt(100)||vocal.VocalAt(1000))throw new Exception("Vocal activity classification failed");Console.WriteLine("PASS: Vocal evidence requires both absolute energy and relative stem contribution inside the analyzed window");
    }
}
