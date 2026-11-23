using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Cratebase.Server;

var configIndex=Array.IndexOf(args,"--config");
var configPath=configIndex>=0&&configIndex+1<args.Length?Path.GetFullPath(args[configIndex+1]):Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","collab-relay","config.json");
var settings=File.Exists(configPath)?JsonSerializer.Deserialize<RelayConfig>(await File.ReadAllTextAsync(configPath))??new():new RelayConfig();
Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
var add=Array.IndexOf(args,"--add-device");
if(add>=0)
{
    if(add+1>=args.Length)throw new ArgumentException("Nach --add-device einen Anzeigenamen angeben.");
    var device=new RelayDevice(Guid.NewGuid(),args[add+1],Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));settings.Devices.Add(device);
    var temp=configPath+"."+Guid.NewGuid().ToString("N")+".tmp";await File.WriteAllTextAsync(temp,JsonSerializer.Serialize(settings,new JsonSerializerOptions{WriteIndented=true}));File.Move(temp,configPath,true);
    Console.WriteLine("Neues Gerät. Diese Zugangsdaten nur in dessen Cratebase-Relay-Einstellungen eintragen:");Console.WriteLine(JsonSerializer.Serialize(device));return;
}
if(!File.Exists(configPath))await File.WriteAllTextAsync(configPath,JsonSerializer.Serialize(settings,new JsonSerializerOptions{WriteIndented=true}));
if(settings.Port is <1024 or >65535||settings.Devices.Any(d=>d.Id==Guid.Empty||d.Key.Length!=64||!d.Key.All(Uri.IsHexDigit))||settings.Devices.GroupBy(d=>d.Id).Any(g=>g.Count()>1))throw new ArgumentException("Ungültige Relay-Konfiguration.");
var builder=WebApplication.CreateSlimBuilder();builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(k=>
{
    k.Limits.MaxConcurrentConnections=256;k.Limits.MaxRequestBodySize=20L*1024*1024*1024;
    k.Listen(settings.AllowLan?IPAddress.IPv6Any:IPAddress.Loopback,settings.Port,listen=>
    {if(!string.IsNullOrWhiteSpace(settings.CertificatePath))listen.UseHttps(settings.CertificatePath,Environment.GetEnvironmentVariable("CRATEBASE_RELAY_CERT_PASSWORD"));});
});
var app=builder.Build();new CollabRelayHub(settings.Devices.ToDictionary(d=>d.Id,d=>d.Key)).Map(app);
Console.WriteLine("Cratebase Collab Relay · Konfiguration: "+configPath);
Console.WriteLine($"{settings.Devices.Count} erlaubte Geräte · Port {settings.Port} · Internetzugriff über HTTPS-Zertifikat oder Reverse Proxy einrichten.");
await app.RunAsync();

public sealed record RelayDevice(Guid Id,string Name,string Key);
public sealed class RelayConfig
{public int Port{get;set;}=8785;public bool AllowLan{get;set;}public string CertificatePath{get;set;}="";public List<RelayDevice> Devices{get;set;}=[];}
