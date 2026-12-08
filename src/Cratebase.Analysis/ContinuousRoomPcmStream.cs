using System.Diagnostics;
using System.Globalization;
using System.Threading.Channels;

namespace Cratebase.Analysis;

/// <summary>A bounded, non-seekable PCM timeline. Source decoders may change,
/// but the audio device sees one stream and one uninterrupted sample clock.</summary>
public sealed class ContinuousRoomPcmStream:Stream
{
    public const int SampleRate=44100,FrameBytes=8;
    public PcmVisualAnalyzer Visuals {get;}=new();

    private sealed record Clock(DateTime Utc,double Frame,bool Playing);
    private sealed record Source(string File,double PositionMs,double Frame,long Revision);
    private readonly string ffmpeg;private readonly bool paced;
    private readonly Channel<byte[]> channel=Channel.CreateBounded<byte[]>(new BoundedChannelOptions(16){SingleReader=true,SingleWriter=true,FullMode=BoundedChannelFullMode.Wait});
    private readonly CancellationTokenSource stop=new();private readonly object gate=new();
    private Clock clock;private Source source;private Source? scheduled;private long scheduleRevision;private readonly Task producer;
    private long produced;private byte[]? pending;private int pendingOffset;private bool disposed;
    public string? Error{get;private set;}
    public long ProducedFrames=>Interlocked.Read(ref produced);
    public double ClockMillisecondsAt(DateTime utc){lock(gate)return At(utc)*1000/SampleRate;}
    public ContinuousRoomPcmStream(string ffmpeg,string file,double positionMs,DateTime serverUtc,bool playing,bool paced=true)
    {this.ffmpeg=ffmpeg;this.paced=paced;clock=new(serverUtc,0,playing);source=new(file,positionMs,0,1);producer=Task.Run(Produce);}
    private double At(DateTime utc)=>clock.Frame+(clock.Playing?Math.Max(0,(utc-clock.Utc).TotalSeconds)*SampleRate:0);
    public void Update(string file,double positionMs,DateTime serverUtc,bool playing)
    {
        lock(gate)
        {
            var frame=At(serverUtc);var changed=!string.Equals(file,source.File,StringComparison.OrdinalIgnoreCase);
            if(changed)scheduled=null;
            source=new(file,positionMs,frame,source.Revision+(changed?1:0));clock=new(serverUtc,frame,playing);
        }
    }
    public void ScheduleNext(string? file,double endMs,double currentMs,double nextMs,DateTime serverUtc)
    {
        lock(gate)
        {
            if(file==null){scheduled=null;return;}
            if(new[]{endMs,currentMs,nextMs}.Any(v=>!double.IsFinite(v))||nextMs<0||endMs<currentMs)return;
            var frame=Math.Round(At(serverUtc)+(endMs-currentMs)*SampleRate/1000);
            if(scheduled is {} previous&&previous.File==file&&Math.Abs(previous.Frame-frame)<=1&&Math.Abs(previous.PositionMs-nextMs)<.01)return;
            scheduled=new(file,nextMs,frame,-++scheduleRevision);
        }
    }
    private async Task Produce()
    {
        Process? decoder=null;Task<string>? diagnostic=null;long revision=long.MinValue;byte[]? blend=null;string? decoderFile=null;double decoderOriginMs=0;
        Process? prefetched=null;Task<string>? prefetchedDiagnostic=null;Source? prefetchedSource=null;
        Process Open(string file,double position)
        {
            var start=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in new[]{"-nostdin","-v","error","-threads","2","-i",file,"-af",AudioSampleClock.From(position),"-vn","-ac","2","-ar",SampleRate.ToString(CultureInfo.InvariantCulture),"-f","f32le","pipe:1"})start.ArgumentList.Add(arg);
            var process=Process.Start(start)??throw new IOException("Room PCM decoder could not start");
            try{process.PriorityClass=ProcessPriorityClass.AboveNormal;}catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
            return process;
        }
        void ClosePrefetch(){if(prefetched==null)return;try{if(!prefetched.HasExited)prefetched.Kill(true);}catch(InvalidOperationException){}prefetched.Dispose();prefetched=null;prefetchedSource=null;prefetchedDiagnostic=null;}
        try
        {
            while(!stop.IsCancellationRequested)
            {
                Source selected;Source? next;double horizon;lock(gate){next=scheduled;selected=next!=null&&ProducedFrames>=next.Frame?next:source;horizon=At(DateTime.UtcNow)+SampleRate*2;}
                if(next!=null&&next.Frame>ProducedFrames&&next.Frame-ProducedFrames<SampleRate*4)
                {
                    if(prefetchedSource is not {} preparedNext||preparedNext.File!=next.File||Math.Abs(preparedNext.Frame-next.Frame)>1||Math.Abs(preparedNext.PositionMs-next.PositionMs)>.01)
                    {ClosePrefetch();prefetched=Open(next.File,next.PositionMs);prefetchedDiagnostic=prefetched.StandardError.ReadToEndAsync();prefetchedSource=next;}
                }
                else if(next==null&&prefetchedSource?.File!=selected.File)ClosePrefetch();
                if(paced&&ProducedFrames>horizon){await Task.Delay(10,stop.Token);continue;}
                var position=Math.Max(0,selected.PositionMs+(ProducedFrames-selected.Frame)*1000/SampleRate);
                if(decoder!=null&&revision!=selected.Revision&&string.Equals(decoderFile,selected.File,StringComparison.OrdinalIgnoreCase)&&Math.Abs(position-(decoderOriginMs+ProducedFrames*1000d/SampleRate))<=1000d/SampleRate)
                    revision=selected.Revision; // authoritative confirmation of an already scheduled source
                if(decoder==null||revision!=selected.Revision)
                {
                    if(decoder!=null)
                    {
                        blend=new byte[256*FrameBytes];var used=0;
                        while(used<blend.Length){var n=await decoder.StandardOutput.BaseStream.ReadAsync(blend.AsMemory(used),stop.Token);if(n==0)break;used+=n;}
                        if(used==0)blend=null;else if(used<blend.Length)Array.Resize(ref blend,used-used%FrameBytes);
                    }
                    CloseDecoder();revision=selected.Revision;
                    if(prefetched!=null&&prefetchedSource is {} ready&&ready.File==selected.File&&Math.Abs(ready.PositionMs-position)<=1000d/SampleRate)
                    {decoder=prefetched;diagnostic=prefetchedDiagnostic;prefetched=null;prefetchedSource=null;prefetchedDiagnostic=null;}
                    else{ClosePrefetch();decoder=Open(selected.File,position);diagnostic=decoder.StandardError.ReadToEndAsync();}
                    decoderFile=selected.File;decoderOriginMs=position-ProducedFrames*1000d/SampleRate;
                    // This process feeds the live audio device, not background
                    // analysis. Do not let library scans/encodes starve it.
                    try{decoder.PriorityClass=ProcessPriorityClass.AboveNormal;}catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
                }
                var chunkFrames=next!=null&&ProducedFrames<next.Frame?Math.Min(2048,(int)Math.Max(1,next.Frame-ProducedFrames)):2048;
                var buffer=new byte[chunkFrames*FrameBytes];var count=0;
                while(count<buffer.Length){var n=await decoder.StandardOutput.BaseStream.ReadAsync(buffer.AsMemory(count),stop.Token);if(n==0)break;count+=n;}
                if(count==0)
                {
                    if(decoder.HasExited&&decoder.ExitCode!=0)throw new IOException(await diagnostic!);
                    // A rendered mix contains an incoming bridge. EOF is not a
                    // session end: wait for its next source instead of closing VLC.
                    await Task.Delay(10,stop.Token);continue;
                }
                count-=count%FrameBytes;if(count==0)continue;
                if(blend!=null)
                {
                    var frames=Math.Min(count,blend.Length)/FrameBytes;
                    for(var frame=0;frame<frames;frame++)for(var channel=0;channel<2;channel++)
                    {
                        var index=frame*FrameBytes+channel*4;var weight=(frame+1d)/frames;
                        BitConverter.TryWriteBytes(buffer.AsSpan(index,4),(float)(BitConverter.ToSingle(blend,index)*(1-weight)+BitConverter.ToSingle(buffer,index)*weight));
                    }
                    blend=null;
                }
                for(var sample=0;sample<count;sample+=4)if(!float.IsFinite(BitConverter.ToSingle(buffer,sample)))throw new IOException("Decoder lieferte ungültige Float-Audiosamples.");
                if(count!=buffer.Length)Array.Resize(ref buffer,count);
                Visuals.Offer(buffer,(ProducedFrames+count/FrameBytes)*1000d/SampleRate);
                await channel.Writer.WriteAsync(buffer,stop.Token);Interlocked.Add(ref produced,count/FrameBytes);
            }
        }
        catch(OperationCanceledException) when(stop.IsCancellationRequested){}
        catch(Exception ex){Error=ex.Message;}
        finally{ClosePrefetch();CloseDecoder();channel.Writer.TryComplete();}
        void CloseDecoder(){if(decoder==null)return;try{if(!decoder.HasExited)decoder.Kill(true);}catch(InvalidOperationException){}decoder.Dispose();decoder=null;}
    }
    public override int Read(byte[] buffer,int offset,int count)=>Read(buffer.AsSpan(offset,count));
    public override int Read(Span<byte> buffer)
    {
        if(disposed||buffer.Length==0)return 0;
        try
        {
            if(pending==null||pendingOffset==pending.Length)
            {if(!channel.Reader.WaitToReadAsync(stop.Token).AsTask().GetAwaiter().GetResult())return 0;if(!channel.Reader.TryRead(out pending))return 0;pendingOffset=0;}
            var count=Math.Min(buffer.Length,pending.Length-pendingOffset);pending.AsSpan(pendingOffset,count).CopyTo(buffer);pendingOffset+=count;return count;
        }
        catch(OperationCanceledException){return 0;}
    }
    protected override void Dispose(bool disposing){if(disposed)return;disposed=true;Visuals.Dispose();stop.Cancel();channel.Writer.TryComplete();base.Dispose(disposing);}
    public override async ValueTask DisposeAsync(){Dispose();await producer.ConfigureAwait(false);GC.SuppressFinalize(this);}
    public override bool CanRead=>!disposed;public override bool CanSeek=>false;public override bool CanWrite=>false;
    public override long Length=>throw new NotSupportedException();public override long Position{get=>throw new NotSupportedException();set=>throw new NotSupportedException();}
    public override void Flush(){}public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();public override void SetLength(long value)=>throw new NotSupportedException();public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
}
