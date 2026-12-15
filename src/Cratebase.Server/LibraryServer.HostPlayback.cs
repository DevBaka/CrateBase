namespace Cratebase.Server;
public sealed partial class LibraryServer
{
    public Task QueueRoomTracksAsync(IReadOnlyList<long> ids,bool play=false,CancellationToken ct=default)=>Collaboration!=null&&activeSettings!=null?Collaboration.QueueHostSelection(ids,play,_cache,activeSettings,ct):throw new InvalidOperationException("Server ist nicht gestartet.");
    private CancellationTokenSource? hostAudioLifetime;private Task? hostAudioTask;
    private void StartHostPlayback(ServerSettings settings)
    {
        if(playback==null||Collaboration==null)return;
        hostAudioLifetime=new();var ct=hostAudioLifetime.Token;
        hostAudioTask=Task.Run(async()=>{var following=false;var lastErrorSavedUtc=DateTime.MinValue;while(!ct.IsCancellationRequested)
        {try{var room=await Collaboration.ReadHostRoom(_cache,settings,ct);if(room is {} next){following=true;await playback.FollowRoomClockAsync(next.Track,next.Path,next.State.PositionMs,next.State.ServerUtc,next.State.ContinuousAudioKey,next.State.Playing,(command,token)=>Collaboration.ControlHostRoom(command,_cache,settings,token),ct,next.Continuation);Collaboration.HostPresence((await playback.ReadAsync(ct)).Playing);}else if(following){following=false;await playback.FollowRoomAsync(null,null,0,false,null,ct);}var presence=await playback.ReadAsync(ct);var presenceTrack=presence.TrackId is {} tid?await tracks.GetByIdAsync(tid,ct):null;Collaboration.HostPresence(presence.Playing,presenceTrack?.DisplayTitle,presenceTrack?.DisplayArtist);}catch(OperationCanceledException) when(ct.IsCancellationRequested){break;}catch(Exception ex){
            // A failed status/database poll must not tear down healthy audio.
            // Explicit output changes and access failures still release it.
            if(ex is UnauthorizedAccessException or KeyNotFoundException){if(following){await playback.FollowRoomAsync(null,null,0,false,null,ct);following=false;}}
            if(collaborationState!=null&&DateTime.UtcNow-lastErrorSavedUtc>TimeSpan.FromSeconds(10)){
                lastErrorSavedUtc=DateTime.UtcNow;try{await collaborationState.WriteAsync("host-playback-last-error-v1",System.Text.Json.JsonSerializer.Serialize(new{Utc=DateTime.UtcNow,Kind=ex.GetType().Name,Message=ex.Message.Length>400?ex.Message[..400]:ex.Message}),ct);}catch(Exception){}
            }
        }try{await Task.Delay(500,ct);}catch(OperationCanceledException){break;}}},ct);
    }
    private async Task StopHostPlayback(){hostAudioLifetime?.Cancel();if(hostAudioTask!=null)try{await hostAudioTask;}catch(OperationCanceledException){}hostAudioLifetime?.Dispose();hostAudioLifetime=null;hostAudioTask=null;if(playback!=null)await playback.FollowRoomAsync(null,null,0,false,null,CancellationToken.None);}
}


