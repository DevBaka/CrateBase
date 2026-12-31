using System.Diagnostics;

namespace Cratebase.Server;

public sealed record PeerTransferLimits(int UploadKiB=64,int DownloadKiB=128,bool AutomaticCopies=true)
{
    public void Validate(){if(UploadKiB is <16 or >65536||DownloadKiB is <16 or >65536)throw new ArgumentException("Für Hintergrunddaten sind 16 bis 65536 KiB/s erlaubt. Audiostreams werden separat priorisiert.");}
}
internal sealed class TransferPacer(Func<int> rate)
{
    private readonly object gate=new();private double next;
    public async ValueTask Wait(int bytes,CancellationToken ct)
    {
        double delay;lock(gate){var now=Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;var start=Math.Max(now,next);next=start+bytes/(rate()*1024d);delay=start-now;}
        if(delay>0)await Task.Delay(TimeSpan.FromSeconds(delay),ct);
    }
}
internal sealed class PacedStream(Stream inner,TransferPacer budget,bool writing=false,Action? disposed=null):Stream
{
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken ct=default){var count=await inner.ReadAsync(buffer[..Math.Min(buffer.Length,16384)],ct);if(count>0)await budget.Wait(count,ct);return count;}
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,CancellationToken ct=default){while(buffer.Length>0){var count=Math.Min(buffer.Length,16384);await budget.Wait(count,ct);await inner.WriteAsync(buffer[..count],ct);buffer=buffer[count..];}}
    public override Task<int> ReadAsync(byte[] b,int o,int n,CancellationToken ct)=>ReadAsync(b.AsMemory(o,n),ct).AsTask();
    public override Task WriteAsync(byte[] b,int o,int n,CancellationToken ct)=>WriteAsync(b.AsMemory(o,n),ct).AsTask();
    public override int Read(byte[] b,int o,int n)=>ReadAsync(b.AsMemory(o,n)).AsTask().GetAwaiter().GetResult();
    public override void Write(byte[] b,int o,int n)=>WriteAsync(b.AsMemory(o,n)).AsTask().GetAwaiter().GetResult();
    public override bool CanRead=>inner.CanRead;public override bool CanWrite=>inner.CanWrite;public override bool CanSeek=>inner.CanSeek;
    public override long Length=>inner.Length;public override long Position{get=>inner.Position;set=>inner.Position=value;}
    public override long Seek(long o,SeekOrigin origin)=>inner.Seek(o,origin);public override void SetLength(long n)=>inner.SetLength(n);public override void Flush()=>inner.Flush();public override Task FlushAsync(CancellationToken ct)=>inner.FlushAsync(ct);
    protected override void Dispose(bool disposing){if(disposing&&!writing){inner.Dispose();disposed?.Invoke();}base.Dispose(disposing);}
}
public sealed partial class Collaboration
{
    private PeerTransferLimits liveTransferLimits=new();
    private TransferPacer? uploadBudget,downloadBudget;
    internal TransferPacer UploadBudget=>LazyInitializer.EnsureInitialized(ref uploadBudget,()=>new(()=>liveTransferLimits.UploadKiB));
    internal TransferPacer DownloadBudget=>LazyInitializer.EnsureInitialized(ref downloadBudget,()=>new(()=>liveTransferLimits.DownloadKiB));
    public async Task SetTransferLimitsAsync(PeerTransferLimits limits,CancellationToken ct=default){limits.Validate();await ChangeAsync(s=>s.TransferLimits=limits,ct);liveTransferLimits=limits;}
    internal void LoadTransferLimits(CollabState current){current.TransferLimits.Validate();liveTransferLimits=current.TransferLimits;}
}
public sealed partial class CollaborationClient
{
    private readonly AsyncLocal<int> backgroundTransfer=new();
    internal IDisposable BackgroundTransfers(){backgroundTransfer.Value++;return new BackgroundLease(()=>backgroundTransfer.Value--);}
    private sealed class BackgroundLease(Action end):IDisposable{public void Dispose()=>end();}
    private async Task<HttpResponseMessage> PaceResponse(HttpResponseMessage response,CancellationToken ct)
    {
        if(backgroundTransfer.Value==0)return response;
        var original=response.Content;var stream=await original.ReadAsStreamAsync(ct);
        var content=new StreamContent(new PacedStream(stream,store.DownloadBudget,disposed:original.Dispose));
        foreach(var header in original.Headers)content.Headers.TryAddWithoutValidation(header.Key,header.Value);
        response.Content=content;return response;
    }
}
