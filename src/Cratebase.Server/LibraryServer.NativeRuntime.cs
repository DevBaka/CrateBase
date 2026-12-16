using System.Text.Json;
namespace Cratebase.Server;

public sealed partial class LibraryServer
{
    private readonly SemaphoreSlim nativeStartupGate=new(1,1);
    /// <summary>Desktop room clients need a local audio/control runtime, not a public web host.</summary>
    public async Task EnsureNativeClientAsync(CancellationToken ct=default)
    {
        if(IsRunning)return;
        await nativeStartupGate.WaitAsync(ct);
        try
        {
            if(IsRunning)return;
            var settings=JsonSerializer.Deserialize<ServerSettings>(collaborationState==null?"{}":await collaborationState.ReadAsync("mobile-server-v1",ct)??"{}")??new();
            // Do not publish a second public room or require a free configured host port.
            settings.Port=0;settings.AllowLan=false;settings.WebEnabled=false;
            settings.WebPublicAddress="";settings.WebBehindLocalHttpsProxy=false;
            settings.CertificatePath="";settings.CertificatePassword="";
            await StartCoreAsync(settings,ct,clientRuntime:true);
        }
        finally{nativeStartupGate.Release();}
    }
}
