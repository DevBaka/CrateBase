using Cratebase.Core.Models;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace Cratebase.Server;

/// <summary>HTTPS same-origin browser gateway to invitation-scoped APIs. No owner credential reaches the browser.</summary>
internal sealed partial class CollabWebHost(Collaboration collaboration,StreamCache cache,ServerSettings settings,Func<CancellationToken,Task<string>> revision,Action changed,LibraryServer? ownerServer=null)
{
    private sealed record SessionBinding(long RoomRoot,Guid SourceId);
    private sealed record Session(string[] Keys,DateTime Expires,bool OwnDevices=false,Dictionary<int,SessionBinding>? ExtraSources=null,int NextSource=1000000);
    private readonly ConcurrentDictionary<string,Session> sessions=new();
    private readonly Dictionary<string,(DateTime At,int Count)> attempts=[];
    private sealed record OutputPair(string Code);
    private const string Cookie="CratebaseCollab";
    internal static string Link(string address,string invitation,bool allowHttp=false)
    {
        if(!Uri.TryCreate(address,UriKind.Absolute,out var uri)||!(uri.Scheme=="https"||allowHttp&&uri.Scheme=="http")||uri.UserInfo.Length>0||uri.Query.Length>0||uri.Fragment.Length>0||uri.AbsolutePath is not ("/" or "/web" or "/web/"))throw new ArgumentException("Öffentliche Adresse ohne Zugangsdaten eingeben. HTTP muss ausdrücklich erlaubt sein.");
        return uri.GetLeftPart(UriPartial.Authority)+"/web/#join="+Uri.EscapeDataString(invitation);
    }
    public async Task HandleAsync(HttpContext context)
    {
        var ct=context.RequestAborted;await LoadSessions(ct);var path=context.Request.Path.Value??"";
        var loopback=context.Connection.RemoteIpAddress is {} ip&&IPAddress.IsLoopback(ip)&&Uri.TryCreate("http://"+context.Request.Host,UriKind.Absolute,out var local)&& (local.IsLoopback||local.Host.Equals("localhost",StringComparison.OrdinalIgnoreCase));
        var proxy=settings.WebBehindLocalHttpsProxy&&context.Connection.RemoteIpAddress is {} remote&&IPAddress.IsLoopback(remote)&&context.Request.Headers["X-Forwarded-Proto"]=="https";
        var secure=context.Request.IsHttps||proxy;
        if(!secure&&!loopback&&!settings.WebAllowHttp){await Error(context,426,"Webzugriff über das Internet benötigt HTTPS (Zertifikat oder lokalen HTTPS-Reverse-Proxy).");return;}
        var origin=proxy?new Uri(settings.WebPublicAddress).GetLeftPart(UriPartial.Authority):context.Request.Scheme+"://"+context.Request.Host;
        context.Response.Headers["Content-Security-Policy"]="default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; media-src 'self'; img-src 'self' data:; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";
        context.Response.Headers["Referrer-Policy"]="no-referrer";context.Response.Headers["X-Frame-Options"]="DENY";context.Response.Headers["Permissions-Policy"]="camera=(), microphone=(), geolocation=()";
        if(secure)context.Response.Headers["Strict-Transport-Security"]="max-age=31536000";
        if(HttpMethods.IsPost(context.Request.Method))
        {
            if(context.Request.Headers.Origin!=origin||context.Request.Headers["X-Cratebase-Web"]!="1"||!context.Request.HasJsonContentType()){await Error(context,403,"Ungültiger Browser-Ursprung oder fehlender Anfrageschutz.");return;}
        }
        if(context.Request.Headers["Sec-Fetch-Site"]=="cross-site"){await Error(context,403,"Website-übergreifender Zugriff abgewiesen.");return;}
        if(path=="/"){context.Response.Redirect("/web/");return;}
        if(HttpMethods.IsGet(context.Request.Method)&&path is "/web" or "/web/" or "/web/app.js" or "/web/automix.js" or "/web/player-tools.js" or "/web/live-waveforms.js" or "/web/discovery.js" or "/web/style.css")
        {
            var name=path.EndsWith("discovery.js",StringComparison.Ordinal)?"discovery.js":path.EndsWith("live-waveforms.js",StringComparison.Ordinal)?"live-waveforms.js":path.EndsWith("player-tools.js",StringComparison.Ordinal)?"player-tools.js":path.EndsWith("automix.js",StringComparison.Ordinal)?"automix.js":path.EndsWith("app.js",StringComparison.Ordinal)?"app.js":path.EndsWith("style.css",StringComparison.Ordinal)?"style.css":"index.html";
            context.Response.ContentType=name.EndsWith(".js",StringComparison.Ordinal)?"text/javascript; charset=utf-8":name.EndsWith(".css",StringComparison.Ordinal)?"text/css; charset=utf-8":"text/html; charset=utf-8";
            context.Response.Headers.CacheControl="no-store";
            var external=Path.Combine(AppContext.BaseDirectory,"Web",name);
            if(File.Exists(external)){await using var file=new FileStream(external,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);await file.CopyToAsync(context.Response.Body,ct);return;}
            await using var resource=typeof(CollabWebHost).Assembly.GetManifestResourceStream("Cratebase.Server.Web."+name)??throw new IOException("Weboberfläche fehlt.");await resource.CopyToAsync(context.Response.Body,ct);return;
        }
        if(path=="/web/login"&&HttpMethods.IsPost(context.Request.Method))
        {
            var address=context.Connection.RemoteIpAddress?.ToString()??"unknown";
            lock(attempts)
            {
                foreach(var old in attempts.Where(p=>p.Value.At<DateTime.UtcNow.AddMinutes(-5)).Select(p=>p.Key).ToArray())attempts.Remove(old);
                var entry=attempts.GetValueOrDefault(address,(At:DateTime.UtcNow,Count:0));
                if(attempts.Count>=2048&&!attempts.ContainsKey(address)||entry.Count>=20){context.Response.StatusCode=429;return;}attempts[address]=(entry.At,entry.Count+1);
            }
            var request=await context.Request.ReadFromJsonAsync<WebLogin>(ct);if(request?.Invitation is not {Length:>0 and <=32768}){await Error(context,401,"Einladung fehlt oder ist ungültig.");return;}
            CollabInvitation invitation;try{invitation=CollabPairing.Decode(request.Invitation);}catch(ArgumentException){await Error(context,401,"Einladung fehlt oder ist ungültig.");return;}
            var state=await collaboration.ReadAsync(ct);
            bool Granted(string key)=>key is {Length:64}&&state.Grants.Any(g=>g.ExpiresUtc>DateTime.UtcNow&&CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(g.KeyHash),Encoding.ASCII.GetBytes(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))))));
            var keys=new[]{invitation}.Concat(invitation.Access??[]).Take(17).Select(i=>i.Key).Where(Granted).Distinct().ToArray();
            if(keys.Length==0){await Error(context,401,"Einladung gehört nicht zu diesem Server, ist abgelaufen oder wurde widerrufen.");return;}
            foreach(var expired in sessions.Where(p=>p.Value.Expires<DateTime.UtcNow).Select(p=>p.Key).ToArray())sessions.TryRemove(expired,out _);
            if(sessions.Count>=256){await Error(context,429,"Zu viele aktive Browser-Sitzungen.");return;}
            var id=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));sessions[id]=new(keys,DateTime.UtcNow.AddDays(90));await SaveSessions(ct);
            context.Response.Cookies.Append(Cookie,id,new CookieOptions{HttpOnly=true,Secure=secure,SameSite=SameSiteMode.Strict,Path="/web",MaxAge=TimeSpan.FromDays(90),IsEssential=true});
            await context.Response.WriteAsJsonAsync(new{ok=true},ct);return;
        }
        var cookie=context.Request.Cookies[Cookie];
        if(cookie==null||!sessions.TryGetValue(cookie,out var session)||session.Expires<=DateTime.UtcNow){await Error(context,401,"Bitte mit einer Collab-Einladung anmelden.");return;}
        if(path.StartsWith("/web/devices",StringComparison.Ordinal))
        {
            if(ownerServer==null)throw new InvalidOperationException("Geräteverwaltung nicht verfügbar.");
            if(path=="/web/devices/pair"&&HttpMethods.IsPost(context.Request.Method))
            {
                var input=await context.Request.ReadFromJsonAsync<OutputPair>(ct)??throw new ArgumentException("Code fehlt.");
                lock(attempts){var k="device:"+cookie;var entry=attempts.GetValueOrDefault(k);if(DateTime.UtcNow-entry.At>TimeSpan.FromMinutes(1))entry=(DateTime.UtcNow,0);if(entry.Count>=5)throw new UnauthorizedAccessException("Zu viele Code-Versuche.");attempts[k]=(entry.At,entry.Count+1);}
                if(!ownerServer.AcceptOutputPairingCode(input.Code?.Trim()??""))throw new ArgumentException("Gerätecode ungültig oder abgelaufen.");
                sessions[cookie]=session with{OwnDevices=true};await SaveSessions(ct);await context.Response.WriteAsJsonAsync(new{ok=true},ct);return;
            }
            if(!session.OwnDevices)throw new UnauthorizedAccessException("Eigene Geräte zuerst mit dem Code aus der Desktop-App verbinden.");
            var deviceId="web:"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cookie)));
            object result;
            if(path=="/web/devices"&&HttpMethods.IsGet(context.Request.Method))result=await ownerServer.ReadAudioDevicesAsync(deviceId,ct);
            else if(path=="/web/devices/register"&&HttpMethods.IsPost(context.Request.Method)){var input=await context.Request.ReadFromJsonAsync<AudioDeviceRegistration>(ct)??throw new ArgumentException("Gerät fehlt.");result=await ownerServer.RegisterAudioDeviceAsync(input with{Id=deviceId,Kind="browser"},ct);}
            else if(path=="/web/devices/release"&&HttpMethods.IsPost(context.Request.Method)){await ownerServer.ReleaseAudioDeviceAsync(deviceId,ct);context.Response.StatusCode=204;return;}
            else if(path=="/web/devices/select"&&HttpMethods.IsPost(context.Request.Method))result=await ownerServer.SelectAudioDeviceAsync(await context.Request.ReadFromJsonAsync<AudioDeviceSelection>(ct)??throw new ArgumentException("Gerät fehlt."),ct);
            else if(path=="/web/devices/volume"&&HttpMethods.IsPost(context.Request.Method))result=await ownerServer.SetAudioDeviceVolumeAsync(await context.Request.ReadFromJsonAsync<AudioDeviceVolume>(ct)??throw new ArgumentException("Gerät fehlt."),ct);
            else {context.Response.StatusCode=404;return;}
            await context.Response.WriteAsJsonAsync(result,ct);return;
        }
        if(path=="/web/logout"&&HttpMethods.IsPost(context.Request.Method)){sessions.TryRemove(cookie,out _);await SaveSessions(ct);context.Response.Cookies.Delete(Cookie,new CookieOptions{Path="/web",Secure=secure,SameSite=SameSiteMode.Strict,HttpOnly=true});context.Response.StatusCode=204;return;}
        if(path=="/web/session"&&HttpMethods.IsGet(context.Request.Method))
        {
            var state=await collaboration.ReadAsync(ct);var entries=new List<object>();
            for(var sourceIndex=0;sourceIndex<session.Keys.Length;sourceIndex++)
            {
                var digest=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(session.Keys[sourceIndex])));var grant=state.Grants.FirstOrDefault(g=>g.ExpiresUtc>DateTime.UtcNow&&g.KeyHash==digest);
                if(grant==null)continue;
                var source=await collaboration.BrowserSourceAsync(grant,ct);entries.Add(new{index=sourceIndex,name=source.Name,kind=source.Kind,rights=grant.Rights});
            }
            var extra=session.ExtraSources==null?new Dictionary<int,SessionBinding>():new(session.ExtraSources);var next=session.NextSource;
            var roomGrants=state.Grants.Where(g=>g.ExpiresUtc>DateTime.UtcNow&&g.Rights.Stream&&g.Rights.ListenTogether&&session.Keys.Any(k=>g.KeyHash==Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(k))))).ToArray();
            foreach(var grant in roomGrants)foreach(var offered in collaboration.SessionSources(grant.RootId))
            {
                var extraIndex=extra.FirstOrDefault(p=>p.Value.RoomRoot==grant.RootId&&p.Value.SourceId==offered.Id).Key;
                if(extraIndex==0){if(extra.Count>=1024)throw new InvalidOperationException("Zu viele Session-Quellen. Bitte neu anmelden.");extraIndex=next++;extra[extraIndex]=new(grant.RootId,offered.Id);}
                entries.Add(new{index=extraIndex,name=offered.Participant+" · "+offered.Name,kind=offered.Kind,remote=true,rights=new CollabRights(Stream:true,Download:true)});
            }
            if(extra.Count!=(session.ExtraSources?.Count??0)){sessions[cookie]=session=session with{ExtraSources=extra,NextSource=next};await SaveSessions(ct);}
            var grants=entries.ToArray();
            if(grants.Length==0){sessions.TryRemove(cookie,out _);await Error(context,401,"Einladung widerrufen oder abgelaufen.");return;}
            await context.Response.WriteAsJsonAsync(new{sources=grants,expires=session.Expires},ct);return;
        }
        if(path=="/web/desktop-link"&&HttpMethods.IsGet(context.Request.Method))
        {
            var desktopIndex=int.TryParse(context.Request.Query["source"],out var selected)?selected:0;if(desktopIndex<0||desktopIndex>=session.Keys.Length)throw new UnauthorizedAccessException();
            var shared=await collaboration.ReadAsync(ct);var digest=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(session.Keys[desktopIndex])));var grant=shared.Grants.FirstOrDefault(g=>g.ExpiresUtc>DateTime.UtcNow&&g.KeyHash==digest)??throw new UnauthorizedAccessException();
            var address=string.IsNullOrWhiteSpace(settings.WebPublicAddress)?origin:settings.WebPublicAddress;
            var access=session.Keys.Where((_,i)=>i!=desktopIndex).Select(key=>(Key:key,Grant:shared.Grants.FirstOrDefault(g=>g.ExpiresUtc>DateTime.UtcNow&&g.KeyHash==Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))))).Where(p=>p.Grant!=null&&(p.Grant.TransportKey!=null||address.StartsWith("https:",StringComparison.OrdinalIgnoreCase))).Select(p=>new CollabInvitation(address,p.Key,Encrypted:p.Grant!.TransportKey!=null,Name:p.Grant.Label)).ToArray();
            await context.Response.WriteAsJsonAsync(new{link=CollabPairing.Encode(new(address,session.Keys[desktopIndex],Encrypted:grant.TransportKey!=null,Name:grant.Label,Access:access,AutoListen:true))},ct);return;
        }
        if(!path.StartsWith("/web/api/",StringComparison.Ordinal)){context.Response.StatusCode=404;return;}
        var endpoint=path[9..];var get=HttpMethods.IsGet(context.Request.Method);var post=HttpMethods.IsPost(context.Request.Method);
        if(endpoint=="room-shuffle"&&post)
        {
            var input=await context.Request.ReadFromJsonAsync<WebRoomShuffle>(ct)??throw new ArgumentException("Quelle fehlt.");if(input.FromSource<0||input.FromSource>=session.Keys.Length||input.RoomSource<0||input.RoomSource>=session.Keys.Length)throw new UnauthorizedAccessException();
            var shared=await collaboration.ReadAsync(ct);CollabGrant ResolveGrant(int selected)=>shared.Grants.FirstOrDefault(g=>g.ExpiresUtc>DateTime.UtcNow&&g.KeyHash==Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(session.Keys[selected]))))??throw new UnauthorizedAccessException();
            var prepared=await collaboration.PrepareWebShuffleAsync(ResolveGrant(input.FromSource),ResolveGrant(input.RoomSource),input.Node,input.Search,input.Options,input.Preferences??new(),ct);
            context.Items["room-source"]=prepared.Source;var command=new CollabRoomCommand("play",input.Revision,input.Operation,prepared.TrackId,PlaybackMode:"shuffle",ShufflePreferences:input.Preferences??new(),ClientId:input.ClientId,ActorName:input.ActorName);using var body=new MemoryStream(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(command));context.Request.Body=body;context.Request.ContentLength=body.Length;context.Request.Headers.Authorization="Bearer "+session.Keys[input.RoomSource];context.Items["collab-sealed"]=true;context.Request.Path="/api/collab/v1/room";await collaboration.HandleAsync(context,cache,settings,revision,changed);changed();return;
        }
        if(endpoint=="room-add"&&post)
        {
            var request=await context.Request.ReadFromJsonAsync<WebRoomAdd>(ct)??throw new ArgumentException("Track und Lobby auswählen.");
            if(request.FromSource<0||request.RoomSource<0||request.RoomSource>=session.Keys.Length||request.Action is not ("enqueue" or "play")||request.Operation==Guid.Empty)throw new ArgumentException("Ungültige Lobby-Aktion.");
            var state=await collaboration.ReadAsync(ct);
            CollabGrant Grant(int index)=>state.Grants.FirstOrDefault(g=>g.ExpiresUtc>DateTime.UtcNow&&g.KeyHash==Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(session.Keys[index]))))??throw new UnauthorizedAccessException();
            if(session.ExtraSources?.TryGetValue(request.FromSource,out var binding)==true)
            {
                if(Grant(request.RoomSource).RootId!=binding.RoomRoot)throw new UnauthorizedAccessException("Quelle gehört zu einer anderen Session.");
                var input=new SessionQueueRequest(binding.SourceId,request.TrackId,request.Action,request.Revision,request.Operation,request.Node,request.Search,request.Options,ClientId:request.ClientId,ActorName:request.ActorName);
                context.Request.Body=new MemoryStream(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(input));context.Request.ContentLength=context.Request.Body.Length;context.Request.Headers.Authorization="Bearer "+session.Keys[request.RoomSource];context.Items["collab-sealed"]=true;context.Request.Path="/api/collab/v1/session-add";await collaboration.HandleAsync(context,cache,settings,revision,changed);return;
            }
            if(request.FromSource>=session.Keys.Length)throw new UnauthorizedAccessException();
            var id=await collaboration.PrepareWebRoomTrackAsync(Grant(request.FromSource),Grant(request.RoomSource),request.TrackId,ct);
            if(request.Action=="play")context.Items["room-source"]=await collaboration.WebRoomSourceAsync(Grant(request.FromSource),request.Node,request.Search,request.TrackId,request.Options,ct);
            var command=new CollabRoomCommand(request.Action,request.Revision,request.Operation,id,ClientId:request.ClientId,ActorName:request.ActorName);
            using var commandBody=new MemoryStream(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(command));context.Request.Body=commandBody;context.Request.ContentLength=commandBody.Length;
            context.Request.Headers.Authorization="Bearer "+session.Keys[request.RoomSource];context.Items["collab-sealed"]=true;context.Request.Path="/api/collab/v1/room";
            await collaboration.HandleAsync(context,cache,settings,revision,changed);changed();return;
        }
        var allowed=get&&(endpoint is "automix-wave" or "room-radio-clock" or "listening-history" or "track-tools" or "collection-export" or "collection-export/file" or "presence" or "room-link" or "discovery" or "automix" or "catalog" or "metadata" or "tracks" or "room" or "reviews" or "feed"||endpoint.StartsWith("mix-preview/",StringComparison.Ordinal)||endpoint.StartsWith("room-mix/",StringComparison.Ordinal)||endpoint.StartsWith("room-radio/",StringComparison.Ordinal)||endpoint.StartsWith("stream/",StringComparison.Ordinal)||endpoint.StartsWith("file/",StringComparison.Ordinal))||post&&endpoint is "listening-history" or "track-tools" or "collection-export" or "presence" or "room-link" or "discovery" or "room" or "reviews" or "playlists";
        if(!allowed){context.Response.StatusCode=404;return;}
        var index=int.TryParse(context.Request.Query["source"],out var i)?i:0;
        if(session.ExtraSources?.TryGetValue(index,out var extraBinding)==true)
        {
            var current=await collaboration.ReadAsync(ct);var main=current.Grants.FirstOrDefault(g=>g.RootId==extraBinding.RoomRoot&&g.ExpiresUtc>DateTime.UtcNow&&g.Rights.Stream&&g.Rights.ListenTogether&&session.Keys.Any(k=>g.KeyHash==Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(k)))))??throw new UnauthorizedAccessException();
            if(session.OwnDevices)context.Items["owner-tags"]=true;await collaboration.HandleSessionProxyAsync(context,main,extraBinding.SourceId,endpoint,settings,changed);return;
        }
        if(index<0||index>=session.Keys.Length){context.Response.StatusCode=403;return;}
        if(session.OwnDevices)context.Items["owner-tags"]=true;
        context.Request.Headers.Authorization="Bearer "+session.Keys[index];context.Items["collab-sealed"]=true;context.Request.Path="/api/collab/v1/"+endpoint;
        await collaboration.HandleAsync(context,cache,settings,revision,changed);
    }
    private static Task Error(HttpContext context,int code,string message){context.Response.StatusCode=code;return context.Response.WriteAsJsonAsync(new{error=message},context.RequestAborted);}
    public void Clear()=>sessions.Clear();
    private sealed record WebLogin(string Invitation);
    private sealed record WebRoomShuffle(int FromSource,int RoomSource,long Revision,Guid Operation,long? Node=null,string? Search=null,string? Options=null,ShufflePreferences? Preferences=null,Guid? ClientId=null,string? ActorName=null);
    private sealed record WebRoomAdd(int FromSource,int RoomSource,long TrackId,string Action,long Revision,Guid Operation,long? Node=null,string? Search=null,string? Options=null,Guid? ClientId=null,string? ActorName=null);
}

