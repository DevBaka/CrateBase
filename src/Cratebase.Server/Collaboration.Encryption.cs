using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
namespace Cratebase.Server;

public sealed partial class Collaboration
{
    private readonly ConcurrentDictionary<Guid,long> receivedRequests=new();
    private async Task HandleEncryptedAsync(HttpContext outer,StreamCache cache,ServerSettings settings,Func<CancellationToken,Task<string>> revision,Action changed)
    {
        var ct=outer.RequestAborted;
        if(!HttpMethods.IsPost(outer.Request.Method)||!Guid.TryParse(outer.Request.Headers["X-Cratebase-Request"],out var id)){outer.Response.StatusCode=400;return;}
        var selector=outer.Request.Path.Value!.Split('/')[^1];
        var grant=(await ReadAsync(ct)).Grants.FirstOrDefault(g=>g.KeyHash==selector&&g.TransportKey!=null&&g.ExpiresUtc>DateTime.UtcNow);
        if(grant==null){outer.Response.StatusCode=401;return;}
        using var body=new MemoryStream();var chunk=new byte[8192];int read;
        while((read=await outer.Request.Body.ReadAsync(chunk,ct))>0){if(body.Length+read>65536){outer.Response.StatusCode=413;return;}body.Write(chunk,0,read);}
        var key=Convert.FromBase64String(grant.TransportKey!);CollabSealedRequest request;
        try{request=JsonSerializer.Deserialize<CollabSealedRequest>(CollabEncryption.Open(key,body.ToArray(),id,-1),CollabEncryption.Json)??throw new IOException();}
        catch(IOException){outer.Response.StatusCode=400;return;}
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if(request.Id!=id||Math.Abs((double)request.UnixTime-now)>120||CollabEncryption.Selector(request.Key)!=selector||request.Method is not("GET" or "POST")||request.Route.StartsWith("sealed",StringComparison.Ordinal)||request.Route.Contains("..")||request.Route.StartsWith('/')){outer.Response.StatusCode=400;return;}
        foreach(var old in receivedRequests.Where(p=>p.Value<now-150))receivedRequests.TryRemove(old.Key,out _);
        if(receivedRequests.Count>=8192){outer.Response.StatusCode=429;return;}
        if(!receivedRequests.TryAdd(id,now)){outer.Response.StatusCode=409;return;}
        var inner=new DefaultHttpContext{RequestServices=outer.RequestServices,RequestAborted=ct};inner.Items["collab-sealed"]=true;
        var parts=request.Route.Split('?',2);inner.Request.Path="/api/collab/v1/"+parts[0];inner.Request.QueryString=parts.Length==2?new("?"+parts[1]):QueryString.Empty;
        inner.Request.Method=request.Method;inner.Request.Protocol="HTTP/1.1";inner.Request.Scheme="https";inner.Request.Host=new("collab-peer");
        inner.Request.Headers.Authorization="Bearer "+request.Key;inner.Request.Body=new MemoryStream(request.Body,false);inner.Request.ContentLength=request.Body.Length;inner.Request.ContentType="application/json";
        if(request.Revision!=null)inner.Request.Headers.IfMatch=request.Revision;if(request.Operation!=null)inner.Request.Headers["X-Cratebase-Operation"]=request.Operation;if(request.Range!=null)inner.Request.Headers.Range=request.Range;
        outer.Response.ContentType="application/x-cratebase-sealed";outer.Response.Headers.CacheControl="no-store";
        var writer=new CollabEncryption.Writer(outer.Response.Body,key,id);var sent=false;
        async Task Start()
        {
            if(sent)return;sent=true;
            var headers=inner.Response.Headers.Where(h=>CollabRelayHub.ResponseHeaders.Contains(h.Key,StringComparer.OrdinalIgnoreCase)).ToDictionary(h=>h.Key,h=>h.Value.ToString());
            await writer.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(new CollabSealedResponse(inner.Response.StatusCode,headers),CollabEncryption.Json),ct);
        }
        inner.Response.Body=new StartStream(writer,Start);
        try{await HandleAsync(inner,cache,settings,revision,changed);}
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception ex)
        {
            if(sent)throw;
            inner.Response.StatusCode=ex switch{Cratebase.Core.Models.SharedEditConflictException=>409,ArgumentException=>400,UnauthorizedAccessException=>403,KeyNotFoundException or FileNotFoundException or DirectoryNotFoundException=>404,_=>503};
        }
        await Start();await writer.FinishAsync(ct);await outer.Response.Body.FlushAsync(ct);
    }
    private sealed class StartStream(Stream inner,Func<Task> start):Stream
    {
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> value,CancellationToken ct=default){await start();await inner.WriteAsync(value,ct);}
        public override void Write(byte[] b,int o,int n)=>WriteAsync(b.AsMemory(o,n)).AsTask().GetAwaiter().GetResult();
        public override Task WriteAsync(byte[] b,int o,int n,CancellationToken ct)=>WriteAsync(b.AsMemory(o,n),ct).AsTask();
        public override bool CanRead=>false;public override bool CanWrite=>true;public override bool CanSeek=>false;
        public override long Length=>throw new NotSupportedException();public override long Position{get=>throw new NotSupportedException();set=>throw new NotSupportedException();}
        public override void Flush(){start().GetAwaiter().GetResult();inner.Flush();}public override async Task FlushAsync(CancellationToken ct){await start();await inner.FlushAsync(ct);}
        public override int Read(byte[] b,int o,int n)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long v)=>throw new NotSupportedException();
    }
}
