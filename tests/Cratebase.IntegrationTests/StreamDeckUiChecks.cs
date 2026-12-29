using System.Reflection;
using System.Text.Json;
using Avalonia.Threading;
using Cratebase.App.Desktop.Views;
using Cratebase.App.Desktop.ViewModels;
using Cratebase.Core.Models;
using Cratebase.Core.Abstractions;
using Cratebase.Data.Repositories;
internal static class StreamDeckUiChecks
{
 public static void Run(WorkspaceWindow window,WorkspacePlayer player,TrackRepository tracks,PlaylistRepository playlists,ILibraryQuery query){
  var method=typeof(WorkspaceWindow).GetMethod("HandleStreamDeckAsync",BindingFlags.Instance|BindingFlags.NonPublic)!;
  void Complete(Task task){var end=DateTime.UtcNow.AddSeconds(12);while(!task.IsCompleted){Dispatcher.UIThread.RunJobs();if(DateTime.UtcNow>end)throw new TimeoutException("Stream Deck UI command");Thread.Sleep(10);}task.GetAwaiter().GetResult();}
  JsonElement Call(object command){var request=JsonSerializer.SerializeToElement(command);var task=(Task<object>)method.Invoke(window,[request,CancellationToken.None])!;Complete(task);return JsonSerializer.SerializeToElement(task.GetAwaiter().GetResult(),new JsonSerializerOptions(JsonSerializerDefaults.Web));}
  var track=player.CurrentTrack??throw new Exception("Missing Stream Deck fixture track");
  var before=tracks.GetByIdAsync(track.Id).GetAwaiter().GetResult()!.Funny;Call(new{action="tag",field="funny",trackId=track.Id});
  Check(tracks.GetByIdAsync(track.Id).GetAwaiter().GetResult()!.Funny!=before,"Stream Deck tags use the actual desktop player and persist in the existing tag workflow");
  var setFlag=typeof(WorkspaceWindow).GetMethod("SetFlag",BindingFlags.Instance|BindingFlags.NonPublic)!;foreach(var field in new[]{"love","sadlove","happylove"})Complete((Task)setFlag.Invoke(window,[new long[]{track.Id},field,false])!);
  Call(new{action="tag",field="sadlove",trackId=track.Id});var love=tracks.GetByIdAsync(track.Id).GetAwaiter().GetResult()!;Check(love.Sadlove&&love.Love,"A Love subtype also marks its parent tag");Call(new{action="tag",field="happylove",trackId=track.Id});love=tracks.GetByIdAsync(track.Id).GetAwaiter().GetResult()!;Check(love.Happylove&&!love.Sadlove,"Choosing another subtype replaces the previous own subtype");Call(new{action="tag",field="love",trackId=track.Id});love=tracks.GetByIdAsync(track.Id).GetAwaiter().GetResult()!;Check(!love.Love&&!love.Happylove&&!love.Sadlove,"Removing a parent tag clears its own subtypes as in the desktop tag menu");
  var state=Call(new{action="state"});Check(state.GetProperty("trackId").GetInt64()==track.Id&&!state.ToString().Contains("relativePath",StringComparison.OrdinalIgnoreCase),"Controller state exposes current song and tag state without library paths or room secrets");
  try{Call(new{action="tag",field="funny",trackId=track.Id+1000000});throw new Exception("Stale keypress changed another song");}catch(InvalidOperationException){Check(true,"A stale physical keypress cannot tag a newly loaded track");}
  var originalVolume=player.Volume;player.Volume=97;Call(new{action="volume",delta=5});Check(player.Volume==100,"Volume-up clamps at 100 percent");Call(new{action="volume",delta=-12.5});Check(player.Volume==87.5,"Configured fractional volume steps are applied relative to current volume");player.Volume=originalVolume;
  var list=playlists.CreateAsync("Stream Deck target",PlaylistNodeType.Playlist,null).GetAwaiter().GetResult();
  Call(new{action="playlist",playlistId=list.Id,trackId=track.Id});Call(new{action="playlist",playlistId=list.Id,trackId=track.Id});
  var rows=query.QueryAsync(new(new(LibraryTargetKind.Playlist,list.Name,list.Id))).GetAwaiter().GetResult();Check(rows.Count(t=>t.Id==track.Id)==1,"Configured playlist target receives the current song exactly once");
  var catalog=Call(new{action="catalog"});Check(catalog.GetProperty("playlists").EnumerateArray().Any(p=>p.GetProperty("id").GetInt64()==list.Id)&&catalog.GetProperty("tags").EnumerateArray().Any(t=>t.GetProperty("key").GetString()=="custom1"),"Property inspector catalog contains real playlist IDs and custom tags");
  var commands=new List<string>();player.FollowRoom(track,"fixture-room.wav",1000,true,(command,_)=>{commands.Add(command);return Task.CompletedTask;});Call(new{action="next"});Call(new{action="previous"});Call(new{action="toggle"});Dispatcher.UIThread.RunJobs();Check(commands.Contains("next")&&commands.Contains("previous")&&(commands.Contains("pause")||commands.Contains("resume")),"Stream Deck transport reaches the existing shared-room controller");
 }
 private static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS: "+label);}
}
