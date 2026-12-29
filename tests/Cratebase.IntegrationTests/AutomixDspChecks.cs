using System.Diagnostics;
using Cratebase.Server;
using Cratebase.Core.Models;
internal static class AutomixDspChecks
{
    public static async Task PairAsync(string a,string b,string directory,bool stems=true,double bpm=142,int bars=0)
    {
        Directory.CreateDirectory(directory);var ffmpeg=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","tools","ffmpeg.exe");var generator=new Cratebase.Analysis.FfmpegWaveformGenerator(ffmpeg,100000);
        var wa=await generator.GenerateAsync(a)??throw new Exception("No A audio");var wb=await generator.GenerateAsync(b)??throw new Exception("No B audio");
        var la=Cratebase.Analysis.LocalBeatGrid.Analyze(wa,wa.DurationMs,bpm,wa.DurationMs-60000,wa.DurationMs-2000);var lb=Cratebase.Analysis.LocalBeatGrid.Analyze(wb,wb.DurationMs,bpm,0,60000);
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new{a=la,b=lb,durationA=wa.DurationMs,durationB=wb.DurationMs}));
        var result=await RoomMixRenderer.Prepare("pair-proof",directory,a,b,new(){Id=9101,Bpm=bpm,DurationMs=(int)wa.DurationMs,RelativePath=a,GenreRaw=a.Contains("Hands",StringComparison.OrdinalIgnoreCase)?"Hands Up":"Techno"},new(){Id=9102,Bpm=bpm,DurationMs=(int)wb.DurationMs,RelativePath=b,GenreRaw=b.Contains("Hands",StringComparison.OrdinalIgnoreCase)?"Hands Up":"Techno"},"genre",null,ffmpeg,CancellationToken.None,allowStemBeatSync:stems,requestedBars:bars);
        if(Environment.GetEnvironmentVariable("CRATEBASE_TEST_EXPECT_VERIFIED")=="1"&&(result.Info.RequiresReview||!result.Info.BeatSyncVerified))throw new Exception("Requested real mix is not verified: "+string.Join(";",result.Info.Warnings??[]));
        await File.WriteAllTextAsync(Path.Combine(directory,"plan.json"),System.Text.Json.JsonSerializer.Serialize(result.Info,new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(result.Info));Console.WriteLine("Pair proof: "+result.File);
        var probeDir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","live-analysis");
        foreach(var file in new DirectoryInfo(probeDir).EnumerateFiles("*.json").Where(f=>!f.Name.Contains(".plan.")&&!f.Name.Contains(".debug.")).OrderByDescending(f=>f.LastWriteTimeUtc).Take(4))
        {var json=await File.ReadAllTextAsync(file.FullName);using var document=System.Text.Json.JsonDocument.Parse(json);if(document.RootElement.ValueKind!=System.Text.Json.JsonValueKind.Object||!document.RootElement.TryGetProperty("windows",out _)&&!document.RootElement.TryGetProperty("Windows",out _))continue;var report=System.Text.Json.JsonSerializer.Deserialize<Cratebase.Analysis.StemVocalReport>(json,new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));if(report!=null)Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new{report.ElapsedSeconds,grids=report.Windows.Select(w=>w.DrumGrid(bpm))}));}
    }
    public static async Task RunAsync()
    {
        // Different tempo and phase: fitting must follow the actual kick envelope,
        // not simply repeat the library BPM. Check accumulated error at both ends.
        foreach(var actual in new[]{139.4,142.6})
        {
            const int length=60000,step=5;const double phase=137;
            var columns=Enumerable.Range(0,length/step).Select(i=>
            {
                var t=i*step;var distance=((t-phase)%(60000/actual)+60000/actual)%(60000/actual);
                var value=(float)(distance<70?Math.Exp(-distance/18):0);
                return new WaveformColumn(value,value*.6f,value*.4f);
            }).ToArray();
            var estimate=Cratebase.Analysis.LocalBeatGrid.Analyze(new(){DurationMs=length,Columns=columns},length,141,1000,59000);
            double Error(double t){var expected=phase+Math.Round((t-phase)/(60000/actual))*(60000/actual);var fitted=estimate.PhaseMs+Math.Round((expected-estimate.PhaseMs)/(60000/estimate.Bpm))*(60000/estimate.Bpm);return Math.Abs(fitted-expected);}
            if(!estimate.Reliable||Error(5000)>20||Error(55000)>20)throw new Exception($"Kick-grid regression: {actual} BPM, measured {estimate}, errors {Error(5000):0.0}/{Error(55000):0.0} ms");
        }
        Console.WriteLine("PASS: Known kick grids retain tempo and phase across 50 seconds");
        foreach(var drifting in new[]{false,true})
        {
            const int length=60000;var wave=new WaveformData{DurationMs=length,Columns=Enumerable.Range(0,length/5).Select(i=>
            {
                var t=i*5.0;var age=((t-137-(drifting?t*t/60000/600:0))%500+500)%500;
                var value=(float)(t>18000&&t<33000?0:age<70?Math.Exp(-age/18):0);
                return new WaveformColumn(value,value*.6f,value*.4f);
            }).ToArray()};
            var result=Cratebase.Analysis.LocalBeatGrid.Analyze(wave,length,120,0,length);
            if(result.Reliable==drifting)throw new Exception($"Sparse-grid drift discrimination failed: drifting={drifting}, {result}");
        }
        Console.WriteLine("PASS: A drum break is distinguished from changing beat timing");
        var dir=Path.Combine(Path.GetTempPath(),"Cratebase-bass-proof-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        const int rate=44100;const int seconds=30;
        void Write(string path,double bass,double treble)
        {
            using var w=new BinaryWriter(File.Create(path));w.Write("RIFF"u8);w.Write(36+rate*seconds*2);w.Write("WAVEfmt "u8);w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(rate);w.Write(rate*2);w.Write((short)2);w.Write((short)16);w.Write("data"u8);w.Write(rate*seconds*2);
            for(var i=0;i<rate*seconds;i++)w.Write((short)(32767*(.03*Math.Sin(2*Math.PI*bass*i/rate)+.015*Math.Sin(2*Math.PI*(bass==45?225:250)*i/rate)+.005*Math.Sin(2*Math.PI*treble*i/rate))));
        }
        var a=Path.Combine(dir,"a.wav");var b=Path.Combine(dir,"b.wav");Write(a,45,1000);Write(b,90,2000);
        var ffmpeg=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","tools","ffmpeg.exe");
        var ta=new Track{Id=1,Bpm=120,DurationMs=30000,GenreRaw="Techno"};var tb=new Track{Id=2,Bpm=120,DurationMs=30000,GenreRaw="Techno"};
        var mix=await RoomMixRenderer.Prepare("spectral-regression",dir,a,b,ta,tb,"genre",new(10000,16000,22000,1000),ffmpeg,CancellationToken.None);
        var oldFeedbackData=Environment.GetEnvironmentVariable("CRATEBASE_DATA_DIR");Environment.SetEnvironmentVariable("CRATEBASE_DATA_DIR",Path.Combine(dir,"feedback-data"));
        try{
            var feedbackStore=new TransitionFeedbackStore(TransitionFeedbackStore.DefaultDirectory);
            var observation=new ObservedTransition(Guid.NewGuid(),1,DateTime.UtcNow,ta.Id,tb.Id,"A","","B","","Fixture","dj",17000,mix.Info,mix.File,"Audible",false);
            var report=new TransitionFeedback(Guid.NewGuid(),DateTime.UtcNow,observation,false,"Offbeat","Fixture report",mix.Info.FeedbackSignature??throw new Exception("Rendered plan lacks its feedback signature"),[]);
            await feedbackStore.SaveAsync(report);
            var blocked=await RoomMixRenderer.Prepare("spectral-regression",dir,a,b,ta,tb,"genre",new(10000,16000,22000,1000),ffmpeg,CancellationToken.None);
            if(!blocked.Info.RequiresReview||!blocked.Info.Warnings!.Any(w=>w.Contains("fehlgeschlagen gemeldet")))throw new Exception("A cached failed recipe regained automatic release");
            var clips=await feedbackStore.SaveClipsAsync(report,ffmpeg);if(clips.Length!=3||clips.Any(p=>!File.Exists(p)||new FileInfo(p).Length<100))throw new Exception("Local excerpts of the exact rendered audio were not saved");
            await feedbackStore.SaveAsync(report with{Good=true,ReportedUtc=DateTime.UtcNow.AddSeconds(1),Clips=clips});
            var accepted=await RoomMixRenderer.Prepare("spectral-regression",dir,a,b,ta,tb,"genre",new(10000,16000,22000,1000),ffmpeg,CancellationToken.None);
            if(accepted.Info.RequiresReview!=mix.Info.RequiresReview)throw new Exception("Explicitly good replay did not restore the original independent audio verdict");
            Console.WriteLine("PASS: Cached failed mix needs review; three local excerpts preserve its rendered audio; a good replay clears only the feedback veto");
        }finally{Environment.SetEnvironmentVariable("CRATEBASE_DATA_DIR",oldFeedbackData);}
        async Task<byte[]> Decode(string file)
        {
            var info=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var arg in new[]{"-nostdin","-v","error","-i",file,"-ac","1","-ar","44100","-f","f32le","pipe:1"})info.ArgumentList.Add(arg);
            using var process=Process.Start(info)!;var error=process.StandardError.ReadToEndAsync();using var pcm=new MemoryStream();await process.StandardOutput.BaseStream.CopyToAsync(pcm);await process.WaitForExitAsync();if(process.ExitCode!=0)throw new Exception(await error);return pcm.ToArray();
        }
        var bytes=await Decode(mix.File);
        double Amplitude(double at,double frequency,double window=2)
        {double re=0,im=0;var first=(int)(at*rate);var count=(int)(rate*window);for(var n=0;n<count;n++){var sample=BitConverter.ToSingle(bytes,(first+n)*4);re+=sample*Math.Cos(2*Math.PI*frequency*n/rate);im+=sample*Math.Sin(2*Math.PI*frequency*n/rate);}return 2*Math.Sqrt(re*re+im*im)/count;}
        var beforeA=Amplitude(12,45);var beforeB=Amplitude(12,90);var afterA=Amplitude(18,45);var afterB=Amplitude(18,90);
        Console.WriteLine($"Measured bass: before A={beforeA:0.000000} B={beforeB:0.000000}; after A={afterA:0.000000} B={afterB:0.000000}");
        if(beforeA<.02||afterB<.02||beforeB>.0001||afterA>.0001)throw new Exception("Bass isolation failed: both track basses remain audible outside the handoff");
        Console.WriteLine("PASS: Actual rendered mix suppresses B bass before the trade and A bass after it");
        var bodyBeforeB=Amplitude(12,250);var bodyAfterA=Amplitude(18,225);
        Console.WriteLine($"Measured kick body: muted B250Hz={bodyBeforeB/.015:P1}; muted A225Hz={bodyAfterA/.015:P1}");
        if(bodyBeforeB>.015*.15||bodyAfterA>.015*.15||Amplitude(12,225)<.012||Amplitude(18,250)<.012)throw new Exception("Upper bass/kick body remains doubled outside its handoff");
        Console.WriteLine("PASS: Muted kick-body components at 225/250 Hz stay below 15 percent while the active deck retains nominal level");
        foreach(var bpm in new[]{90d,120d,145d,180d})
        {if(Math.Abs(Cratebase.Analysis.BassTradeDsp.HandoffSeconds(bpm)*bpm/60-1)>.00001||Math.Abs(Cratebase.Analysis.BassTradeDsp.HandoffSeconds(bpm,true)*bpm/60-4)>.00001)throw new Exception("Bass handoff exceeds the one/four-beat policy");}
        Console.WriteLine("PASS: Normal bass handoff takes one beat; smooth takes four beats independently of track overlap length");
        if(Amplitude(10.5,2000)<.004||Amplitude(13,1000)<.004)throw new Exception("Incoming percussion ramps over the entire blend or outgoing highs fade before the bass trade");
        Console.WriteLine("PASS: B's upper bands enter at nominal gain after a short click-free ramp; A stays up until its bass trade");
        if(mix.Info.Style!="short")throw new Exception("Genre mode silently enabled a long bass crossfade");
        Console.WriteLine("PASS: Genre controls overlap length without silently changing the short bass handoff");
        var smooth=await RoomMixRenderer.Prepare("smooth-bass-regression",dir,a,b,ta,tb,"smooth",new(10000,16000,22000,1000),ffmpeg,CancellationToken.None);bytes=await Decode(smooth.File);
        if(Amplitude(13.6,90,.2)>.0001||Amplitude(16.2,45,.2)>.0001)throw new Exception("Smooth handoff leaks outside its four-beat interval");
        for(var n=0;n<10;n++)
        {var at=14+n*.2;var sum=Amplitude(at,45,.2)+Amplitude(at,90,.2);if(Math.Abs(sum-.03)>.003)throw new Exception($"Bass gains add above unity or dip inside smooth handoff: {sum}");}
        Console.WriteLine("PASS: Actual smooth audio completes the bass swap within four beats without a summed bass-gain boost");
        var requested=await RoomMixRenderer.Prepare("explicit-length",dir,a,b,ta,tb,"short",null,ffmpeg,CancellationToken.None,requestedBars:32);
        if(!requested.Info.RequiresReview||!requested.Info.Warnings!.Any(w=>w.Contains("Gewünscht: 32 Takte")))throw new Exception("An explicit long overlap was silently shortened");
        Console.WriteLine("PASS: An unavailable requested 32-bar overlap is disclosed and cannot silently run as a short automatic mix");
        var deferredFolder=Path.Combine(dir,"deferred");
        var deferred=await RoomMixRenderer.Prepare("deferred-regression",deferredFolder,a,b,ta,tb,"short",null,ffmpeg,CancellationToken.None,requestedBars:32,deferRejectedRender:true);
        if(!deferred.Info.RequiresReview||deferred.Preview==null||Directory.EnumerateFiles(deferredFolder,"*.flac").Any())throw new Exception("A rejected candidate still rendered full audio");
        var preview=await deferred.Preview(CancellationToken.None);if(!File.Exists(preview.File))throw new Exception("Explicit deferred preview did not render audio");
        Console.WriteLine("PASS: Rejected analysis skips the audio render; explicit audition still renders the full preview");
        void Pulse(string path,double bpm,double phase,int channel)
        {
            using var w=new BinaryWriter(File.Create(path));w.Write("RIFF"u8);w.Write(36+rate*seconds*4);w.Write("WAVEfmt "u8);w.Write(16);w.Write((short)1);w.Write((short)2);w.Write(rate);w.Write(rate*4);w.Write((short)4);w.Write((short)16);w.Write("data"u8);w.Write(rate*seconds*4);
            for(var i=0;i<rate*seconds;i++){var t=i/(double)rate;var beat=60/bpm;var age=((t-phase)%beat+beat)%beat;var value=(short)(age<.03?Math.Sin(2*Math.PI*1000*age)*Math.Exp(-age/0.008)*6000:0);w.Write(channel==0?value:(short)0);w.Write(channel==1?value:(short)0);}
        }
        var pulseA=Path.Combine(dir,"pulse-a.wav");var pulseB=Path.Combine(dir,"pulse-b.wav");Pulse(pulseA,120,.1,0);Pulse(pulseB,122,.2,1);
        var pulseMix=await RoomMixRenderer.Prepare("transient-sync",dir,pulseA,pulseB,ta,withBpm(122),"short",new(5100,15100,25100,200),ffmpeg,CancellationToken.None);
        var decode=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var arg in new[]{"-nostdin","-v","error","-i",pulseMix.File,"-ac","2","-ar","44100","-f","f32le","pipe:1"})decode.ArgumentList.Add(arg);
        using var decoded=Process.Start(decode)!;var decodeError=decoded.StandardError.ReadToEndAsync();using var stereo=new MemoryStream();await decoded.StandardOutput.BaseStream.CopyToAsync(stereo);await decoded.WaitForExitAsync();if(decoded.ExitCode!=0)throw new Exception(await decodeError);var samples=stereo.ToArray();
        double Peak(double t,int channel){var lo=(int)((t-.07)*rate);var hi=(int)((t+.07)*rate);double max=0;var at=lo;for(var i=lo;i<hi;i++){var v=Math.Abs(BitConverter.ToSingle(samples,i*8+channel*4));if(v>max){max=v;at=i;}}return at/(double)rate;}
        var residuals=Enumerable.Range(0,29).Select(n=>{var t=8.1+n*.5;return (Peak(t,1)-Peak(t,0))*1000;}).ToArray();
        Console.WriteLine($"Rendered transient offsets: {residuals.Min():0.0} to {residuals.Max():0.0} ms");
        if(residuals.Any(t=>Math.Abs(t)>5)||residuals.Max()-residuals.Min()>5)throw new Exception("Rendered tempo adjustment does not retain aligned transients");
        Console.WriteLine("PASS: Differently paced pulse tracks remain aligned in actual rendered audio across the blend");
        var held=Path.Combine(dir,"held-vocal.wav");
        var heldGraph=Cratebase.Analysis.BassTradeDsp.Split("0:a","al","ah")+Cratebase.Analysis.BassTradeDsp.Split("1:a","bl","bh")+
            Cratebase.Analysis.BassTradeDsp.Blend("al","ah","bl","bh",20,4,.5,"mix",16);
        await Cratebase.Analysis.TransitionRenderer.RunAsync(ffmpeg,["-nostdin","-v","error","-i",a,"-i",b,"-filter_complex",heldGraph,"-map","[mix]","-t","20","-c:a","pcm_s16le",held],default);
        bytes=await Decode(held);var heldVocal=Amplitude(12,1000);var releasedVocal=Amplitude(18,1000,1);
        if(heldVocal<.0048||releasedVocal>=heldVocal*.6||Amplitude(12,45)>.0001||Amplitude(12,90)<.028)throw new Exception("Delayed upper-band release damaged the vocal hold or independent bass ownership");
        Console.WriteLine($"PASS: Actual audio retains outgoing 1-kHz vocal proxy after bass trade ({heldVocal:0.00000}), then fades after phrase release ({releasedVocal:0.00000}); only B owns the bass");
        var supported=Path.Combine(dir,"fill-supported.wav");
        var supportGraph=Cratebase.Analysis.BassTradeDsp.Split("0:a","al","ah")+Cratebase.Analysis.BassTradeDsp.Split("1:a","bl","bh")+
            Cratebase.Analysis.BassTradeDsp.Blend("al","ah","bl","bh",20,14,.5,"mix",16,[new(4000,8000)]);
        await Cratebase.Analysis.TransitionRenderer.RunAsync(ffmpeg,["-nostdin","-v","error","-i",a,"-i",b,"-filter_complex",supportGraph,"-map","[mix]","-t","20","-c:a","pcm_s16le",supported],default);
        bytes=await Decode(supported);
        if(Amplitude(2,45,1)<.028||Amplitude(2,90,1)>.0001||Amplitude(5,45,1)>.0001||Amplitude(5,90,1)<.028||Amplitude(10,45,1)<.028||Amplitude(10,90,1)>.0001||Amplitude(16,90,1)<.028||Amplitude(5,1000,1)<.0048)throw new Exception("A fill bridge doubled/muted bass, changed outgoing vocals, or altered the final takeover");
        foreach(var at in new[]{3.5,3.7,7.5,7.7,13.5,13.7})if(Math.Abs(Amplitude(at,45,.2)+Amplitude(at,90,.2)-.03)>.002)throw new Exception("Complementary fill handoff gains lost unity");
        Console.WriteLine("PASS: Rendered fill support transfers only bass A→B→A, keeps vocals up, retains unity low-band gain and finishes with the planned final B takeover");
        Console.WriteLine("Fixture: "+dir);
        Track withBpm(double bpm)=>new(){Id=2,Bpm=bpm,DurationMs=30000,GenreRaw="Techno"};
    }
}
