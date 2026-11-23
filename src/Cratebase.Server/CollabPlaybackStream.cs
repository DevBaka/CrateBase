namespace Cratebase.Server;

/// <summary>Bounded blocking reads for VLC callbacks; disconnect becomes EOF.</summary>
public sealed class CollabPlaybackStream(Stream inner,CancellationToken lifetime,long length=long.MaxValue) : Stream
{
    private long position;
    public override bool CanRead=>true;
    public override bool CanSeek=>false;
    public override bool CanWrite=>false;
    public override long Length=>length;
    public override long Position{get=>position;set=>throw new NotSupportedException();}
    public override int Read(byte[] buffer,int offset,int count)
    {
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime);timeout.CancelAfter(TimeSpan.FromSeconds(20));
            var read=inner.ReadAsync(buffer.AsMemory(offset,count),timeout.Token).AsTask().GetAwaiter().GetResult();position+=read;return read;
        }
        catch(OperationCanceledException){return 0;}catch(IOException){return 0;}catch(ObjectDisposedException){return 0;}
    }
    public override void Flush(){}
    public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
    public override void SetLength(long value)=>throw new NotSupportedException();
    public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
    protected override void Dispose(bool disposing){if(disposing)inner.Dispose();base.Dispose(disposing);}
}
