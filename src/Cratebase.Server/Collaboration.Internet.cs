namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private readonly SemaphoreSlim internetGate=new(1,1);
    internal Func<CollabRelayRequest,Stream,Action<CollabRelayResponse>,CancellationToken,Task>? InternetHandler;
    internal CollabInternetPeer? Internet;
    public string InternetStatus=>Internet?.Status??"Ausgeschaltet";
    public async Task<CollabInternetPeer> GetInternetAsync(CancellationToken ct=default)
    {
        await internetGate.WaitAsync(ct);try
        {
            var state=await ReadAsync(ct);if(!state.InternetEnabled)throw new InvalidOperationException("Öffentliche Internet-Vermittlung ist deaktiviert.");
            if(Internet==null)
            {
                Internet=new(state.HostId,async(request,output,headers,token)=>
                {if(InternetHandler is {} handler)await handler(request,output,headers,token);else headers(new(503,[]));},state.InternetRelayOnly,state.IceServers);Internet.Start();
            }
            return Internet;
        }
        finally{internetGate.Release();}
    }
    public async Task StopInternetAsync(){await internetGate.WaitAsync();try{if(Internet!=null)await Internet.DisposeAsync();Internet=null;}finally{internetGate.Release();}}
}
