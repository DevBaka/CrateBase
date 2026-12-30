using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
namespace Cratebase.Server;

public sealed record CollabRelayRequest(Guid Id,string Method,string Path,string Query,Dictionary<string,string> Headers,byte[] Body);
public sealed record CollabRelayResponse(int Status,Dictionary<string,string> Headers);

/// <summary>Trusted, self-hosted HTTPS relay. Only collection API requests are routed.</summary>
public sealed class CollabRelayHub(IReadOnlyDictionary<Guid,string> deviceKeys)
{
    private sealed class Device
    {
        public Channel<Pending> Queue {get;}=Channel.CreateBounded<Pending>(32);
        public DateTime LastSeen=DateTime.MinValue;
    }
    private sealed class Pending(Guid device,CollabRelayRequest request,HttpContext context)
    {
        public Guid Device {get;}=device;public CollabRelayRequest Request {get;}=request;public HttpContext Context {get;}=context;
        public TaskCompletionSource<bool> Headers {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Done {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Claimed,Replied;
    }
    private readonly ConcurrentDictionary<Guid,Device> devices=new();
    private readonly ConcurrentDictionary<Guid,Pending> pending=new();
    private static readonly string[] RequestHeaders=["Authorization","If-Match","Range","X-Cratebase-Operation","X-Cratebase-Request"];
    public static readonly string[] ResponseHeaders=["Content-Type","Content-Length","Content-Range","Accept-Ranges","X-Cratebase-Sha256","ETag","Last-Modified"];
    private bool Authenticate(Guid id,HttpContext context)
    {
        var supplied=context.Request.Headers.Authorization.ToString();
        return deviceKeys.TryGetValue(id,out var key)&&key.Length>=64&&supplied.StartsWith("Bearer ",StringComparison.Ordinal)&&CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(supplied[7..])),SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    }
    public void Map(WebApplication app)
    {
        app.MapPost("/relay/v1/{device:guid}/ready",(Guid device,HttpContext context)=>
        {
            if(!Authenticate(device,context))return Results.Unauthorized();
            devices.GetOrAdd(device,_=>new()).LastSeen=DateTime.UtcNow;return Results.NoContent();
        });
        app.MapPost("/relay/v1/{device:guid}/poll",async(Guid device,HttpContext context)=>
        {
            if(!Authenticate(device,context)){context.Response.StatusCode=401;return;}
            var host=devices.GetOrAdd(device,_=>new());host.LastSeen=DateTime.UtcNow;
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);timeout.CancelAfter(TimeSpan.FromSeconds(20));
            try
            {
                while(true)
                {
                    var next=await host.Queue.Reader.ReadAsync(timeout.Token);
                    if(!pending.ContainsKey(next.Request.Id)||next.Context.RequestAborted.IsCancellationRequested)continue;
                    if(Interlocked.Exchange(ref next.Claimed,1)!=0)continue;
                    await context.Response.WriteAsJsonAsync(next.Request,timeout.Token);return;
                }
            }
            catch(OperationCanceledException) when(!context.RequestAborted.IsCancellationRequested){context.Response.StatusCode=204;}
        });
        app.MapPost("/relay/v1/{device:guid}/reply/{id:guid}",async(Guid device,Guid id,HttpContext context)=>
        {
            if(!Authenticate(device,context)){context.Response.StatusCode=401;return;}
            // The desktop API's normal 64 KiB JSON limit must not truncate an
            // authenticated audio reply uploaded through the outbound tunnel.
            var bodyLimit=context.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if(bodyLimit is {IsReadOnly:false})bodyLimit.MaxRequestBodySize=20L*1024*1024*1024;
            if(!pending.TryGetValue(id,out var work)||work.Device!=device||Interlocked.Exchange(ref work.Replied,1)!=0){context.Response.StatusCode=410;return;}
            using var cancel=CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted,work.Context.RequestAborted);
            try
            {
                var encoded=context.Request.Headers["X-Cratebase-Response"].ToString();if(encoded.Length>16384)throw new InvalidDataException();
                var header=JsonSerializer.Deserialize<CollabRelayResponse>(Convert.FromBase64String(encoded))??throw new InvalidDataException();
                if(header.Status is <200 or >599||header.Headers.Count>16)throw new InvalidDataException();
                work.Context.Response.StatusCode=header.Status;work.Context.Response.Headers.CacheControl="no-store";
                foreach(var pair in header.Headers)if(ResponseHeaders.Contains(pair.Key,StringComparer.OrdinalIgnoreCase))work.Context.Response.Headers[pair.Key]=pair.Value;
                work.Headers.TrySetResult(true);var buffer=new byte[65536];long bytes=0;int read;
                while((read=await context.Request.Body.ReadAsync(buffer,cancel.Token))>0)
                {bytes+=read;if(bytes>20L*1024*1024*1024)throw new InvalidDataException();await work.Context.Response.Body.WriteAsync(buffer.AsMemory(0,read),cancel.Token);}
                await work.Context.Response.Body.FlushAsync(cancel.Token);work.Done.TrySetResult(true);context.Response.StatusCode=204;
            }
            catch(Exception ex)
            {work.Headers.TrySetException(ex);work.Done.TrySetException(ex);if(work.Context.Response.HasStarted)work.Context.Abort();else work.Context.Response.StatusCode=502;context.Response.StatusCode=502;}
        });
        app.MapMethods("/share/{device:guid}/{**path}",["GET","POST"],async(Guid device,string? path,HttpContext context)=>
        {
            context.Response.Headers.CacheControl="no-store";
            if(path==null||!path.StartsWith("api/collab/v1/",StringComparison.Ordinal)){context.Response.StatusCode=404;return;}
            if(!deviceKeys.ContainsKey(device)||!devices.TryGetValue(device,out var host)||host.LastSeen<DateTime.UtcNow.AddSeconds(-60)){context.Response.StatusCode=503;return;}
            if(pending.Count>=256){context.Response.StatusCode=429;return;}
            if(context.Request.ContentLength>65536){context.Response.StatusCode=413;return;}
            using var body=new MemoryStream();var buffer=new byte[8192];int read;
            while((read=await context.Request.Body.ReadAsync(buffer,context.RequestAborted))>0){if(body.Length+read>65536){context.Response.StatusCode=413;return;}body.Write(buffer,0,read);}
            var headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var name in RequestHeaders)if(context.Request.Headers.TryGetValue(name,out var value)){if(value.ToString().Length>4096){context.Response.StatusCode=400;return;}headers[name]=value.ToString();}
            var request=new CollabRelayRequest(Guid.NewGuid(),context.Request.Method,"/"+path,context.Request.QueryString.Value??"",headers,body.ToArray());
            var work=new Pending(device,request,context);pending[request.Id]=work;
            try
            {
                if(!host.Queue.Writer.TryWrite(work)){context.Response.StatusCode=429;return;}
                await work.Headers.Task.WaitAsync(TimeSpan.FromSeconds(60),context.RequestAborted);await work.Done.Task.WaitAsync(context.RequestAborted);
            }
            catch(Exception) when(!context.RequestAborted.IsCancellationRequested)
            {if(context.Response.HasStarted)context.Abort();else context.Response.StatusCode=503;}
            finally{pending.TryRemove(request.Id,out _);}
        });
    }
}
