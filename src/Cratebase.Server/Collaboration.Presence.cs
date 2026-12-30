using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http;
namespace Cratebase.Server;
public sealed record CollabPresence(Guid Client,string Name,bool Listening,string Device,DateTime LastSeenUtc,string Session="room",string? Title=null,string? Artist=null,bool Public=true,string Status="connected");
public sealed record CollabPresencePost(Guid Client,string Name,bool Listening,string Device="browser",bool Public=true,string Session="room",string? Title=null,string? Artist=null,long Sequence=0);
public sealed partial class Collaboration
{
    private readonly ConcurrentDictionary<(long Root,Guid Grant,Guid Client),CollabPresence> listeners=new();
    private readonly object presenceUpdateGate=new();
    private readonly Dictionary<(long Root,Guid Grant,Guid Client),HashSet<Guid>> activeRadioPresence=new();
    private bool RadioListening((long Root,Guid Grant,Guid Client) key){lock(presenceUpdateGate)return activeRadioPresence.TryGetValue(key,out var connections)&&connections.Count>0;}
    private void RadioPresence((long Root,Guid Grant,Guid Client) key,Guid connection,bool active){lock(presenceUpdateGate){if(active){if(!activeRadioPresence.TryGetValue(key,out var connections))activeRadioPresence[key]=connections=[];connections.Add(connection);}else if(activeRadioPresence.TryGetValue(key,out var connections)){connections.Remove(connection);if(connections.Count==0)activeRadioPresence.Remove(key);}}}
    private readonly Dictionary<(Guid Grant,Guid Client),(long Sequence,DateTime Seen)> presenceVersions=[];
    public bool HostPublicPresence {get;set;}=true;
    public void SetPublicPresence(bool visible){HostPublicPresence=visible;if(!visible)HostPresence(false);}
    private long? defaultPresenceRoot;
    internal bool DesktopAudioActive;internal string? DesktopTitle,DesktopArtist;
    internal void HostPresence(bool listening,string? title=null,string? artist=null){DesktopAudioActive=listening;DesktopTitle=title;DesktopArtist=artist;if(!HostPublicPresence){foreach(var key in listeners.Keys.Where(k=>k.Grant==Guid.Empty))listeners.TryRemove(key,out _);return;}if((HostRoomRoot??defaultPresenceRoot) is {} root)listeners[(root,Guid.Empty,Guid.Empty)]=new(Guid.Empty,ParticipantName,listening,"desktop",DateTime.UtcNow,HostRoomRoot.HasValue?"room":"own",title,artist);}
    private async Task HandlePresenceAsync(HttpContext context,CollabGrant grant)
    {
        if(!grant.Rights.Stream||!grant.Rights.ListenTogether)throw new UnauthorizedAccessException();
        var ct=context.RequestAborted;var now=DateTime.UtcNow;
        foreach(var old in listeners.Where(p=>p.Value.LastSeenUtc<now.AddMinutes(-5)&&!RadioListening(p.Key)))listeners.TryRemove(old.Key,out _);
        if(HttpMethods.IsPost(context.Request.Method))
        {
            var post=await context.Request.ReadFromJsonAsync<CollabPresencePost>(ct)??throw new ArgumentException("Teilnehmer fehlt.");
            if(post.Client==Guid.Empty||string.IsNullOrWhiteSpace(post.Name)||post.Name.Length>64||post.Device is not ("browser" or "desktop" or "android")||post.Session is not("room" or "own")||post.Title?.Length>500||post.Artist?.Length>500)throw new ArgumentException("Ungültiger Teilnehmer.");
            lock(presenceUpdateGate)
            {
                foreach(var expired in presenceVersions.Where(p=>p.Value.Seen<now.AddMinutes(-5)).Select(p=>p.Key).ToArray())presenceVersions.Remove(expired);
                var identity=(grant.Id,post.Client);
                if(presenceVersions.Count>=1024&&!presenceVersions.ContainsKey(identity))throw new ArgumentException("Zu viele Teilnehmer.");
                if(!presenceVersions.TryGetValue(identity,out var previous)||post.Sequence>=previous.Sequence)
                {
                    presenceVersions[identity]=(post.Sequence,now);
                    if(!post.Public){foreach(var key in listeners.Keys.Where(k=>k.Grant==grant.Id&&k.Client==post.Client))listeners.TryRemove(key,out _);
                        if(post.Session=="room")listeners[(grant.RootId,grant.Id,post.Client)]=new(post.Client,"Privater Hörer",post.Listening,post.Device,now,"room",Public:false);
                    }
                    else listeners[(grant.RootId,grant.Id,post.Client)]=new(post.Client,post.Name.Trim(),post.Listening,post.Device,now,post.Session,post.Title,post.Artist);
                }
            }
        }
        var active=(await ReadAsync(ct)).Grants.Where(g=>g.ExpiresUtc>now&&g.Rights.Stream&&g.Rights.ListenTogether).Select(g=>g.Id).ToHashSet();
        foreach(var native in nativeRoomGrants.Values)active.Add(native.Id);
        await context.Response.WriteAsJsonAsync(listeners.Where(p=>p.Key.Root==grant.RootId&&(p.Value.LastSeenUtc>now.AddSeconds(-25)||RadioListening(p.Key))&&(p.Key.Grant==Guid.Empty||active.Contains(p.Key.Grant))).Select(p=>p.Value with{Listening=p.Value.Listening&&p.Value.LastSeenUtc>now.AddSeconds(-15),Status=p.Value.LastSeenUtc<=now.AddSeconds(-15)?"unconfirmed":p.Value.Session=="own"?"own":p.Value.Listening?"playing":"connected"}).OrderByDescending(p=>p.Listening).ThenBy(p=>p.Name).ToArray(),ct);
    }
}
