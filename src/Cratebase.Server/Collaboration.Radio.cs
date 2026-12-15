using System.Diagnostics;
using Cratebase.Analysis;
using Cratebase.Core.Abstractions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private sealed record RadioClock(string Session,double PositionMs,DateTime CreatedUtc);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(long Root,Guid Grant,Guid Client),RadioClock> radioClocks=new();
    private async Task HandleRadioClockAsync(HttpContext context,CollabGrant grant){if(!grant.Rights.Stream||!grant.Rights.ListenTogether)throw new UnauthorizedAccessException();if(!Guid.TryParse(context.Request.Query["clock"],out var client))throw new ArgumentException("Audio-Uhr fehlt.");if(!radioClocks.TryGetValue((grant.RootId,grant.Id,client),out var clock))throw new KeyNotFoundException("Audio-Uhr wird vorbereitet.");await context.Response.WriteAsJsonAsync(clock,context.RequestAborted);}
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long,ContinuousRoomPcmStream> visualRadioInputs=new();
    internal Cratebase.Core.Models.AudioVisualFrame ReadRadioVisuals(long root)=>visualRadioInputs.TryGetValue(root,out var input)?input.Visuals.Read(input.ClockMillisecondsAt(DateTime.UtcNow)):Cratebase.Core.Models.AudioVisualFrame.Silent;
    private readonly SemaphoreSlim radioListeners=new(16,16);
    private async Task HandleRadioAsync(HttpContext context,CollabGrant grant,StreamCache cache,ServerSettings settings,string key)
    {
        if(!settings.ContinuousRoomAudioEnabled||!grant.Rights.Stream||!grant.Rights.ListenTogether)throw new UnauthorizedAccessException("Gemeinsames Hören nicht freigegeben.");
        if(!Guid.TryParseExact(key,"N",out _))throw new ArgumentException("Hörsession ungültig.");
        var bitrate=int.TryParse(context.Request.Query["bitrate"],out var requested)?requested:160;if(!StreamCache.Bitrates.Contains(bitrate))throw new ArgumentException("Ungültige Qualität.");
        if(!await radioListeners.WaitAsync(0,context.RequestAborted)){context.Response.StatusCode=429;return;}
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);var ct=lifetime.Token;
        var presenceConnection=Guid.NewGuid();var presenceClient=Guid.TryParse(context.Request.Query["presence"],out var parsedPresence)?parsedPresence:(Guid?)null;
        try
        {
            async Task<(CollabRoomState State,string Path,RoomAudioContinuation? Continuation)> Source()
            {
                var response=await LocalRoom(grant,null,cache,settings,ct);
                if(response.ContinuousAudioKey!=key||response.Track==null)throw new OperationCanceledException("Hörsession gewechselt.",ct);
                var track=await tracks.GetByIdAsync(response.Track.Id,ct)??throw new IOException("Track nicht mehr verfügbar.");
                var root=(await roots.GetAllAsync(ct)).First(r=>r.Id==track.LibraryRootId);var path=LibraryServer.ContainedPath(root.Path,track.RelativePath);
                await roomGate.WaitAsync(ct);try{if(response.Mix!=null&&response.PositionMs>=response.Mix.Markers.StartMs&&rooms.TryGetValue(grant.RootId,out var room)&&room.MixJob?.IsCompletedSuccessfully==true&&room.MixJob.Result.Info.Key==response.Mix.Key)path=room.MixJob.Result.File;}finally{roomGate.Release();}
                return (response,path,await AudioContinuation(grant,response,ct));
            }
            var initial=await Source();
            if(presenceClient is {} participant)RadioPresence((grant.RootId,grant.Id,participant),presenceConnection,true);
            if(Guid.TryParse(context.Request.Query["clock"],out var clockId)){
                foreach(var old in radioClocks.Where(p=>p.Value.CreatedUtc<DateTime.UtcNow.AddMinutes(-10)))radioClocks.TryRemove(old.Key,out _);
                if(radioClocks.Count<256)radioClocks[(grant.RootId,grant.Id,clockId)]=new(key,initial.State.AudioPositionMs??0,DateTime.UtcNow);
            }
            using var input=new ContinuousRoomPcmStream(settings.FfmpegPath,initial.Path,initial.State.PositionMs,initial.State.ServerUtc,initial.State.Playing);
            visualRadioInputs[grant.RootId]=input;
            void Schedule((CollabRoomState State,string Path,RoomAudioContinuation? Continuation) snapshot)=>input.ScheduleNext(snapshot.Continuation?.Path,snapshot.Continuation?.AtPositionMs??0,snapshot.State.PositionMs,snapshot.Continuation?.PositionMs??0,snapshot.State.ServerUtc);
            Schedule(initial);
            var start=new ProcessStartInfo(settings.FfmpegPath){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in new[]{"-nostdin","-v","error","-f","f32le","-ar","44100","-ac","2","-i","pipe:0","-threads","2","-c:a","libmp3lame","-b:a",bitrate+"k","-write_xing","0","-id3v2_version","0","-flush_packets","1","-f","mp3","pipe:1"})start.ArgumentList.Add(arg);
            using var encoder=Process.Start(start)??throw new IOException("Radio-Encoder konnte nicht starten.");
            var diagnostic=encoder.StandardError.ReadToEndAsync();
            var feed=Task.Run(async()=>{try{await input.CopyToAsync(encoder.StandardInput.BaseStream,ct);}finally{try{encoder.StandardInput.Close();}catch(IOException){}}},ct);
            var updates=Task.Run(async()=>
            {
                try{
                    DateTime? readFailedSince=null;
                    while(!ct.IsCancellationRequested){
                        await Task.Delay(400,ct);
                        try{var next=await Source();input.Update(next.Path,next.State.PositionMs,next.State.ServerUtc,next.State.Playing);Schedule(next);readFailedSince=null;}
                        catch(IOException){
                            // A short metadata/cache read failure must not tear
                            // down the already flowing audio response. Revoked
                            // access and replaced room identities still fail
                            // immediately through their distinct exceptions.
                            readFailedSince??=DateTime.UtcNow;
                            if(DateTime.UtcNow-readFailedSince>TimeSpan.FromSeconds(5))throw;
                        }
                    }
                }
                catch(Exception ex) when(ex is OperationCanceledException or IOException or UnauthorizedAccessException or KeyNotFoundException or InvalidOperationException){lifetime.Cancel();input.Dispose();}
            },ct);
            try
            {
                context.Response.ContentType="audio/mpeg";context.Response.Headers.CacheControl="no-store";context.Response.Headers["Accept-Ranges"]="none";
                context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
                var buffer=new byte[4096];int count;while((count=await encoder.StandardOutput.BaseStream.ReadAsync(buffer,ct))>0){await context.Response.Body.WriteAsync(buffer.AsMemory(0,count),ct);await context.Response.Body.FlushAsync(ct);}
            }
            catch(OperationCanceledException){}
            catch(IOException) when(context.RequestAborted.IsCancellationRequested){}
            finally
            {
                if(visualRadioInputs.TryGetValue(grant.RootId,out var visualInput)&&ReferenceEquals(visualInput,input))visualRadioInputs.TryRemove(grant.RootId,out _);
                lifetime.Cancel();input.Dispose();try{if(!encoder.HasExited)encoder.Kill(true);}catch(InvalidOperationException){}
                try{await Task.WhenAll(feed,updates);}catch(Exception ex) when(ex is OperationCanceledException or IOException or ObjectDisposedException){}
                await diagnostic;
            }
        }
        catch(OperationCanceledException){if(!context.Response.HasStarted&&!context.RequestAborted.IsCancellationRequested)context.Response.StatusCode=404;}
        finally{if(presenceClient is {} participant)RadioPresence((grant.RootId,grant.Id,participant),presenceConnection,false);radioListeners.Release();}
    }
}
