using System.Globalization;
using Cratebase.Analysis;
using Cratebase.Core.Models;
namespace Cratebase.Server;
internal static partial class RoomMixRenderer
{
    private static readonly SemaphoreSlim ContinuityGate=new(2,2);
    // Deliberately not a beat-synced mix: a bounded full-band fade when no verified pair is ready.
    internal static async Task<RoomMixResult> PrepareContinuity(string key,string directory,string fileA,string fileB,Track a,Track b,string ffmpeg,CancellationToken ct,Func<double>? earliestReadyStart=null,bool requireSingleRhythm=false)
    {
        await ContinuityGate.WaitAsync(ct);try{
            Directory.CreateDirectory(directory);var generator=new FfmpegWaveformGenerator(ffmpeg,12000);
            var wa=await generator.GenerateAsync(fileA,ct)??throw new IOException("Waveform A fehlt.");var wb=await generator.GenerateAsync(fileB,ct)??throw new IOException("Waveform B fehlt.");
            var earliest=earliestReadyStart?.Invoke()??0;
            var fade=requireSingleRhythm||a.Bpm is >40 and <300&&b.Bpm is >40 and <300?ContinuityFadePlanner.SingleRhythm(wa,wb,a.Bpm.GetValueOrDefault(),b.Bpm.GetValueOrDefault(),earliest):ContinuityFadePlanner.Plan(wa,wb,earliest);var start=fade.StartMs;var end=fade.EndMs;var entry=fade.IncomingMs;var overlap=fade.OverlapMs;
            var bridge=Math.Min(12000,wb.DurationMs-entry-overlap);var output=Path.Combine(directory,key+".flac");var temp=output+"."+Guid.NewGuid().ToString("N")+".partial.flac";
            string N(double n)=>n.ToString("0.########",CultureInfo.InvariantCulture);
            string Gain(FadeGain[] points)=>"max(0,"+N(points[0].Gain)+string.Concat(points.Zip(points.Skip(1)).Select(p=>"+("+N(p.Second.Gain-p.First.Gain)+")*clip((t-"+N(p.First.TimeMs/1000)+")/"+N((p.Second.TimeMs-p.First.TimeMs)/1000)+",0,1)"))+")";
            var expression=Gain(fade.OutgoingGain);
            var incoming=fade.IncomingGain is {} gains?$"asetnsamples=n=64:p=0,volume='{Gain(gains)}':eval=frame":$"afade=t=in:st=0:d={N(Math.Min(1,overlap/4000))}:curve=qsin";
            var graph=$"[0:a]{AudioSampleClock.Slice(0,start)}[pre];"+
                $"[0:a]{AudioSampleClock.Slice(start,end)},asetnsamples=n=64:p=0,volume='{expression}':eval=frame[a];"+
                $"[1:a]{AudioSampleClock.Slice(entry,entry+overlap)},{incoming}[b];"+
                $"[1:a]{AudioSampleClock.Slice(entry+overlap,entry+overlap+bridge)}[bridge];"+
                "[a][b]amix=inputs=2:normalize=0:duration=shortest[mixed];[pre][mixed][bridge]concat=n=3:v=0:a=1,alimiter=limit=0.98:level=false:latency=true[out]";
            try{await TransitionRenderer.RunAsync(ffmpeg,["-nostdin","-v","error","-y","-i",fileA,"-i",fileB,"-filter_complex",graph,"-map","[out]","-ac","2","-ar","44100","-c:a","flac",temp],ct);File.Move(temp,output,true);}finally{if(File.Exists(temp))File.Delete(temp);}
            var markers=new RoomMixMarkers(start,fade.TakeoverMs,end,entry);
            var info=new RoomMixInfo(key,b.Id,markers,1,"continuity",fade.BeatOverlapAvoided?"Notfall-Einzeldeckwechsel · keine unbestätigt übereinander laufenden Kick-Spuren.":$"Pegelgeführte Überblendung · {overlap/1000:0.#} s · Aufbau von B wird unter A eingeblendet · kein Beat-Sync behauptet.",a.Id,Warnings:["Kein langer Sync-Mix für dieses Paar bestätigt."],ContinuityFallback:true);
            await File.WriteAllTextAsync(output+".plan.json",System.Text.Json.JsonSerializer.Serialize(info),ct);
            return new(info,output,Peaks(wa),Peaks(wb),wa.DurationMs,wb.DurationMs,wa,wb);
        }finally{ContinuityGate.Release();}
    }
}
