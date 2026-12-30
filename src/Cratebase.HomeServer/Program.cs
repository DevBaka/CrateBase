using System.Text.Json;
using System.Security.Cryptography;
using Cratebase.Core.Models;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Scanning;
using Cratebase.Tagging;
using Cratebase.Server;

var optionsPath=args.Length==2&&args[0]=="--options"?args[1]:Environment.GetEnvironmentVariable("CRATEBASE_OPTIONS")??"/data/options.json";
var data=Path.GetFullPath(Environment.GetEnvironmentVariable("CRATEBASE_DATA")??"/data");Directory.CreateDirectory(data);
var options=JsonSerializer.Deserialize<HostOptions>(await File.ReadAllTextAsync(optionsPath))??throw new InvalidOperationException("Serveroptionen fehlen.");
if(!Path.IsPathFullyQualified(options.storage_path))throw new ArgumentException("Absoluten Speicherpfad konfigurieren.");
options.public_address=LibraryServer.NormalizePcAddress(options.public_address);
var storage=Path.GetFullPath(options.storage_path);if(storage.TrimEnd('/','\\')==Path.GetPathRoot(storage)!.TrimEnd('/','\\'))throw new ArgumentException("Eigenen Collection-Ordner statt Laufwerkswurzel wählen.");Directory.CreateDirectory(storage);
var keyFile=Path.Combine(data,"owner-key.txt");var key=options.api_key;
if(string.IsNullOrWhiteSpace(key)){key=File.Exists(keyFile)?(await File.ReadAllTextAsync(keyFile)).Trim():Convert.ToHexString(RandomNumberGenerator.GetBytes(32));}
if(key.Length<32)throw new ArgumentException("API-Schlüssel benötigt mindestens 32 Zeichen.");await File.WriteAllTextAsync(keyFile,key);
var factory=new SqliteConnectionFactory(Path.Combine(data,"cratebase.db"));DatabaseInitializer.EnsureCreated(factory);
var tracks=new TrackRepository(factory);var roots=new LibraryRootRepository(factory);var lists=new PlaylistRepository(factory);var query=new LibraryQuery(factory);var state=new WorkspaceStateStore(factory);
await using var server=new LibraryServer(tracks,roots,lists,query,new TargetActions(tracks,roots,lists,new TagLibTagReader(),query),new JsonFavoriteProfileStore(Path.Combine(data,"favorites.json")),Path.Combine(data,"streams"),collaborationState:state);
var store=server.Collaboration!;var previous=await store.ReadAsync();
if(previous.CollectionStorageDirectory!=null&&!Path.GetFullPath(previous.CollectionStorageDirectory).Equals(storage,StringComparison.Ordinal))await store.MoveStorageAsync(storage);
else await store.ChangeAsync(s=>s.CollectionStorageDirectory=storage);
var settings=new ServerSettings{Port=options.port,AccessKey=key,AllowLan=true,WebEnabled=true,WebAllowHttp=options.public_address.StartsWith("http://",StringComparison.OrdinalIgnoreCase),WebPublicAddress=options.public_address,FfmpegPath=options.ffmpeg,AllowHostRoomPlayback=false,Enabled=true};
await server.StartAsync(settings);server.EnableHeadlessHomeAssistant();
var selected=new List<string>{"personal","club","dj"};
foreach(var folder in options.music_folders){await server.AddPcShareFolderAsync(folder);selected.Add("folder:"+Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)).ToUpperInvariant());}
var fingerprint=JsonSerializer.Serialize(new{options.name,options.public_address,folders=options.music_folders.Order(StringComparer.Ordinal)});
var savedLink=JsonSerializer.Deserialize<string>(await state.ReadAsync("pc-host-invitation-v1")??"null");var valid=false;
if(savedLink!=null)try{var invite=CollabPairing.Decode(savedLink);valid=await state.ReadAsync("headless-source-options-v1")==fingerprint&&previous.Grants.Any(g=>g.ExpiresUtc>DateTime.UtcNow.AddDays(1)&&g.KeyHash==Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(invite.Key))));}catch(ArgumentException){}
if(!valid){await server.CreatePcHostAsync(options.public_address,options.name,selected.ToArray(),preserveListenPort:true);await state.WriteAsync("headless-source-options-v1",fingerprint);}
else server.StartPeerSynchronization();
var shared=await store.EnsureTaggedCollectionAsync(create:true)??throw new IOException("Shared Collection fehlt.");await store.SetDesktopListeningAsync(true,true,CancellationToken.None,selectedRoot:shared.RootId);
Console.WriteLine("Cratebase-Server bereit. PC-Freigabelink über die Home-Assistant-Karte als Administrator abrufen. API-Schlüssel bleibt in der Konfiguration und wird nicht protokolliert.");
using var stop=new CancellationTokenSource();Console.CancelKeyPress+=(_,e)=>{e.Cancel=true;stop.Cancel();};using var termination=OperatingSystem.IsWindows()?null:System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGTERM,c=>{c.Cancel=true;stop.Cancel();});
try{await Task.Delay(Timeout.Infinite,stop.Token);}catch(OperationCanceledException){}

sealed class HostOptions
{
    public string name {get;set;}="Cratebase Home";
    public string public_address {get;set;}="http://homeassistant.local:5874";
    public string api_key {get;set;}="";
    public string storage_path {get;set;}="/share/cratebase/Collection";
    public string[] music_folders {get;set;}=[];
    public int port {get;set;}=5874;
    public string ffmpeg {get;set;}="ffmpeg";
}
