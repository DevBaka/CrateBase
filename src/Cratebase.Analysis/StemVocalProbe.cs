using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Cratebase.Analysis;

public sealed record VocalActivity(double StartMs,double EndMs);
public sealed record StemEnergyWindow(double StartMs,double StepMs,double[][] Energy,double DrumStartMs=0,double DrumStepMs=0,double[]? DrumEnvelope=null,double[]? DrumAttack=null)
{
    // Supplemental deterministic source audio is prepared only when separation
    // loses usable attacks. It is not a cache replacement or invented stem.
    [System.Text.Json.Serialization.JsonIgnore]
    public StemEnergyWindow? SourceAudio {get;init;}
    public LocalBeatEstimate? DrumGrid(double bpm,double? fromMs=null,double? toMs=null,double? anchorMs=null)
    {
        if(DrumEnvelope is not {Length:>128 and <=200000} values||!double.IsFinite(DrumStepMs)||DrumStepMs<=0||!double.IsFinite(DrumStartMs)||values.Any(v=>!double.IsFinite(v)||v<0))return null;var max=values.Max();if(max<.0001)return null;
        var attack=DrumAttack is {} attacks&&attacks.Length==values.Length&&attacks.All(v=>double.IsFinite(v)&&v>=0)?attacks:null;var attackMax=Math.Max(.000001,attack?.Max()??0);
        var duration=(long)Math.Round(values.Length*DrumStepMs);var wave=new Cratebase.Core.Models.WaveformData{DurationMs=duration,Columns=values.Select((v,i)=>new Cratebase.Core.Models.WaveformColumn((float)(v/max),attack==null?0:(float)(attack[i]/attackMax),0)).ToArray()};
        var result=LocalBeatGrid.Analyze(wave,duration,bpm,Math.Max(0,(fromMs??DrumStartMs)-DrumStartMs),Math.Min(duration,(toMs??(DrumStartMs+duration))-DrumStartMs),anchorMs-DrumStartMs);var beat=60000/result.Bpm;return result with{PhaseMs=(result.PhaseMs+DrumStartMs)%beat,FirstBeatMs=result.FirstBeatMs+DrumStartMs,LastBeatMs=result.LastBeatMs+DrumStartMs};
    }
    public VocalActivity[] Regions()
    {
        var result=new List<VocalActivity>();int? first=null;for(var i=0;i<=Energy.Length;i++)
        {var vocal=i<Energy.Length&&VocalAt(StartMs+(i+.5)*StepMs);if(vocal){first??=i;continue;}if(first is {} start&&(i-start)*StepMs>=500)result.Add(new(StartMs+start*StepMs,StartMs+i*StepMs));first=null;}return result.ToArray();
    }
    public bool VocalAt(double ms)
    {
        var index=(int)Math.Floor((ms-StartMs)/StepMs);if(index<0||index>=Energy.Length)return false;
        var e=Energy[index];var total=e.Sum(n=>n*n);return e[3]>.012&&e[3]*e[3]/Math.Max(.000001,total)>.12;
    }
}
public sealed record StemVocalReport(int Version,string Model,string Device,double ElapsedSeconds,StemEnergyWindow[] Windows);
/// <summary>Out-of-process, cancellable stem preflight. No inference runs on the audio or UI thread.</summary>
public sealed partial class StemVocalProbe(string dataDirectory,string ffmpeg)
{
    private static readonly SemaphoreSlim gate=new(1,1);
    private string? Python=>new[]{Path.Combine(dataDirectory,"traktor-lab","cuda-python","Scripts","python.exe"),Path.Combine(dataDirectory,"stem-runtime","environment","Scripts","python.exe"),Path.Combine(dataDirectory,"traktor-lab","cpu-python","Scripts","python.exe"),Path.Combine(dataDirectory,"traktor-lab","directml-python","Scripts","python.exe")}.FirstOrDefault(HealthyPython);
    internal static bool HealthyPython(string path)
    {
        try{if(!File.Exists(path))return false;var config=Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(path))!,"pyvenv.cfg");if(!File.Exists(config))return false;var home=File.ReadLines(config).FirstOrDefault(l=>l.TrimStart().StartsWith("home",StringComparison.Ordinal)&&l.Contains('='))?.Split('=',2)[1].Trim();return !string.IsNullOrWhiteSpace(home)&&File.Exists(Path.Combine(home,"python.exe"));}catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }
    public bool Available=>Python!=null;
    public async Task<StemVocalReport> AnalyzeAsync(string a,string b,double startA,double endA,double startB,double endB,CancellationToken ct,IProgress<string>? progress=null)
    {
        if(new[]{startA,endA,startB,endB}.Any(n=>!double.IsFinite(n))||startA<0||startB<0||endA<=startA||endB<=startB)throw new ArgumentException("Ungültiger Analysebereich.");
        if(endA-startA>120000||endB-startB>128000)return await AnalyzeSpansAsync(a,b,startA,endA,startB,endB,ct,progress);
        var python=Python??throw new IOException("Stem-Laufzeit fehlt. Unter Stems einrichten; die normale Wiedergabe bleibt verfügbar.");
        if(new[]{startA,endA,startB,endB}.Any(n=>!double.IsFinite(n))||startA<0||startB<0||endA<=startA||endB<=startB||endA-startA>120000||endB-startB>128000)throw new ArgumentException("Stem-Voranalyse benötigt begrenzte Audiofenster bis 120 Sekunden.");
        var folder=Path.Combine(dataDirectory,"live-analysis");Directory.CreateDirectory(folder);
        string Identity(string file){var info=new FileInfo(file);return $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";}
        var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"probe-v5-sample-clock|{Identity(a)}|{Identity(b)}|{startA:R}|{endA:R}|{startB:R}|{endB:R}")));
        var report=Path.Combine(folder,key+".json");
        var files=new[]{a,b};var starts=new[]{startA,startB};var ends=new[]{endA,endB};
        var windowFiles=Enumerable.Range(0,2).Select(i=>Path.Combine(folder,"window-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"probe-window-v5|{Identity(files[i])}|{starts[i]:R}|{ends[i]:R}")))+".json")).ToArray();
        bool Covers(StemEnergyWindow w,int i)=>Math.Abs(w.StartMs-starts[i])<=1&&w.Energy.Length*w.StepMs+1>=ends[i]-starts[i];
        async Task WriteAtomic(string target,StemVocalReport value)
        {
            var part=target+"."+Guid.NewGuid().ToString("N")+".partial";
            try{await File.WriteAllTextAsync(part,JsonSerializer.Serialize(value),ct);File.Move(part,target,true);}finally{if(File.Exists(part))File.Delete(part);}
        }
        async Task<StemVocalReport> ReadComplete()
        {
            var r=await Read(report,ct);var expected=new[]{(startA,endA),(startB,endB)};
            for(var i=0;i<2;i++)if(Math.Abs(r.Windows[i].StartMs-expected[i].Item1)>1||r.Windows[i].Energy.Length*250+1<expected[i].Item2-expected[i].Item1)throw new IOException("Stem-Voranalyse deckt das angeforderte Audiofenster nicht vollständig ab.");
            for(var i=0;i<2;i++)try{await WriteAtomic(windowFiles[i],r with{ElapsedSeconds=0,Windows=[r.Windows[i]]});await RegisterRangeAsync(Identity(files[i]),starts[i],ends[i],windowFiles[i],ct);}catch(IOException){}catch(UnauthorizedAccessException){}
            return r;
        }
        if(File.Exists(report))return (await ReadComplete()) with{ElapsedSeconds=0};
        await gate.WaitAsync(ct);var job=Path.Combine(folder,"job-"+Guid.NewGuid().ToString("N"));
        try
        {
            if(File.Exists(report))return (await ReadComplete()) with{ElapsedSeconds=0};
            Directory.CreateDirectory(job);var script=Path.Combine(job,"stem_probe.py");
            var reused=new StemVocalReport?[2];
            for(var i=0;i<2;i++)if(File.Exists(windowFiles[i]))try{var cached=await Read(windowFiles[i],ct,1);if(Covers(cached.Windows[0],i))reused[i]=cached;}catch(Exception ex) when(ex is IOException or JsonException){}
            for(var i=0;i<2;i++)if(reused[i]==null){var covered=await ReadCoverageAsync(Identity(files[i]),starts[i],ends[i],ct);if(covered!=null){reused[i]=covered;await WriteAtomic(windowFiles[i],covered);}}
            if(reused.All(r=>r!=null))
            {await WriteAtomic(report,reused[0]! with{ElapsedSeconds=0,Windows=[reused[0]!.Windows[0],reused[1]!.Windows[0]]});return await ReadComplete();}
            await using(var input=typeof(StemVocalProbe).Assembly.GetManifestResourceStream("Cratebase.Analysis.Scripts.stem_probe.py")!)await using(var output=File.Create(script))await input.CopyToAsync(output,ct);
            var windows=new List<object>();
            for(var i=0;i<2;i++)
            {
                if(reused[i]!=null){windows.Add(new{cached=windowFiles[i],startMs=starts[i]});continue;}
                if(i==1&&files[0]==files[1]&&starts[0]==starts[1]&&ends[0]==ends[1]){windows.Add(new{reuseIndex=0});continue;}
                var wav=Path.Combine(job,i+".wav");
                await TransitionRenderer.RunAsync(ffmpeg,["-nostdin","-v","error","-y","-i",files[i],"-af",AudioSampleClock.Slice(starts[i],ends[i]),"-vn","-ac","2","-ar","44100","-c:a","pcm_f32le",wav],ct);
                windows.Add(new{file=wav,startMs=starts[i]});
            }
            var request=Path.Combine(job,"request.json");await File.WriteAllTextAsync(request,JsonSerializer.Serialize(new{windows,report}),ct);
            var info=new ProcessStartInfo(python){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};info.ArgumentList.Add(script);info.ArgumentList.Add(request);
            var managedModels=Path.Combine(dataDirectory,"stem-runtime","models");info.Environment["TORCH_HOME"]=python.Contains("stem-runtime",StringComparison.OrdinalIgnoreCase)?managedModels:Path.Combine(dataDirectory,"traktor-lab","models");info.Environment["PYTHONUTF8"]="1";info.Environment["OMP_NUM_THREADS"]="4";
            using var process=Process.Start(info)??throw new IOException("Stem-Voranalyse konnte nicht starten.");try{process.PriorityClass=ProcessPriorityClass.BelowNormal;}catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
            using var cancel=ct.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}});
            var error=process.StandardError.ReadToEndAsync();async Task Output(){while(await process.StandardOutput.ReadLineAsync() is {} line)progress?.Report(line);}var stdout=Output();
            try{await process.WaitForExitAsync(ct);await stdout;}finally{if(!process.HasExited){process.Kill(true);await process.WaitForExitAsync(CancellationToken.None);}}
            if(process.ExitCode!=0){var message=await error;throw new IOException("Stem-Voranalyse: "+message[^Math.Min(message.Length,700)..]);}
            ct.ThrowIfCancellationRequested();return await ReadComplete();
        }
        finally{gate.Release();PrivateRuntimeFiles.DeleteChildDirectory(folder,job);}
    }
    private static async Task<StemVocalReport> Read(string path,CancellationToken ct,int expectedWindows=2)
    {
        var result=JsonSerializer.Deserialize<StemVocalReport>(await File.ReadAllTextAsync(path,ct),new JsonSerializerOptions(JsonSerializerDefaults.Web))??throw new IOException("Stem-Bericht fehlt.");
        if(result.Version!=1||result.Windows.Length!=expectedWindows||result.Windows.Any(w=>w.StepMs!=250||w.Energy.Length is <1 or >513||w.Energy.Any(e=>e.Length!=4||e.Any(n=>!double.IsFinite(n)||n<0))))throw new IOException("Stem-Bericht ungültig.");return result;
    }
}
