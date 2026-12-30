using System.IO.Pipelines;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
namespace Cratebase.Server;

/// <summary>Outbound-only long polls work behind NAT without local port forwarding.</summary>
public sealed class CollabRelayAgent(CollabRelaySettings settings,Func<CollabRelayRequest,Stream,Action<CollabRelayResponse>,CancellationToken,Task> serve):IAsyncDisposable
{
    private readonly CancellationTokenSource stop=new();
    private readonly HttpClient http=new(new SocketsHttpHandler{AllowAutoRedirect=false,ConnectTimeout=TimeSpan.FromSeconds(15)}){Timeout=Timeout.InfiniteTimeSpan};
    private Task[] workers=[];
    public string Status {get;private set;}="Ausgeschaltet";
    public void Start()
    {
        if(settings.DeviceId==Guid.Empty||settings.DeviceKey.Length<64||settings.Workers is <1 or >8)throw new ArgumentException("Relay-Geräte-ID, Geräteschlüssel und 1–8 Verbindungen erforderlich.");
        _=CollaborationClient.NormalizeAddress(settings.Address,settings.AllowHttp);
        if(workers.Length>0)throw new InvalidOperationException("Relay läuft bereits.");
        Status="Verbinde …";
        workers=Enumerable.Range(0,settings.Workers).Select(_=>Task.Run(Work)).ToArray();
    }
    public static string ShareAddress(CollabRelaySettings settings)=>CollaborationClient.NormalizeAddress(settings.Address,settings.AllowHttp)+"share/"+settings.DeviceId.ToString("N")+"/";
    private HttpRequestMessage Request(string route)
    {
        var request=new HttpRequestMessage(HttpMethod.Post,new Uri(new Uri(CollaborationClient.NormalizeAddress(settings.Address,settings.AllowHttp)),$"relay/v1/{settings.DeviceId:N}/"+route));
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",settings.DeviceKey);return request;
    }
    private async Task Work()
    {
        var announced=false;
        while(!stop.IsCancellationRequested)
        {
            try
            {
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);timeout.CancelAfter(TimeSpan.FromSeconds(35));
                if(!announced){using var hello=Request("ready");using var accepted=await http.SendAsync(hello,timeout.Token);if(accepted.StatusCode!=HttpStatusCode.NotFound)accepted.EnsureSuccessStatusCode();announced=true;Status="Verbunden";}
                using var poll=Request("poll");using var response=await http.SendAsync(poll,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
                if(response.StatusCode==HttpStatusCode.NoContent){Status="Verbunden";continue;}
                response.EnsureSuccessStatusCode();
                if(response.Content.Headers.ContentLength>196608)throw new IOException("Relay-Anfrage zu groß.");
                var work=await response.Content.ReadFromJsonAsync<CollabRelayRequest>(timeout.Token)??throw new IOException("Leere Relay-Anfrage.");
                if(work.Body.Length>65536||!work.Path.StartsWith("/api/collab/v1/",StringComparison.Ordinal)||work.Headers.Count>8)throw new IOException("Ungültige Relay-Anfrage.");
                Status="Verbunden";await Reply(work,stop.Token);
            }
            catch(OperationCanceledException) when(stop.IsCancellationRequested){break;}
            catch(Exception){announced=false;Status="Relay nicht erreichbar oder Gerät nicht zugelassen";try{await Task.Delay(3000,stop.Token);}catch(OperationCanceledException){break;}}
        }
    }
    private async Task Reply(CollabRelayRequest work,CancellationToken ct)
    {
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(ct);var pipe=new Pipe(new PipeOptions(pauseWriterThreshold:131072,resumeWriterThreshold:65536));
        var headers=new TaskCompletionSource<CollabRelayResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var producer=Task.Run(async()=>
        {
            Exception? failure=null;
            try{await serve(work,pipe.Writer.AsStream(leaveOpen:true),h=>headers.TrySetResult(h),cancel.Token);}
            catch(Exception ex){failure=ex;headers.TrySetException(ex);}
            finally{await pipe.Writer.CompleteAsync(failure);}
        },CancellationToken.None);
        try
        {
            var header=await headers.Task.WaitAsync(TimeSpan.FromSeconds(60),cancel.Token);
            using var request=Request("reply/"+work.Id.ToString("N"));
            request.Headers.TryAddWithoutValidation("X-Cratebase-Response",Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(header)));
            request.Content=new StreamContent(pipe.Reader.AsStream(leaveOpen:true));
            using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cancel.Token);response.EnsureSuccessStatusCode();await producer;
        }
        finally{cancel.Cancel();await pipe.Reader.CompleteAsync();try{await producer;}catch(OperationCanceledException){}}
    }
    public async ValueTask DisposeAsync()
    {stop.Cancel();try{await Task.WhenAll(workers);}catch(OperationCanceledException){}http.Dispose();stop.Dispose();Status="Ausgeschaltet";}
}
