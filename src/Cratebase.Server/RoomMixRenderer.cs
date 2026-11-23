using System.Diagnostics;
using System.Globalization;
using Cratebase.Analysis;
using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed record RoomMixMarkers(double StartMs,double TradeMs,double EndMs,double IncomingMs);
public sealed record RoomMixInfo(string Key,long NextTrackId,RoomMixMarkers Markers,double Tempo,string Style,string Note,long TrackId=0,double GridAMs=0,double GridBMs=0,double BpmA=0,double BpmB=0);
internal sealed record RoomMixResult(RoomMixInfo Info,string File,float[][] WaveA,float[][] WaveB,long DurationA,long DurationB);
internal static class RoomMixRenderer
{
    internal static readonly SemaphoreSlim Gate=new(1,1);
    internal static RoomMixMarkers Validate(RoomMixMarkers m,Track a,Track b,double tempo)
    {
        if(new[]{m.StartMs,m.TradeMs,m.EndMs,m.IncomingMs}.Any(n=>!double.IsFinite(n))||m.StartMs<0||m.TradeMs<m.StartMs||m.EndMs<=m.TradeMs||m.EndMs>a.DurationMs||m.EndMs-m.StartMs is <500 or >90000||m.IncomingMs<0||m.IncomingMs+(m.EndMs-m.StartMs)*tempo>b.DurationMs)
            throw new ArgumentException("Übergangsmarker liegen außerhalb der Tracks (Überlappung 0,5–90 Sekunden).");
        return m;
    }
    internal static async Task<RoomMixResult> Prepare(string key,string directory,string fileA,string fileB,Track a,Track b,string style,RoomMixMarkers? manual,string ffmpeg,CancellationToken ct)
    {
        if(a.Bpm is not >40||b.Bpm is not >40||a.DurationMs<20000||b.DurationMs<20000)throw new ArgumentException("Automix benötigt BPM und Tracks mit mindestens 20 Sekunden Länge.");
        var tempo=a.Bpm.Value/b.Bpm.Value;if(tempo is <.94 or >1.06)throw new ArgumentException("BPM-Anpassung über 6 %: normale Wiedergabe als Rückfall.");
        await Gate.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(directory);
            if(!File.Exists(Path.Combine(directory,key+".flac"))&&new DirectoryInfo(directory).EnumerateFiles("*.flac").Sum(f=>f.Length)>1024L*1024*1024)throw new IOException("Automix-Cache belegt (1 GB). Normale Wiedergabe bleibt aktiv.");
            var generator=new FfmpegWaveformGenerator(ffmpeg,100000);
            var waveCache=new FileWaveformCache(Path.Combine(directory,"analysis-rgb-v1"));
            async Task<WaveformData> Wave(Track track,string path)
            {
                var file=new FileInfo(path);var fingerprint=new Track{Id=track.Id,LibraryRootId=track.LibraryRootId,RelativePath=Path.GetFullPath(path),FileSizeBytes=file.Length,FileModifiedAtUtc=file.LastWriteTimeUtc};
                var data=await waveCache.TryLoadAsync(fingerprint,ct);
                if(data!=null&&data.Columns.Count>=Math.Min(100000,track.DurationMs/25))return data;
                data=await generator.GenerateAsync(path,ct)??throw new IOException("Audioanalyse liefert keine Waveform.");
                await waveCache.SaveAsync(fingerprint,data,ct);return data;
            }
            var wa=await Wave(a,fileA);var wb=await Wave(b,fileB);
            var sa=ElectronicPhraseAnalyzer.Analyze(wa,a.DurationMs,a.Bpm.Value);
            var sb=ElectronicPhraseAnalyzer.Analyze(wb,b.DurationMs,b.Bpm.Value);
            var smooth=style=="smooth"||style=="genre"&&((a.GenreRaw??"").Contains("house",StringComparison.OrdinalIgnoreCase)||(a.GenreRaw??"").Contains("techno",StringComparison.OrdinalIgnoreCase));
            var bar=240000/a.Bpm.Value;var length=Math.Min(smooth?bar*16:bar*4,Math.Min(90000,a.DurationMs*.25));
            // Put the bass handoff itself on a detected structure change, rather than half a blend before it.
            var boundary=sa.Phrases.Where(p=>p.AudioEvidence&&p.PositionMs>a.DurationMs*.72&&p.PositionMs+length*.5<a.DurationMs)
                .OrderByDescending(p=>p.Strength+p.PositionMs/a.DurationMs*.25).FirstOrDefault();
            var trade=boundary?.PositionMs??sa.GridMs+Math.Floor((a.DurationMs-sa.GridMs-length*.5)/bar)*bar;
            var start=Math.Max(0,trade-length*.5);var end=Math.Min(a.DurationMs,start+length);var incoming=(double)sb.GridMs;
            var lead=(trade-start)*tempo;
            double Bass(double ms)=>wb.Columns[Math.Clamp((int)(ms/b.DurationMs*wb.Columns.Count),0,wb.Columns.Count-1)].Low;
            var drop=sb.Phrases.Where(p=>p.AudioEvidence&&p.PositionMs>=lead+sb.GridMs&&p.PositionMs<b.DurationMs*.4&&p.PositionMs-lead+length*tempo<b.DurationMs)
                .OrderByDescending(p=>p.Strength+Math.Max(0,Bass(p.PositionMs+bar*tempo)-Bass(p.PositionMs-bar*tempo))*2).FirstOrDefault();
            if(drop!=null)incoming=Math.Max(0,drop.PositionMs-lead);
            var markers=Validate(manual??new(start,trade,end,incoming),a,b,tempo);
            var note="Phrasen-/Energieanalyse; Taktphase geschätzt. Vocalpositionen ungeprüft – bitte vorhören.";
            if(Math.Abs(tempo-1)>.005)note+=" Tempo von B wird im Übergang angepasst und danach auf Originaltempo zurückgesetzt; Tempowechsel kann hörbar sein.";
            string N(double n)=>n.ToString("0.######",CultureInfo.InvariantCulture);
            var duration=(markers.EndMs-markers.StartMs)/1000;var tradeSeconds=(markers.TradeMs-markers.StartMs)/1000;
            var bassFade=smooth?Math.Min(duration/2,bar*4/1000):Math.Min(.12,60000/a.Bpm.Value/4000);var bassStart=Math.Clamp(tradeSeconds-bassFade/2,0,Math.Max(0,duration-bassFade));
            var bridgeStart=markers.IncomingMs/1000+duration*tempo;
            var graph=$"[1:a]asplit=2[bin][bcontinuation];[bcontinuation]atrim=start={N(bridgeStart)}:duration=3,asetpts=PTS-STARTPTS,aresample=44100[bridge];[0:a]asplit=2[pre][tail];[pre]atrim=end={N(markers.StartMs/1000)},asetpts=PTS-STARTPTS,aresample=44100[p];"+
                $"[tail]atrim=start={N(markers.StartMs/1000)}:end={N(markers.EndMs/1000)},asetpts=PTS-STARTPTS,aresample=44100,asplit=2[al][aoriginal];"+
                $"[bin]atrim=start={N(markers.IncomingMs/1000)}:duration={N(duration*tempo)},asetpts=PTS-STARTPTS,atempo={N(tempo)},aresample=44100,asplit=2[bl][boriginal];"+
                "[al]lowpass=f=180,asplit=2[alow][asub];[bl]lowpass=f=180,asplit=2[blow][bsub];"+
                "[aoriginal][asub]amix=inputs=2:weights='1 -1':normalize=0[ah];[boriginal][bsub]amix=inputs=2:weights='1 -1':normalize=0[bh];"+
                $"[alow]afade=t=out:st={N(bassStart)}:d={N(bassFade)}[alo];[ah]afade=t=out:st=0:d={N(duration)}[ahi];"+
                $"[blow]afade=t=in:st={N(bassStart)}:d={N(bassFade)}[blo];[bh]afade=t=in:st=0:d={N(duration)}[bhi];"+
                "[alo][ahi][blo][bhi]amix=inputs=4:normalize=0[m];[p][m][bridge]concat=n=3:v=0:a=1,alimiter=limit=0.98:level=false:latency=true[out]";
            var output=Path.Combine(directory,key+".flac");var part=output+".part";
            var info=new RoomMixInfo(key,b.Id,markers,tempo,smooth?"smooth":"short",note,a.Id,sa.GridMs,sb.GridMs,sa.Bpm,sb.Bpm);
            if(!File.Exists(output))
            {
                var processInfo=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
                foreach(var arg in new[]{"-nostdin","-v","error","-y","-i",fileA,"-i",fileB,"-filter_complex",graph,"-map","[out]","-ac","2","-ar","44100","-c:a","flac","-f","flac",part})processInfo.ArgumentList.Add(arg);
                using var process=Process.Start(processInfo)??throw new IOException("Automix-Encoder nicht gestartet.");
                using var cancel=ct.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}});
                var errors=process.StandardError.ReadToEndAsync();var stdout=process.StandardOutput.ReadToEndAsync();
                try{await process.WaitForExitAsync(ct);await stdout;if(process.ExitCode!=0)throw new IOException((await errors)[..Math.Min((await errors).Length,600)]);ct.ThrowIfCancellationRequested();File.Move(part,output,true);}
                finally{if(!process.HasExited)process.Kill(true);if(File.Exists(part))File.Delete(part);}
            }
            float[][] Peaks(WaveformData w)=>Enumerable.Range(0,Math.Min(1600,w.Columns.Count)).Select(i=>{var count=Math.Min(1600,w.Columns.Count);var block=w.Columns.Skip(i*w.Columns.Count/count).Take(Math.Max(1,(i+1)*w.Columns.Count/count-i*w.Columns.Count/count)).ToArray();return new[]{block.Max(c=>c.Low),block.Max(c=>c.Mid),block.Max(c=>c.High)};}).ToArray();
            return new(info,output,Peaks(wa),Peaks(wb),a.DurationMs,b.DurationMs);
        }
        finally{Gate.Release();}
    }
}
