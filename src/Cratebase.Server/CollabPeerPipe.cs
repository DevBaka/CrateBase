using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Threading.Channels;
namespace Cratebase.Server;

/// <summary>Bounded HTTP-over-ordered-datachannel. Credit windows prevent unbounded audio buffering.</summary>
internal sealed class CollabPeerPipe(Func<byte[],CancellationToken,Task> send,Func<CollabRelayRequest,Stream,Action<CollabRelayResponse>,CancellationToken,Task>? serve):IDisposable
{
    private readonly CancellationTokenSource stop=new();
    private readonly ConcurrentDictionary<Guid,Pending> responses=new();
    private readonly ConcurrentDictionary<Guid,Incoming> requests=new();
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    private sealed record Request(string Method,string Path,string Query,Dictionary<string,string> Headers);
    private sealed class Pending
    {
        public TaskCompletionSource<CollabRelayResponse> Header=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Channel<byte[]> Data=Channel.CreateBounded<byte[]>(new BoundedChannelOptions(16){SingleReader=true,SingleWriter=true});
    }
    private sealed class Incoming(Request header,CancellationToken stop):IDisposable
    {
        public Request Header=header;public MemoryStream Body=new();public SemaphoreSlim Credits=new(16,16);public CancellationTokenSource Cancel=CancellationTokenSource.CreateLinkedTokenSource(stop);public int Started;
        public void Dispose(){Cancel.Cancel();Body.Dispose();Cancel.Dispose();Credits.Dispose();}
    }
    private Task Packet(byte type,Guid id,ReadOnlyMemory<byte> body,CancellationToken ct)
    {if(body.Length>16384)throw new IOException("P2P-Block zu groß.");var bytes=new byte[17+body.Length];bytes[0]=type;id.TryWriteBytes(bytes.AsSpan(1,16));body.CopyTo(bytes.AsMemory(17));return send(bytes,ct);}
    public async Task<HttpResponseMessage> RequestAsync(HttpRequestMessage message,CancellationToken ct)
    {
        if(responses.Count>=16)throw new HttpRequestException("Zu viele gleichzeitige P2P-Anfragen.");
        var id=Guid.NewGuid();var pending=new Pending();if(!responses.TryAdd(id,pending))throw new IOException();
        try
        {
            var uri=message.RequestUri!;if(message.Method!=HttpMethod.Post||!uri.AbsolutePath.StartsWith("/api/collab/v1/sealed/",StringComparison.Ordinal))throw new UnauthorizedAccessException();
            var body=message.Content==null?[]:await message.Content.ReadAsByteArrayAsync(ct);if(body.Length>65536)throw new IOException("P2P-Anfrage zu groß.");
            var headers=new Dictionary<string,string>();if(message.Headers.TryGetValues("X-Cratebase-Request",out var values))headers["X-Cratebase-Request"]=values.Single();
            await Packet(1,id,JsonSerializer.SerializeToUtf8Bytes(new Request("POST",uri.AbsolutePath,uri.Query,headers),Json),ct);
            for(var offset=0;offset<body.Length;offset+=16384)await Packet(2,id,body.AsMemory(offset,Math.Min(16384,body.Length-offset)),ct);
            await Packet(3,id,ReadOnlyMemory<byte>.Empty,ct);
            var header=await pending.Header.Task.WaitAsync(ct);
            var response=new HttpResponseMessage((HttpStatusCode)header.Status){Content=new StreamContent(new ResponseStream(this,id,pending,stop.Token))};
            foreach(var (name,value) in header.Headers)if(!response.Headers.TryAddWithoutValidation(name,value))response.Content.Headers.TryAddWithoutValidation(name,value);
            return response;
        }
        catch{Remove(id);throw;}
    }
    public void Receive(byte[] packet)
    {
        if(packet.Length is <17 or >16401){Dispose();return;}var type=packet[0];var id=new Guid(packet.AsSpan(1,16));var body=packet.AsMemory(17);
        try
        {
            if(type==1)
            {
                if(serve==null||requests.Count>=16)return;
                var header=JsonSerializer.Deserialize<Request>(body.Span,Json)??throw new IOException();
                if(header.Method!="POST"||!header.Path.StartsWith("/api/collab/v1/sealed/",StringComparison.Ordinal)||header.Headers.Count>1)throw new IOException("Ungültige P2P-Anfrage.");
                if(!requests.TryAdd(id,new Incoming(header,stop.Token)))throw new IOException();
            }
            else if(type==2&&requests.TryGetValue(id,out var request)&&request.Started==0)
            {if(request.Body.Length+body.Length>65536)throw new IOException();request.Body.Write(body.Span);}
            else if(type==3&&requests.TryGetValue(id,out request)&&Interlocked.Exchange(ref request.Started,1)==0)_=Task.Run(()=>Serve(id,request));
            else if(type==4&&responses.TryGetValue(id,out var response))response.Header.TrySetResult(JsonSerializer.Deserialize<CollabRelayResponse>(body.Span,Json)??throw new IOException());
            else if(type==5&&responses.TryGetValue(id,out response)){if(!response.Data.Writer.TryWrite(body.ToArray()))throw new IOException("P2P-Fenster überschritten.");}
            else if(type==6&&responses.TryGetValue(id,out response))response.Data.Writer.TryComplete();
            else if(type==9&&responses.TryGetValue(id,out response)){var error=new IOException("P2P-Übertragung unterbrochen.");response.Header.TrySetException(error);response.Data.Writer.TryComplete(error);}
            else if(type==7&&requests.TryGetValue(id,out request))request.Cancel.Cancel();
            else if(type==8&&requests.TryGetValue(id,out request))request.Credits.Release();
        }
        catch(Exception ex) when(ex is IOException or JsonException or ArgumentException or SemaphoreFullException or ObjectDisposedException){Dispose();}
    }
    private async Task Serve(Guid id,Incoming request)
    {
        var ct=request.Cancel.Token;var headers=false;
        try
        {
            var metadata=new TaskCompletionSource<CollabRelayResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            var pipe=new System.IO.Pipelines.Pipe(new(pauseWriterThreshold:65536,resumeWriterThreshold:32768));
            async Task Produce()
            {
                Exception? failure=null;
                try{await serve!(new(id,"POST",request.Header.Path,request.Header.Query,request.Header.Headers,request.Body.ToArray()),pipe.Writer.AsStream(true),h=>metadata.TrySetResult(h),ct);}
                catch(Exception ex){failure=ex;metadata.TrySetException(ex);}
                finally{await pipe.Writer.CompleteAsync(failure);}
            }
            var produce=Task.Run(Produce);try
            {
                var head=await metadata.Task.WaitAsync(ct);await Packet(4,id,JsonSerializer.SerializeToUtf8Bytes(head,Json),ct);headers=true;
                await using var input=pipe.Reader.AsStream(true);var buffer=new byte[16384];int count;
                while((count=await input.ReadAsync(buffer,ct))>0){await request.Credits.WaitAsync(ct);await Packet(5,id,buffer.AsMemory(0,count),ct);}
                await produce;await Packet(6,id,ReadOnlyMemory<byte>.Empty,ct);
            }
            finally{request.Cancel.Cancel();await pipe.Reader.CompleteAsync();try{await produce;}catch(Exception){}}
        }
        catch(Exception)
        {if(!stop.IsCancellationRequested)try{if(headers)await Packet(9,id,ReadOnlyMemory<byte>.Empty,stop.Token);else{await Packet(4,id,JsonSerializer.SerializeToUtf8Bytes(new CollabRelayResponse(503,[]),Json),stop.Token);await Packet(6,id,ReadOnlyMemory<byte>.Empty,stop.Token);}}catch(Exception){}}
        finally{requests.TryRemove(id,out _);request.Dispose();}
    }
    private void Remove(Guid id)
    {
        if(responses.TryRemove(id,out var response)){response.Data.Writer.TryComplete(new IOException("P2P-Anfrage beendet."));response.Header.TrySetException(new IOException("P2P-Verbindung beendet."));}
        if(!stop.IsCancellationRequested)_=Packet(7,id,ReadOnlyMemory<byte>.Empty,stop.Token).ContinueWith(_=>{},TaskScheduler.Default);
    }
    private sealed class ResponseStream(CollabPeerPipe owner,Guid id,Pending pending,CancellationToken stop):Stream
    {
        private byte[] buffer=[];private int offset;private bool finished;
        public override async ValueTask<int> ReadAsync(Memory<byte> target,CancellationToken ct=default)
        {
            if(target.Length==0||finished)return 0;using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct,stop);
            if(offset==buffer.Length)
            {
                if(!await pending.Data.Reader.WaitToReadAsync(linked.Token)){finished=true;owner.responses.TryRemove(id,out _);return 0;}
                buffer=await pending.Data.Reader.ReadAsync(linked.Token);offset=0;
            }
            var count=Math.Min(target.Length,buffer.Length-offset);buffer.AsMemory(offset,count).CopyTo(target);offset+=count;
            if(offset==buffer.Length)await owner.Packet(8,id,ReadOnlyMemory<byte>.Empty,linked.Token);return count;
        }
        public override int Read(byte[] b,int o,int n)=>ReadAsync(b.AsMemory(o,n)).AsTask().GetAwaiter().GetResult();
        public override Task<int> ReadAsync(byte[] b,int o,int n,CancellationToken ct)=>ReadAsync(b.AsMemory(o,n),ct).AsTask();
        protected override void Dispose(bool disposing){if(disposing&&!finished){finished=true;owner.Remove(id);}base.Dispose(disposing);}
        public override bool CanRead=>true;public override bool CanSeek=>false;public override bool CanWrite=>false;public override long Length=>throw new NotSupportedException();public override long Position{get=>throw new NotSupportedException();set=>throw new NotSupportedException();}
        public override void Flush(){}public override void Write(byte[] b,int o,int n)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long v)=>throw new NotSupportedException();
    }
    public void Dispose()
    {
        if(stop.IsCancellationRequested)return;stop.Cancel();foreach(var id in responses.Keys)Remove(id);foreach(var request in requests.Values)try{request.Cancel.Cancel();}catch(ObjectDisposedException){}
    }
}
