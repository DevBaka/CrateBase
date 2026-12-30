using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
namespace Cratebase.Server;

public sealed record ReverseShareLease(Guid DeviceId,Guid GrantId,Guid ClientHostId,string Key,DateTime ExpiresUtc);
public sealed record ReverseShareRegistration(Guid ClientHostId);
public sealed record ReverseShareAccess(Guid DeviceId,string DeviceKey);

public sealed partial class LibraryServer
{
    private readonly ConcurrentDictionary<Guid,string> reverseDeviceKeys=new();
    private CancellationTokenSource? reverseRegistryStop;
    private Task? reverseRegistryTask;
    private async Task MapReverseSharingAsync(WebApplication app,CancellationToken ct)
    {
        if(Collaboration==null)return;
        await Collaboration.InitializeIdentityAsync(ct);
        void Refresh(CollabState current)
        {
            var now=DateTime.UtcNow;var grants=current.Grants.Where(g=>g.ExpiresUtc>now&&g.Rights.Stream&&g.Rights.ListenTogether&&g.Rights.Download).Select(g=>g.Id).ToHashSet();
            var live=current.ReverseShares.Where(l=>l.ExpiresUtc>now&&grants.Contains(l.GrantId)).ToDictionary(l=>l.DeviceId,l=>l.Key);
            foreach(var key in reverseDeviceKeys.Keys.Where(k=>!live.ContainsKey(k)))reverseDeviceKeys.TryRemove(key,out _);
            foreach(var pair in live)reverseDeviceKeys[pair.Key]=pair.Value;
        }
        Collaboration.ReverseRegistryChanged=Refresh;Refresh(await Collaboration.ReadAsync(ct));
        Collaboration.RegisterReverseShare=async(grant,client,token)=>
        {
            if(client==Guid.Empty)throw new ArgumentException("PC-Kennung fehlt.");
            ReverseShareLease? result=null;
            await Collaboration.ChangeAsync(s=>
            {
                s.ReverseShares.RemoveAll(l=>l.ExpiresUtc<=DateTime.UtcNow||!s.Grants.Any(g=>g.Id==l.GrantId));
                result=s.ReverseShares.FirstOrDefault(l=>l.GrantId==grant.Id&&l.ClientHostId==client);
                if(result==null){if(s.ReverseShares.Count>=64)throw new ArgumentException("Zu viele verbundene PCs. Alte Einladungen widerrufen.");result=new(Guid.NewGuid(),grant.Id,client,Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),grant.ExpiresUtc);s.ReverseShares.Add(result);}
            },token);
            return new ReverseShareAccess(result!.DeviceId,result.Key);
        };
        new CollabRelayHub(reverseDeviceKeys).Map(app);
        reverseRegistryStop?.Cancel();reverseRegistryStop=new();var stop=reverseRegistryStop.Token;
        reverseRegistryTask=Task.Run(async()=>{while(!stop.IsCancellationRequested){try{await Task.Delay(10000,stop);Refresh(await Collaboration.ReadAsync(stop));}catch(OperationCanceledException){break;}catch(Exception){reverseDeviceKeys.Clear();}}},stop);
    }
    public async Task<CollabHostInfo> UseReachableHostAsync(CollabConnection peer,CancellationToken ct=default)
    {
        await EnsureNativeClientAsync(ct);var store=Collaboration!;
        if(peer.Cached?.Rights.ListenTogether!=true||peer.Cached?.Rights.Download!=true)throw new ArgumentException("Für beidseitige Freigaben einen PC-Freigabelink mit Hörraum- und Kopierrecht verwenden.");
        using var client=new CollaborationClient(store,tracks,roots,playlists);
        var access=await client.RegisterReverseShareAsync(peer,(await store.ReadAsync(ct)).HostId,ct);
        var endpoint=new Uri(peer.Address);if(endpoint.Scheme is not("http" or "https"))throw new ArgumentException("Eine direkt erreichbare HTTP-/HTTPS-Hostadresse verwenden.");
        var settings=new CollabRelaySettings(true,endpoint.GetLeftPart(UriPartial.Authority)+"/",access.DeviceId,access.DeviceKey,endpoint.Scheme=="http",4);
        await ConfigureRelayAsync(settings,ct);
        // A probe performed by the host during pairing must find an already polling device.
        for(var i=0;i<80&&relay?.Status!="Verbunden";i++){ct.ThrowIfCancellationRequested();await Task.Delay(100,ct);}
        if(relay?.Status!="Verbunden")throw new IOException("Rückkanal zum Host konnte nicht verbunden werden. Host und Client aktualisieren; Freigabelink vom erreichbaren Host verwenden.");
        return new((await store.ReadAsync(ct)).DirectSharingPort,[CollabRelayAgent.ShareAddress(settings)]);
    }
}

public sealed partial class Collaboration
{
    internal Func<CollabGrant,Guid,CancellationToken,Task<ReverseShareAccess>>? RegisterReverseShare;
    private async Task HandleReverseShareAsync(HttpContext context,CollabGrant grant)
    {
        if(!HttpMethods.IsPost(context.Request.Method)||grant.TransportKey==null||!grant.Rights.Stream||!grant.Rights.ListenTogether||!grant.Rights.Download)throw new UnauthorizedAccessException();
        if(RegisterReverseShare==null)throw new IOException("Dieser Host unterstützt noch keine automatische PC-Rückverbindung. Host aktualisieren.");
        var input=await context.Request.ReadFromJsonAsync<ReverseShareRegistration>(context.RequestAborted)??throw new ArgumentException("PC-Kennung fehlt.");
        await context.Response.WriteAsJsonAsync(await RegisterReverseShare(grant,input.ClientHostId,context.RequestAborted),context.RequestAborted);
    }
}
public sealed partial class CollaborationClient
{
    public async Task<ReverseShareAccess> RegisterReverseShareAsync(CollabConnection peer,Guid localHost,CancellationToken ct=default)
    {
        using var result=await Send(peer,"reverse-share",ct,HttpMethod.Post,new ReverseShareRegistration(localHost));
        return await Metadata<ReverseShareAccess>(result,ct);
    }
}
