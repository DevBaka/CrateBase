using System.Globalization;
using Microsoft.AspNetCore.Http;
using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
 private async Task HandleMixWaveAsync(HttpContext context,CollabGrant grant,PlaylistNode[] scope){
  if(!grant.Rights.Stream||!grant.Rights.ListenTogether)throw new UnauthorizedAccessException();var ct=context.RequestAborted;if(await ProxyTransitionRouteAsync(context,grant,ct))return;var key=context.Request.Query["key"].ToString();var lane=context.Request.Query["lane"].ToString();if(lane is not("A" or "B"))throw new ArgumentException("Spur fehlt.");RoomMixResult result;
  await roomGate.WaitAsync(ct);try{if(!rooms.TryGetValue(grant.RootId,out var room)||room.MixJob?.IsCompletedSuccessfully!=true||room.MixJob.Result.Info.Key!=key)throw new KeyNotFoundException("Übergang gewechselt.");result=room.MixJob.Result;}finally{roomGate.Release();}
  await ListeningTrack(result.Info.TrackId,grant,scope,ct);await ListeningTrack(result.Info.NextTrackId,grant,scope,ct);
  var duration=lane=="A"?result.DurationA:result.DurationB;var detail=lane=="A"?result.DetailA:result.DetailB;var peaks=lane=="A"?result.WaveA:result.WaveB;
  if(!double.TryParse(context.Request.Query["from"],NumberStyles.Float,CultureInfo.InvariantCulture,out var from)||!double.TryParse(context.Request.Query["to"],NumberStyles.Float,CultureInfo.InvariantCulture,out var to)||!double.IsFinite(from)||!double.IsFinite(to)||to<=from)throw new ArgumentException("Ausschnitt ungültig.");from=Math.Clamp(from,0,duration);to=Math.Clamp(to,0,duration);if(to<=from)throw new ArgumentException("Ausschnitt außerhalb der Spur.");
  var count=2048;var wave=new float[count][];var size=detail?.Columns.Count??peaks.Length;if(size==0)throw new KeyNotFoundException("Waveform wird vorbereitet.");
  for(var i=0;i<count;i++){var lo=Math.Clamp((int)((from+(to-from)*i/count)/duration*size),0,size-1);var hi=Math.Clamp((int)Math.Ceiling((from+(to-from)*(i+1)/count)/duration*size),lo+1,size);float l=0,m=0,h=0;for(var n=lo;n<hi;n++){if(detail!=null){var c=detail.Columns[n];l=Math.Max(l,c.Low);m=Math.Max(m,c.Mid);h=Math.Max(h,c.High);}else{l=Math.Max(l,peaks[n][0]);m=Math.Max(m,peaks[n][1]);h=Math.Max(h,peaks[n][2]);}}wave[i]=[l,m,h];}
  await context.Response.WriteAsJsonAsync(new{key,lane,fromMs=from,toMs=to,wave},ct);
 }
}
