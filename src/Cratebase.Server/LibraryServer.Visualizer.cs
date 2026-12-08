using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cratebase.Analysis;
using Cratebase.Core.Models;
using Microsoft.AspNetCore.Http;
namespace Cratebase.Server;
public sealed partial class LibraryServer {
 public string? VisualizerAudioStatus=>playback?.VisualStatus;
 private const string VisualSettingsKey="visualizer-options-v1",VisualTokenKey="visualizer-token-v1";
 private readonly SemaphoreSlim visualGate=new(1,1);
 private readonly Dictionary<string,Task<WaveformData?>> visualWaves=new();
 private static readonly JsonSerializerOptions VisualJson=new(JsonSerializerDefaults.Web);
 private static async Task<byte[]> ReadVisualAssetAsync(string name,CancellationToken ct){
  var path=Path.Combine(AppContext.BaseDirectory,"Visualizer",name);
  if(File.Exists(path))return await File.ReadAllBytesAsync(path,ct);
  await using var embedded=typeof(LibraryServer).Assembly.GetManifestResourceStream("Cratebase.Server.Web."+name)??throw new FileNotFoundException();
  using var bytes=new MemoryStream();await embedded.CopyToAsync(bytes,ct);return bytes.ToArray();
 }
 public async Task<VisualizerOptions> ReadVisualizerOptionsAsync(CancellationToken ct=default)=>JsonSerializer.Deserialize<VisualizerOptions>(await collaborationState!.ReadAsync(VisualSettingsKey,ct)??"{}",VisualJson)??new();
 public async Task SaveVisualizerOptionsAsync(VisualizerOptions options,CancellationToken ct=default){options.Validate();await collaborationState!.WriteAsync(VisualSettingsKey,JsonSerializer.Serialize(options,VisualJson),ct);}
 public async Task<string> CreateVisualizerAsync(CancellationToken ct=default){
  if(!IsRunning||activeSettings==null||collaborationState==null)throw new InvalidOperationException("Cratebase-Server zuerst starten.");
  await visualGate.WaitAsync(ct);try{var token=await collaborationState.ReadAsync(VisualTokenKey,ct);if(string.IsNullOrEmpty(token)){token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));await collaborationState.WriteAsync(VisualTokenKey,token,ct);}return $"{(string.IsNullOrEmpty(activeSettings.CertificatePath)?"http":"https")}://127.0.0.1:{activeSettings.Port}/visualizer/{token}/";}finally{visualGate.Release();}
 }
 public async Task RevokeVisualizerAsync(CancellationToken ct=default){await visualGate.WaitAsync(ct);try{await collaborationState!.WriteAsync(VisualTokenKey,"",ct);}finally{visualGate.Release();}}
 internal sealed record VisualSelection(long? TrackId,string Identity,string Title,string Artist,double PositionMs,double DurationMs,bool Playing,double Rate=1);
 internal static VisualSelection SelectRoomVisual(CollabRoomState room){
  var id=room.Track?.Id;var title=room.Track?.Title??"";var artist=room.Track?.Artist??"";var position=room.PositionMs;double duration=room.Track?.DurationMs??0;double rate=1;var occurrence=room.Index>=0&&room.Index<room.Queue.Length?room.Queue[room.Index].Id.ToString():"";
  if(room.Mix is {} mix&&position>=mix.Markers.TradeMs&&room.Queue.Skip(room.Index+1).FirstOrDefault() is {} next){occurrence=next.Id.ToString();id=next.TrackId;title=next.Title;artist=next.Artist;var relative=position-mix.Markers.StartMs;position=mix.Markers.IncomingMs+(mix.TimingAnchors is {Length:>=24} anchors?ElasticKickAlignment.Interpolate(anchors,relative):relative*mix.Tempo);rate=mix.Tempo;}
  return new(id,OpaqueVisualIdentity(id,occurrence),title,artist,position,duration,room.Playing,rate);
 }
 private static string OpaqueVisualIdentity(long? id,string occurrence)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("visual-track|"+id+"|"+occurrence)))[..24];
 private async Task<VisualSelection> VisualSelectionAsync(VisualizerOptions options,CancellationToken ct){
  var root=options.RoomRoot??Collaboration?.DesktopRoomRoot;
  if(root.HasValue&&(!options.Desktop||playback?.IsFollowingRoom==true)){
   var selection=SelectRoomVisual(await ReadListeningRoomAsync(root.Value,ct:ct));
   if(selection.TrackId is {} id&&await tracks.GetByIdAsync(id,ct) is {} track)selection=selection with{DurationMs=track.DurationMs};return selection;
  }
  if(playback==null)return new(null,"","","",0,0,false);
  var local=await playback.ReadAsync(ct);var t=local.TrackId is {} localId?await tracks.GetByIdAsync(localId,ct):null;
  return new(t?.Id,OpaqueVisualIdentity(t?.Id,"desktop"),t?.DisplayTitle??"",t?.DisplayArtist??"",local.PositionMs,local.DurationMs,local.Playing);
 }
 private async Task HandleVisualizerAsync(HttpContext context){
  context.Response.Headers.CacheControl="no-store";context.Response.Headers["Referrer-Policy"]="no-referrer";context.Response.Headers["X-Robots-Tag"]="noindex, nofollow";
  var parts=(context.Request.Path.Value??"").Split('/',StringSplitOptions.RemoveEmptyEntries);var saved=collaborationState==null?null:await collaborationState.ReadAsync(VisualTokenKey,context.RequestAborted);
  if(parts.Length is <2 or >3||saved?.Length!=64||parts[1].Length!=64||!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(parts[1]),Encoding.ASCII.GetBytes(saved))){context.Response.StatusCode=404;return;}
  if(!HttpMethods.IsGet(context.Request.Method)){context.Response.StatusCode=405;return;}
  context.Response.Headers["Content-Security-Policy"]="default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; connect-src 'self' wss://irc-ws.chat.twitch.tv https://api.betterttv.net https://api.frankerfacez.com https://7tv.io; img-src 'self' data: https://static-cdn.jtvnw.net https://cdn.betterttv.net https://cdn.frankerfacez.com https://cdn.7tv.app; frame-ancestors 'self'";
  var endpoint=parts.Length==2?"index":parts[2];
  if(endpoint=="assets-version"){
   using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);foreach(var name in new[]{"visualizer.html","visualizer.js","visualizer.css","visualizer-mesh.js","visualizer-controls.js","visualizer-chat.js","visualizer-wow.js"})hash.AppendData(await ReadVisualAssetAsync(name,context.RequestAborted));
   context.Response.ContentType="text/plain";await context.Response.WriteAsync(Convert.ToHexString(hash.GetHashAndReset()),context.RequestAborted);return;
  }
  if(endpoint is "index" or "visualizer.js" or "visualizer.css" or "visualizer-mesh.js" or "visualizer-controls.js" or "visualizer-chat.js" or "visualizer-wow.js"){
   var name=endpoint=="index"?"visualizer.html":endpoint;context.Response.ContentType=name.EndsWith("js")?"text/javascript":name.EndsWith("css")?"text/css":"text/html; charset=utf-8";await context.Response.Body.WriteAsync(await ReadVisualAssetAsync(name,context.RequestAborted),context.RequestAborted);return;
  }
  if(endpoint is not("state" or "wave")){context.Response.StatusCode=404;return;}
  var options=await ReadVisualizerOptionsAsync(context.RequestAborted);var selection=await VisualSelectionAsync(options,context.RequestAborted);
  if(endpoint=="state"){
   var features=!selection.Playing?AudioVisualFrame.Silent:options.Desktop?playback?.ReadVisuals()??AudioVisualFrame.Silent:options.RoomRoot is {} visualRoot?Collaboration?.ReadRadioVisuals(visualRoot)??AudioVisualFrame.Silent:AudioVisualFrame.Silent;
   await context.Response.WriteAsJsonAsync(new{identity=selection.Identity,title=selection.Title,artist=selection.Artist,positionMs=selection.PositionMs,durationMs=selection.DurationMs,playing=selection.Playing,rate=selection.Rate,serverUtc=DateTime.UtcNow,options=new{options.Effect,options.Mode,options.Palette,options.Motion,options.Brightness,options.Reaction,options.ReducedMotion,options.Static,options.Transparent,options.Fps,options.ShowTitle,options.ShowWave,options.ChatMask,options.Title,options.Wave,options.Mask,options.TwitchChannel,options.ShowTwitchChat,options.EmoteWall,options.AnimateEmotes,options.Bttv,options.Ffz,options.SevenTv,options.WallArea,options.WallSize,options.WallDensity,options.WowTheme,options.WowDim,options.WowEdge,options.WowBandY,options.WowHeaderHeight,options.WowChatFx,options.WowChatFont,options.WowBand,options.WowVortex,options.ChatEdge,options.MinimapVisualizer,options.MinimapFragments,options.Minimap,options.WowShowLabel,options.WowLabel},audio=new{features.Bass,features.Mid,features.High,features.Level,features.Spectrum}},context.RequestAborted);return;
  }
  if(context.Request.Query["identity"]!=selection.Identity||selection.TrackId is not {} trackId){context.Response.StatusCode=404;return;}
  Task<WaveformData?> task;await visualGate.WaitAsync(context.RequestAborted);try{
   if(!visualWaves.TryGetValue(selection.Identity,out task!)){
    var track=await tracks.GetByIdAsync(trackId,context.RequestAborted)??throw new KeyNotFoundException();var root=(await roots.GetAllAsync(context.RequestAborted)).First(r=>r.Id==track.LibraryRootId);var path=ContainedPath(root.Path,track.RelativePath);
    if(visualWaves.Count>=8)foreach(var old in visualWaves.Where(p=>p.Value.IsCompleted).Select(p=>p.Key).Take(4).ToArray())visualWaves.Remove(old);
    if(visualWaves.Count>=8){context.Response.StatusCode=429;return;}
    task=Task.Run(()=>new FfmpegWaveformGenerator(activeSettings!.FfmpegPath,1600).GenerateAsync(path));visualWaves[selection.Identity]=task;
   }
  }finally{visualGate.Release();}
  if(!task.IsCompleted){context.Response.StatusCode=202;return;}if(!task.IsCompletedSuccessfully){_=task.Exception;context.Response.StatusCode=422;return;}
  await context.Response.WriteAsJsonAsync(new{identity=selection.Identity,durationMs=task.Result?.DurationMs??0,wave=task.Result?.Columns.Select(c=>new[]{c.Low,c.Mid,c.High}).ToArray()},context.RequestAborted);
 }
}
