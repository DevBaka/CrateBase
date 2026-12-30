namespace Cratebase.Server;
public sealed partial class CollaborationClient
{
    private async Task<(string Address,CollabCatalog Catalog)> ProbeInvitationAsync(CollabConnection peer,string[] addresses,CancellationToken ct)
    {
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct);using var slots=new SemaphoreSlim(3,3);
        async Task<(string,CollabCatalog)> Probe(string address)
        {
            await slots.WaitAsync(stop.Token);try
            {
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);timeout.CancelAfter(TimeSpan.FromSeconds(address.StartsWith("cratebase+peer:",StringComparison.Ordinal)?30:4));
                return(address,await CatalogAsync(peer with{Address=address,AlternateAddress=null,Addresses=null},timeout.Token));
            }
            finally{slots.Release();}
        }
        var tasks=addresses.Select(Probe).ToList();var remaining=tasks.ToList();Exception? last=null;
        try
        {
            while(remaining.Count>0)
            {
                var next=await Task.WhenAny(remaining);remaining.Remove(next);
                try{return await next;}catch(Exception ex) when(ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException){last=ex;ct.ThrowIfCancellationRequested();}
            }
        }
        finally{stop.Cancel();try{await Task.WhenAll(tasks);}catch(Exception){}}
        if(addresses.Length==1&&last is UnauthorizedAccessException)throw last;
        if(addresses.All(a=>a.StartsWith("http",StringComparison.OrdinalIgnoreCase)))throw new HttpRequestException("Host oder freigebender PC ist nicht erreichbar. Beide Apps geöffnet lassen, den vollständigen Freigabelink und die erreichbare Hostadresse prüfen. Beim Host-Rückkanal benötigt der zweite PC keine eigene Portfreigabe.",last);
        throw new HttpRequestException("Freund nicht erreichbar. Beide PCs müssen Cratebase geöffnet haben. Internetverbindung und Firewall prüfen oder einen neuen Link erstellen. Bei restriktiven Netzen ist gegebenenfalls ein TURN-Relay nötig; LAN/VPN bleibt als Alternative möglich.",last);
    }
}
