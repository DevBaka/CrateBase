using System.Globalization;
using Cratebase.Analysis;
using Cratebase.Core.Models;
namespace Cratebase.Server;
internal static partial class RoomMixRenderer
{
    // Deliberately not a beat-synced mix: a bounded full-band fade when no verified pair is ready.
    internal static async Task<RoomMixResult> PrepareContinuity(string key,string directory,string fileA,string fileB,Track a,Track b,string ffmpeg,CancellationToken ct)
    {
        await Gate.WaitAsync(ct);try{
            Directory.CreateDirectory(directory);var generator=new FfmpegWaveformGenerator(ffmpeg,12000);
            var wa=await generator.GenerateAsync(fileA,ct)??throw new IOException("Waveform A fehlt.");var wb=await generator.GenerateAsync(fileB,ct)??throw new IOException("Waveform B fehlt.");
            double Level(WaveformColumn c)=>Math.Max(c.Low,Math.Max(c.Mid,c.High));
            var ta=Math.Max(.004,wa.Columns.Max(Level)*.03);var tb=Math.Max(.004,wb.Columns.Max(Level)*.03);
            var last=wa.Columns.Count-1;while(last>0&&Level(wa.Columns[last])<ta)last--;
            var first=0;while(first<wb.Columns.Count-1&&Level(wb.Columns[first])<tb)first++;
            var end=Math.Min(wa.DurationMs,(last+1d)/wa.Columns.Count*wa.DurationMs);var entry=first/(double)wb.Columns.Count*wb.DurationMs;
            const double overlap=750;var start=Math.Max(0,end-overlap);var available=wb.DurationMs-entry;if(end<2000||available<2000)throw new IOException("Zu wenig hörbares Audio für den automatischen Ausweichübergang.");
            var bridge=Math.Min(12000,available);var output=Path.Combine(directory,key+".flac");var temp=output+"."+Guid.NewGuid().ToString("N")+".partial.flac";
            string N(double n)=>n.ToString("0.########",CultureInfo.InvariantCulture);
            var graph=$"[0:a]atrim=end={N(end/1000)},asetpts=PTS-STARTPTS,aresample=44100[a];[1:a]atrim=start={N(entry/1000)}:duration={N(bridge/1000)},asetpts=PTS-STARTPTS,aresample=44100[b];[a][b]acrossfade=d={N((end-start)/1000)}:c1=tri:c2=tri[out]";
            try{await TransitionRenderer.RunAsync(ffmpeg,["-nostdin","-v","error","-y","-i",fileA,"-i",fileB,"-filter_complex",graph,"-map","[out]","-ac","2","-ar","44100","-c:a","flac",temp],ct);File.Move(temp,output,true);}finally{if(File.Exists(temp))File.Delete(temp);}
            var markers=new RoomMixMarkers(start,(start+end)/2,end,entry);
            var info=new RoomMixInfo(key,b.Id,markers,1,"continuity","Automatischer kurzer Ausweichübergang: kein bestätigter Beat-Mix; Wiedergabe läuft weiter.",a.Id,Warnings:["Kein langer Sync-Mix für dieses Paar bestätigt."],ContinuityFallback:true);
            return new(info,output,Peaks(wa),Peaks(wb),wa.DurationMs,wb.DurationMs,wa,wb);
        }finally{Gate.Release();}
    }
}
