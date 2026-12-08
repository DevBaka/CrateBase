using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
namespace Cratebase.Server;

public sealed partial class Collaboration
{
    private const string ObsKey="obs-overlays-v1";
    private async Task<Dictionary<string,long>> ObsGrants(CancellationToken ct)=>JsonSerializer.Deserialize<Dictionary<string,long>>(await state.ReadAsync(ObsKey,ct)??"{}")??new();
    public async Task<string> CreateObsTokenAsync(long root,CancellationToken ct=default)
    {
        await NativeGrant(ct,root);await gate.WaitAsync(ct);try{var grants=await ObsGrants(ct);var old=grants.FirstOrDefault(g=>g.Value==root);if(old.Key!=null)return old.Key;if(grants.Count>=32)throw new ArgumentException("Maximal 32 OBS-Freigaben. Alte Freigaben widerrufen.");var token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));grants[token]=root;await state.WriteAsync(ObsKey,JsonSerializer.Serialize(grants),ct);return token;}finally{gate.Release();}
    }
    internal async Task<long?> ObsRootAsync(string token,CancellationToken ct)=>token.Length==64&&(await ObsGrants(ct)).TryGetValue(token,out var root)?root:null;
    public async Task RevokeObsAsync(long root,CancellationToken ct=default)
    {await gate.WaitAsync(ct);try{var grants=await ObsGrants(ct);foreach(var key in grants.Where(g=>g.Value==root).Select(g=>g.Key).ToArray())grants.Remove(key);await state.WriteAsync(ObsKey,JsonSerializer.Serialize(grants),ct);}finally{gate.Release();}}
}
public sealed partial class LibraryServer
{
    public async Task<string> CreateObsOverlayAsync(long root,CancellationToken ct=default)
    {
        var settings=activeSettings??throw new InvalidOperationException("Server starten.");var token=await Collaboration!.CreateObsTokenAsync(root,ct);
        return $"{(string.IsNullOrWhiteSpace(settings.CertificatePath)?"http":"https")}://127.0.0.1:{settings.Port}/obs/{token}/";
    }
    public Task RevokeObsOverlayAsync(long root,CancellationToken ct=default)=>Collaboration!.RevokeObsAsync(root,ct);
    private async Task HandleObsAsync(HttpContext context)
    {
        context.Response.Headers.CacheControl="no-store";context.Response.Headers["Referrer-Policy"]="no-referrer";context.Response.Headers["X-Robots-Tag"]="noindex, nofollow";
        if(!HttpMethods.IsGet(context.Request.Method)){context.Response.StatusCode=405;return;}
        var parts=(context.Request.Path.Value??"").Split('/',StringSplitOptions.RemoveEmptyEntries);
        if(parts.Length is <2 or >3||Collaboration==null||await Collaboration.ObsRootAsync(parts[1],context.RequestAborted) is not {} root){context.Response.StatusCode=404;return;}
        if(parts.Length==3)
        {
            if(parts[2]!="state"){context.Response.StatusCode=404;return;}
            try{var room=await ReadListeningRoomAsync(root,ct:context.RequestAborted);var blend=room.Mix!=null&&room.PositionMs>=room.Mix.Markers.StartMs&&room.Index+1<room.Queue.Length;var incoming=blend?room.Queue[room.Index+1]:null;var bassB=blend&&room.PositionMs>=room.Mix!.Markers.TradeMs;await context.Response.WriteAsJsonAsync(new{title=bassB?incoming!.Title:room.Track?.Title??"",artist=bassB?incoming!.Artist:room.Track?.Artist??"",mixing=blend,otherTitle=blend?(bassB?room.Track?.Title:incoming!.Title):null,otherArtist=blend?(bassB?room.Track?.Artist:incoming!.Artist):null,bpm=room.Track?.Bpm,playing=room.Playing,positionMs=room.PositionMs,serverUtc=room.ServerUtc,entry=room.Index>=0&&room.Index<room.Queue.Length?(Guid?)room.Queue[room.Index].Id:null},context.RequestAborted);}
            catch(ArgumentException){context.Response.StatusCode=404;}return;
        }
        context.Response.ContentType="text/html; charset=utf-8";
        context.Response.Headers["Content-Security-Policy"]="default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'self'";
        await context.Response.WriteAsync("""
<!doctype html><html lang="de"><meta charset="utf-8"><title>Cratebase · Now Playing</title>
<style>html,body{margin:0;background:transparent;color:white;font:24px system-ui,sans-serif}main{padding:18px 24px;text-shadow:0 2px 5px #000}small{color:#35e398;font-size:15px;letter-spacing:2px}#title{font-size:30px;font-weight:700}#artist{font-size:23px}body.empty main{display:none}</style>
<main><small>NOW PLAYING · CRATEBASE</small><div id="title"></div><div id="artist"></div><div id="mix" style="font-size:18px"></div></main>
<script>let busy=false;async function update(){if(busy)return;busy=true;try{const base=location.pathname.endsWith('/')?location.pathname:location.pathname+'/';const r=await fetch(base+'state',{cache:'no-store'});if(!r.ok)throw Error();const s=await r.json();document.getElementById('title').textContent=s.title;document.getElementById('artist').textContent=s.artist;document.getElementById('mix').textContent=s.mixing?'Im Mix: '+(s.otherArtist||'')+' – '+(s.otherTitle||''):'';document.body.classList.toggle('empty',!s.title||!s.playing);}catch{document.body.classList.add('empty');}finally{busy=false;}}update();setInterval(update,1000);</script></html>
""",context.RequestAborted);
    }
}
