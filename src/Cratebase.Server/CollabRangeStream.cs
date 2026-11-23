namespace Cratebase.Server;

/// <summary>Seekable, bounded-memory MP3 access; seeking opens an authenticated range request.</summary>
public sealed class CollabRangeStream:Stream
{
    private readonly Func<long,CancellationToken,Task<HttpResponseMessage>> open;private readonly CancellationToken lifetime;
    private HttpResponseMessage response;private Stream input;private long position;private readonly long length;private bool disposed;
    private CollabRangeStream(Func<long,CancellationToken,Task<HttpResponseMessage>> open,CancellationToken lifetime,HttpResponseMessage response,Stream input,long length)
    {this.open=open;this.lifetime=lifetime;this.response=response;this.input=input;this.length=length;}
    public static async Task<CollabRangeStream> OpenAsync(CollaborationClient client,CollabConnection peer,long track,int bitrate,CancellationToken lifetime)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime);timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var response=await client.StreamAsync(peer,track,bitrate,timeout.Token);
        try{var length=response.Content.Headers.ContentLength??throw new IOException("Stream-Länge fehlt.");return new((offset,ct)=>client.StreamRangeAsync(peer,track,bitrate,offset,ct),lifetime,response,await response.Content.ReadAsStreamAsync(timeout.Token),length);}
        catch{response.Dispose();throw;}
    }
    public override int Read(byte[] buffer,int offset,int count)
    {
        if(disposed||position>=length)return 0;
        try{using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime);timeout.CancelAfter(TimeSpan.FromSeconds(15));var n=input.ReadAsync(buffer.AsMemory(offset,(int)Math.Min(count,length-position)),timeout.Token).AsTask().GetAwaiter().GetResult();position+=n;return n;}
        catch(Exception ex) when(ex is IOException or OperationCanceledException or ObjectDisposedException){return 0;}
    }
    public override long Seek(long offset,SeekOrigin origin)
    {
        var target=origin switch{SeekOrigin.Begin=>offset,SeekOrigin.Current=>position+offset,SeekOrigin.End=>length+offset,_=>throw new ArgumentException()};
        if(disposed||target<0||target>length)throw new IOException("Ungültige Stream-Position.");if(target==position)return position;
        if(target==length){position=length;return position;}
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime);timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var next=open(target,timeout.Token).GetAwaiter().GetResult();
        try
        {
            if(next.StatusCode!=System.Net.HttpStatusCode.PartialContent||next.Content.Headers.ContentRange?.From!=target||next.Content.Headers.ContentRange?.Length!=length)throw new IOException("Peer unterstützt keinen sicheren Positionswechsel.");
            var stream=next.Content.ReadAsStream(timeout.Token);input.Dispose();response.Dispose();input=stream;response=next;position=target;return position;
        }
        catch{next.Dispose();throw;}
    }
    protected override void Dispose(bool disposing){if(disposing&&!disposed){disposed=true;response.Dispose();input.Dispose();}base.Dispose(disposing);}
    public override bool CanRead=>!disposed;public override bool CanSeek=>!disposed;public override bool CanWrite=>false;
    public override long Length=>length;public override long Position{get=>position;set=>Seek(value,SeekOrigin.Begin);}
    public override void Flush(){}public override void SetLength(long value)=>throw new NotSupportedException();public override void Write(byte[] b,int o,int n)=>throw new NotSupportedException();
}
