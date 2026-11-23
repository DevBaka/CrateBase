using Microsoft.AspNetCore.Http;
namespace Cratebase.Server;

public sealed partial class LibraryServer
{
    private CollabRelayAgent? relay;
    private ServerSettings? activeSettings;
    public string RelayStatus=>relay?.Status??"Ausgeschaltet";
    public string RelayAddress {get;private set;}="";
    public async Task ConfigureRelayAsync(CollabRelaySettings settings,CancellationToken ct=default)
    {
        if(Collaboration==null)throw new InvalidOperationException("Collab-Verwaltung fehlt.");
        if(settings.Enabled&&!IsRunning)throw new InvalidOperationException("Zuerst den Cratebase-Server starten (localhost genügt). ");
        if(settings.Enabled)
        {
            var next=new CollabRelayAgent(settings,ServeRelayAsync);
            try{next.Start();}catch{await next.DisposeAsync();throw;}
            if(relay!=null)await relay.DisposeAsync();relay=next;RelayAddress=CollabRelayAgent.ShareAddress(settings);
        }
        else {if(relay!=null)await relay.DisposeAsync();relay=null;RelayAddress="";}
        await Collaboration.ChangeAsync(s=>s.Relay=settings,ct);
    }
    private async Task ServeRelayAsync(CollabRelayRequest request,Stream output,Action<CollabRelayResponse> headers,CancellationToken ct)
    {
        var app=_app??directSharing;var settings=activeSettings??new ServerSettings();var context=new DefaultHttpContext();context.RequestAborted=ct;
        if(app!=null)context.RequestServices=app.Services;
        context.Request.Method=request.Method;context.Request.Path=request.Path;context.Request.QueryString=new(request.Query);
        context.Request.Protocol="HTTP/1.1";context.Request.Scheme="https";context.Request.Host=new("collab-relay");
        context.Request.Body=new MemoryStream(request.Body,false);context.Request.ContentLength=request.Body.Length;
        if(request.Method=="POST")context.Request.ContentType="application/json";
        foreach(var name in new[]{"Authorization","If-Match","Range","X-Cratebase-Operation","X-Cratebase-Request"})if(request.Headers.TryGetValue(name,out var value))context.Request.Headers[name]=value;
        var sent=false;
        void Start()
        {
            if(sent)return;sent=true;
            headers(new(context.Response.StatusCode,context.Response.Headers.Where(h=>CollabRelayHub.ResponseHeaders.Contains(h.Key,StringComparer.OrdinalIgnoreCase)).ToDictionary(h=>h.Key,h=>h.Value.ToString())));
        }
        context.Response.Body=new HeaderStream(output,Start);context.Response.Headers.CacheControl="no-store";
        try
        {
            if(app==null||settings==null||Collaboration==null){context.Response.StatusCode=503;return;}
            await Collaboration.HandleAsync(context,_cache,settings,async token=>(revision!=null?await revision.ReadAsync(token):Interlocked.Read(ref _revision)).ToString(System.Globalization.CultureInfo.InvariantCulture),()=>Notify());
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception ex)
        {
            if(sent)throw;
            context.Response.StatusCode=ex switch{Cratebase.Core.Models.SharedEditConflictException=>409,ArgumentException=>400,UnauthorizedAccessException=>403,KeyNotFoundException or FileNotFoundException or DirectoryNotFoundException=>404,_=>503};
            await context.Response.WriteAsJsonAsync(new{error="Collab-Aktion nicht möglich. Quelle, Rechte oder Änderungsstand prüfen."},ct);
        }
        finally{Start();}
    }
    private sealed class HeaderStream(Stream inner,Action start):Stream
    {
        public override bool CanRead=>false;public override bool CanWrite=>true;public override bool CanSeek=>false;
        public override long Length=>throw new NotSupportedException();public override long Position{get=>throw new NotSupportedException();set=>throw new NotSupportedException();}
        public override void Flush(){start();inner.Flush();}
        public override Task FlushAsync(CancellationToken ct){start();return inner.FlushAsync(ct);}
        public override void Write(byte[] value,int offset,int count){start();inner.Write(value,offset,count);}
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> value,CancellationToken ct=default){start();return inner.WriteAsync(value,ct);}
        public override Task WriteAsync(byte[] value,int offset,int count,CancellationToken ct){start();return inner.WriteAsync(value,offset,count,ct);}
        public override int Read(byte[] value,int offset,int count)=>throw new NotSupportedException();public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();public override void SetLength(long value)=>throw new NotSupportedException();
    }
}
