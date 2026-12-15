using System.Net;
using Cratebase.Core.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
namespace Cratebase.Server;
public sealed partial class LibraryServer
{
    private WebApplication? directSharing;
    private readonly SemaphoreSlim sharingGate=new(1,1);
    public async Task<CollabHostInfo> PrepareSharingAsync(CancellationToken ct=default)
    {
        if(Collaboration==null)throw new InvalidOperationException("Collab ist nicht verfügbar.");
        await sharingGate.WaitAsync(ct);
        try
        {
            var state=await Collaboration.ReadAsync(ct);var port=state.DirectSharingPort;
            if(port is <1024 or >65535)throw new ArgumentException("Ungültiger Freigabeport.");
            if(directSharing==null)
            {
                var builder=WebApplication.CreateSlimBuilder(new WebApplicationOptions{Args=[],ApplicationName=typeof(LibraryServer).Assembly.FullName});builder.Logging.ClearProviders();
                builder.WebHost.ConfigureKestrel(k=>{k.Limits.MaxRequestBodySize=65536;k.Limits.MaxConcurrentConnections=64;k.Listen(IPAddress.IPv6Any,port);});
                var app=builder.Build();var settings=new ServerSettings{Port=port};
                // This listener deliberately exposes only protected Collab envelopes, never owner/mobile APIs.
                app.Run(async context=>
                {
                    context.Response.Headers.CacheControl="no-store";context.Response.Headers.XContentTypeOptions="nosniff";
                    if(!context.Request.Path.StartsWithSegments("/api/collab/v1/sealed")){context.Response.StatusCode=404;return;}
                    try{await Collaboration.HandleAsync(context,_cache,settings,async token=>(revision!=null?await revision.ReadAsync(token):Interlocked.Read(ref _revision)).ToString(System.Globalization.CultureInfo.InvariantCulture),()=>Notify());}
                    catch(OperationCanceledException) when(context.RequestAborted.IsCancellationRequested){}
                    catch(Exception){if(context.Response.HasStarted)context.Abort();else context.Response.StatusCode=503;}
                });
                try{await app.StartAsync(ct);directSharing=app;}
                catch{await app.DisposeAsync();throw new InvalidOperationException($"Freigabe konnte auf Port {port} nicht starten. Eventuell verwendet ein anderes Programm diesen Port.");}
            }
            if(!state.DirectSharingEnabled)await Collaboration.ChangeAsync(s=>s.DirectSharingEnabled=true,ct);
            Collaboration.InternetHandler=ServeInternetAsync;var addresses=CollabPairing.LocalAddresses(port);
            // Participant offers must advertise their outbound tunnel too, not only
            // LAN/P2P routes which can be unreachable behind the participant's NAT.
            if(relay!=null&&!string.IsNullOrWhiteSpace(RelayAddress))addresses=new[]{RelayAddress}.Concat(addresses).Distinct().Take(16).ToArray();
            if(state.InternetEnabled){var internet=await Collaboration.GetInternetAsync(ct);addresses=new[]{internet.Address}.Concat(addresses).ToArray();}
            return new(port,addresses);
        }
        finally{sharingGate.Release();}
    }
    public async Task StopSharingAsync(CancellationToken ct=default)
    {
        await sharingGate.WaitAsync(ct);try
        {
            if(Collaboration!=null)await Collaboration.ChangeAsync(s=>s.DirectSharingEnabled=false,ct);
            if(Collaboration!=null)await Collaboration.StopInternetAsync();
            if(directSharing!=null){await directSharing.StopAsync(ct);await directSharing.DisposeAsync();directSharing=null;}
        }
        finally{sharingGate.Release();}
    }
    private async Task DisposeSharingAsync()
    {if(directSharing!=null){await directSharing.StopAsync();await directSharing.DisposeAsync();directSharing=null;}}
    private async Task ServeInternetAsync(CollabRelayRequest request,Stream output,Action<CollabRelayResponse> headers,CancellationToken ct)
    {
        if(Collaboration==null||!(await Collaboration.ReadAsync(ct)).DirectSharingEnabled){headers(new(503,[]));return;}
        if(request.Method!="POST"||!request.Path.StartsWith("/api/collab/v1/sealed/",StringComparison.Ordinal)){headers(new(404,[]));return;}
        await ServeRelayAsync(request,output,headers,ct);
    }
}
