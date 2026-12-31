using System.Text.Json;
using Avalonia.Threading;
using Cratebase.Core.Models;
using Cratebase.Core.Abstractions;
namespace Cratebase.App.Desktop.Views;
public sealed partial class WorkspaceWindow {
 private sealed record PlaybackResume(bool Shared,long? Room,long TrackId,long Position,bool Playing,double Volume,bool Shuffle,long[] Queue,TrackQuery? Query,int Offset,Guid? History=null,string SourceLabel="Desktop",LibraryTarget? HistoryTarget=null);
 private DispatcherTimer? resumeTimer;private bool resumeReady;
 private async Task SavePlaybackResumeAsync(){
  if(!resumeReady)return;
  var track=_player.CurrentTrack;var snapshot=track==null?null:new PlaybackResume(_player.FollowingRoom,_server?.Collaboration?.DesktopRoomRoot,track.Id,(long)Math.Max(0,_player.VisualPositionMs),_player.PlaybackStatus==PlaybackState.Playing,_player.Volume,_player.ShuffleEnabled,_player.Queue.Select(t=>t.Id).Take(1000).ToArray(),_soloPlaybackQuery,_soloPlaybackOffset,_desktopListeningSession,_listeningSource,_listeningTarget);
  await _state.WriteAsync("desktop-playback-resume-v1",JsonSerializer.Serialize(snapshot));
 }
 private async Task RestorePlaybackResumeAsync(){
  try{
   var saved=JsonSerializer.Deserialize<PlaybackResume>(await _state.ReadAsync("desktop-playback-resume-v1")??"null");if(saved==null||saved.Position<0||!double.IsFinite(saved.Volume)||saved.Queue==null||saved.Queue.Length>1000)return;
   _player.Volume=Math.Clamp(saved.Volume,0,100);_player.ShuffleEnabled=saved.Shuffle;
   if(_server?.Collaboration?.DesktopRoomRoot!=null)return;
   if(saved.Shared&&_server?.Collaboration is {} profile&&(await profile.ReadAsync()).DesktopShared==false)return;
   if(saved.Shared){if(saved.Room is {} root&&_server?.IsRunning==true)await _server.SetListeningModeAsync(true,_server.Collaboration!.HostPublicPresence,selectedRoot:root);return;}
   if(_player.FollowingRoom&&_server!=null){await _server.ReleaseAudioDeviceAsync("desktop");_player.FollowRoom(null,null,0,false,null);}
   var track=await _tracks.GetByIdAsync(saved.TrackId);if(track==null)return;var folder=(await _roots.GetAllAsync()).FirstOrDefault(r=>r.Id==track.LibraryRootId);if(folder==null||!File.Exists(Path.Combine(folder.Path,track.RelativePath))){Status("Vorheriger Track ist nicht erreichbar; Wiedergabe nicht automatisch ersetzt.");return;}
   var queue=new List<Track>();foreach(var id in saved.Queue){if(await _tracks.GetByIdAsync(id) is {} item)queue.Add(item);}if(queue.All(t=>t.Id!=track.Id))queue.Insert(0,track);
   _soloPlaybackQuery=saved.Query;_soloPlaybackOffset=saved.Offset;_soloPlaybackPool=null;_desktopListeningSession=saved.History;_listeningSource=saved.SourceLabel;_listeningTarget=saved.HistoryTarget;
   await _player.RestorePlaybackAsync(track,queue,saved.Position,saved.Playing);if(saved.Query!=null)_player.SetContinuation(ContinueSoloAsync);Status("Wiedergabe an der gespeicherten Position fortgesetzt.");
  }catch(JsonException){Status("Gespeicherte Wiedergabe konnte nicht gelesen werden.");}
  finally{resumeReady=true;resumeTimer=new(){Interval=TimeSpan.FromSeconds(5)};var saving=false;resumeTimer.Tick+=async(_,_)=>{if(saving||_closing)return;saving=true;try{await Safe(SavePlaybackResumeAsync);}finally{saving=false;}};resumeTimer.Start();}
 }
}
