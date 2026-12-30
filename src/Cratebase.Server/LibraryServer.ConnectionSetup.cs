using System.Text.Json;
using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed record PcShareChoice(string Key,string Label,LibraryTarget Target,bool Suggested=false);
public sealed record PcSetupResult(string Message,string? Invitation=null,CollabConnection? Peer=null,ServerSettings? HostSettings=null);
public sealed partial class LibraryServer
{
    public async Task<PcShareChoice[]> PcShareChoicesAsync(CancellationToken ct=default)
    {
        var choices=new List<PcShareChoice>{new("personal","Persönliche Collection",new(LibraryTargetKind.PersonalCollection,"Persönliche Collection"),true),new("club","Club Collection",new(LibraryTargetKind.ClubCollection,"Club Collection"),true),new("dj","DJ-Library · Traktor / VirtualDJ inklusive Playlisten",new(LibraryTargetKind.TraktorCollection,"Traktor Collection"),true)};
        var indexed=(await roots.GetAllAsync(ct)).Where(r=>!r.SessionCache).ToArray();
        var selected=JsonSerializer.Deserialize<string[]>(await collaborationState!.ReadAsync("pc-share-folders-v1",ct)??"[]")??[];
        var settings=activeSettings??JsonSerializer.Deserialize<ServerSettings>(await collaborationState.ReadAsync("mobile-server-v1",ct)??"{}");
        var sharing=await Collaboration!.ReadAsync(ct);
        var managed=sharing.Collections.Where(c=>c.Shared&&c.Directory!=null).Select(c=>Path.TrimEndingDirectorySeparator(Path.GetFullPath(c.Directory!))).Append(Path.TrimEndingDirectorySeparator(Path.GetFullPath(sharing.CollectionStorageDirectory??Collaboration.DefaultCollectionDirectory("")))).ToArray();
        var paths=indexed.Select(r=>r.Path).Concat(selected).Concat(new[]{settings?.DefaultDjFolder??""}).ToList();
        // DJ imports may index a whole volume internally. Never offer that volume as a share.
        foreach(var root in indexed.Where(r=>IsVolumeRoot(r.Path)))
            foreach(var name in new[]{"Musik","Music"})paths.Add(Path.Combine(Path.GetFullPath(root.Path),name));
        foreach(var path in paths.Where(p=>!string.IsNullOrWhiteSpace(p)).Select(p=>Path.TrimEndingDirectorySeparator(Path.GetFullPath(p))).Where(p=>!IsVolumeRoot(p)&&Directory.Exists(p)&&!managed.Any(d=>p.Equals(d,StringComparison.OrdinalIgnoreCase)||p.StartsWith(d+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))).Distinct(StringComparer.OrdinalIgnoreCase))
            choices.Add(new("folder:"+Path.TrimEndingDirectorySeparator(path).ToUpperInvariant(),path,new(LibraryTargetKind.Directory,new DirectoryInfo(path).Name,Path:Path.TrimEndingDirectorySeparator(path))));
        return choices.ToArray();
    }
    internal static bool PcContains(string root,string path){var basis=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));var prefix=Path.EndsInDirectorySeparator(basis)?basis:basis+Path.DirectorySeparatorChar;return path.Equals(basis,StringComparison.OrdinalIgnoreCase)||path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase);}
    public static bool IsVolumeRoot(string path)=>Path.GetFullPath(path).TrimEnd('\\','/')==Path.GetPathRoot(Path.GetFullPath(path))!.TrimEnd('\\','/');
    private async Task<LibraryTarget[]> ValidatePcChoices(string[] selected,CancellationToken ct)
    {
        var choices=await PcShareChoicesAsync(ct);if(selected.Length is <1 or >12||selected.Distinct().Count()!=selected.Length)throw new ArgumentException("1–12 eigene Quellen auswählen.");
        var result=new List<LibraryTarget>();
        foreach(var key in selected)
        {
            var choice=choices.FirstOrDefault(c=>c.Key==key)??throw new ArgumentException("Freigabequelle inzwischen geändert. Liste aktualisieren.");
            result.Add(choice.Target);
            if(key=="dj")foreach(var node in (await playlists.GetAllNodesAsync(ct)).Where(n=>n.ParentId==null&&n.NodeType==PlaylistNodeType.Folder&&n.Name.StartsWith("VirtualDJ · ",StringComparison.Ordinal)))
                result.Add(new(LibraryTargetKind.PlaylistFolder,node.Name,node.Id));
        }
        if(result.Count>12)throw new ArgumentException("Maximal zwölf Freigabequellen inklusive DJ-Libraries.");
        return result.Distinct().ToArray();
    }
    private async Task<CollabInvitation[]> PcAccessInvitations(string address,LibraryTarget[] selected,CancellationToken ct)
    {
        var result=new List<CollabInvitation>();foreach(var target in selected){var key=await Collaboration!.InviteSourceAsync(target,"PC-Freigabe · "+Collaboration.ParticipantName,new(true,true),DateTime.UtcNow.AddDays(90),true,ct);result.Add(new(address,key,Encrypted:true,Addresses:[address],Name:target.Name,GranularAccess:true));}return result.ToArray();
    }
    public async Task<PcSetupResult> CreatePcHostAsync(string address,string displayName,string[] selected,CancellationToken ct=default,bool preserveListenPort=false)
    {
        if(Collaboration==null||collaborationState==null)throw new InvalidOperationException("Collab-Verwaltung fehlt.");
        address=NormalizePcAddress(address);var sources=await ValidatePcChoices(selected,ct);await Collaboration.SetParticipantNameAsync(displayName,ct);
        var settings=JsonSerializer.Deserialize<ServerSettings>(JsonSerializer.Serialize(activeSettings??JsonSerializer.Deserialize<ServerSettings>(await collaborationState.ReadAsync("mobile-server-v1",ct)??"{}")!))!;
        var uri=new Uri(address);var port=preserveListenPort?settings.Port:uri.IsDefaultPort?(settings.Port>=1024?settings.Port:5874):uri.Port;
        var restart=!IsRunning||!settings.AllowLan||!settings.WebEnabled||settings.Port!=port;
        settings.Port=port;settings.Enabled=true;settings.AllowLan=true;settings.WebEnabled=true;settings.AllowHostRoomPlayback=true;settings.WebPublicAddress=address.TrimEnd('/');settings.WebAllowHttp=uri.Scheme=="http";
        if(restart){if(IsRunning)await StopAsync(ct);await StartAsync(settings,ct);}else{activeSettings!.WebPublicAddress=settings.WebPublicAddress;activeSettings.WebAllowHttp=settings.WebAllowHttp;activeSettings.AllowHostRoomPlayback=true;}
        await collaborationState.WriteAsync("mobile-server-v1",JsonSerializer.Serialize(settings),ct);
        foreach(var folder in sources.Where(s=>s.Kind==LibraryTargetKind.Directory))await AddPcShareFolderAsync(folder.Path!,ct:ct);
        var shared=await Collaboration.EnsureTaggedCollectionAsync(create:true,ct:ct)??throw new IOException("Shared Collection konnte nicht angelegt werden.");
        shared=await Collaboration.EnableSharedAsync(shared.RootId,ct:ct);
        await Collaboration.ChangeAsync(s=>{s.PublicHostAddress=address;s.SessionShareSelections[shared.RootId]=sources;},ct);
        await Collaboration.PublishSessionChoicesAsync(shared.RootId,new(port,[address]),sources,ct);
        var access=await PcAccessInvitations(address,sources,ct);
        var key=await Collaboration.InviteAsync(shared.RootId,"PC-Verbindung",new(true,true,true,true,true,true),DateTime.UtcNow.AddDays(90),true,ct,true);
        var invitation=new CollabInvitation(address,key,Encrypted:true,Addresses:[address],Name:Collaboration.ParticipantName,SharedId:shared.Id,SharedName:shared.Name,Access:access,GranularAccess:true,AutoListen:true,PcSetup:true);
        await collaborationState.WriteAsync("pc-host-invitation-v1",JsonSerializer.Serialize(WebInvitationLink(address,CollabPairing.Encode(invitation),settings.WebAllowHttp)),ct);
        StartPeerSynchronization();Notify();
        return new("Host eingerichtet. Diesen Freigabelink am anderen PC im Assistenten einfügen. Nur hier muss der verwendete Port erreichbar sein.",WebInvitationLink(address,CollabPairing.Encode(invitation),settings.WebAllowHttp),HostSettings:settings);
    }
    public async Task<CollabCatalog> TestPcInvitationAsync(string text,CancellationToken ct=default)
    {
        if(Collaboration==null)throw new InvalidOperationException("Collab fehlt.");using var client=new CollaborationClient(Collaboration,tracks,roots,playlists);
        return (await client.OpenSessionSourceAsync(CollabPairing.Decode(text),ct)).Cached!;
    }
    public async Task<PcSetupResult> JoinPcHostAsync(string text,string displayName,string[] selected,CancellationToken ct=default,string? collectionDirectory=null)
    {
        await EnsureNativeClientAsync(ct);var store=Collaboration!;var sources=await ValidatePcChoices(selected,ct);var invitation=CollabPairing.Decode(text);
        await store.SetParticipantNameAsync(displayName,ct);using var client=new CollaborationClient(store,tracks,roots,playlists);
        foreach(var folder in sources.Where(s=>s.Kind==LibraryTargetKind.Directory))await AddPcShareFolderAsync(folder.Path!,ct:ct);
        var peer=await client.ConnectAsync(invitation.Name??"Erreichbarer Host",invitation,false,ct);
        await client.ConnectLibraryAsync(peer,invitation,ct); // Host folders remain usable even if reverse setup fails.
        if(invitation.SharedId==null)throw new ArgumentException("Dieser Link gibt eine einzelne Quelle frei. Für beidseitiges Verbinden einen PC-Freigabelink im Assistenten des Hosts erstellen.");
        var host=await UseReachableHostAsync(peer,ct);var reciprocal=await PcAccessInvitations(host.Addresses[0],sources,ct);
        await client.ConnectSharedAsync(peer,invitation with{GranularAccess=true},host,directory:collectionDirectory,ct:ct,reciprocalAccess:reciprocal);
        var root=await store.LocalSessionRootAsync(peer,ct);await store.ChangeAsync(s=>s.SessionShareSelections[root]=sources,ct);
        await store.PublishSessionChoicesAsync(root,host,sources,ct);await client.RefreshSessionSourcesNowAsync(peer,ct);
        StartPeerSynchronization();if(playback!=null)await SelectAudioDeviceAsync(new("desktop",root),ct);else await SetListeningModeAsync(true,store.HostPublicPresence,ct,root);Notify();
        return new("Verbunden. Beide PCs sehen die ausgewählten Ordner und Collections im normalen Browserbaum. Dieser PC verwendet den Host als Rückkanal und braucht keine eigene Portfreigabe.",Peer:peer);
    }
    public static string NormalizePcAddress(string address)
    {
        address=address.Trim();if(!address.Contains("://",StringComparison.Ordinal))address="http://"+address;
        if(Uri.TryCreate(address,UriKind.Absolute,out var uri)&&uri.AbsolutePath.TrimEnd('/')=="/web"&&uri.Query.Length==0&&uri.Fragment.Length==0)address=uri.GetLeftPart(UriPartial.Authority)+"/";
        var result=CollaborationClient.NormalizeAddress(address,true);var value=new Uri(result);if(value.Scheme is not("http" or "https")||value.AbsolutePath!="/")throw new ArgumentException("Öffentliche Serveradresse ohne Unterpfad eingeben, z. B. http://mein-host:5874/.");return result;
    }
}
