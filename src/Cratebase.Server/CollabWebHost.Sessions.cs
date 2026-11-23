using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
namespace Cratebase.Server;
internal sealed partial class CollabWebHost
{
    private readonly SemaphoreSlim sessionStorageGate=new(1,1);private bool sessionsLoaded;
    private IDataProtector? sessionProtector;
    private IDataProtector Protector()
    {
        if(sessionProtector!=null)return sessionProtector;
        var dir=Path.Combine(collaboration.WebStateDirectory,"keys");Directory.CreateDirectory(dir);
        var provider=DataProtectionProvider.Create(new DirectoryInfo(dir),builder=>{builder.SetApplicationName("Cratebase.Collab.WebSessions.v1");if(OperatingSystem.IsWindows())builder.ProtectKeysWithDpapi();});
        return sessionProtector=provider.CreateProtector("stored-invitation-sessions");
    }
    private async Task LoadSessions(CancellationToken ct)
    {
        await sessionStorageGate.WaitAsync(ct);try{if(sessionsLoaded)return;sessionsLoaded=true;var path=Path.Combine(collaboration.WebStateDirectory,"sessions.protected");if(!File.Exists(path))return;
        try{var saved=JsonSerializer.Deserialize<Dictionary<string,Session>>(Protector().Unprotect(await File.ReadAllTextAsync(path,ct)))??[];foreach(var pair in saved.Where(p=>p.Value.Expires>DateTime.UtcNow).Take(256))sessions[pair.Key]=pair.Value;}catch(Exception ex) when(ex is System.Security.Cryptography.CryptographicException or JsonException){}}
        finally{sessionStorageGate.Release();}
    }
    private async Task SaveSessions(CancellationToken ct)
    {
        await sessionStorageGate.WaitAsync(ct);try{Directory.CreateDirectory(collaboration.WebStateDirectory);var path=Path.Combine(collaboration.WebStateDirectory,"sessions.protected");var temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{await File.WriteAllTextAsync(temporary,Protector().Protect(JsonSerializer.Serialize(sessions.Where(p=>p.Value.Expires>DateTime.UtcNow).ToDictionary(p=>p.Key,p=>p.Value))),ct);File.Move(temporary,path,true);}finally{if(File.Exists(temporary))File.Delete(temporary);}}
        finally{sessionStorageGate.Release();}
    }
}
