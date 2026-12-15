using System.Net.Http.Json;
using Cratebase.Core.Models;
using Cratebase.Data.Repositories;
using Cratebase.Server;
internal static class SourceCycleChecks
{
 public static async Task RunAsync(LibraryServer server,Collaboration collab,TrackRepository tracks,PlaylistRepository lists,long library,long room,long playlist,long first,string path,string directory,ServerSettings settings,HttpClient? audioClient=null){
  void Audio(string file,double frequency){using var w=new BinaryWriter(File.Create(file));const int rate=44100,count=rate*8;w.Write("RIFF"u8);w.Write(36+count*2);w.Write("WAVEfmt "u8);w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(rate);w.Write(rate*2);w.Write((short)2);w.Write((short)16);w.Write("data"u8);w.Write(count*2);for(var n=0;n<count;n++)w.Write((short)(8000*Math.Sin(n*2*Math.PI*frequency/rate)));}
  Audio(Path.Combine(directory,"cycle-b.wav"),237);var second=await tracks.UpsertAsync(new(){LibraryRootId=library,RelativePath="cycle-b.wav",Title="Second scoped track",Artist="Fixture",GenreRaw="Techno",Bpm=128,DurationMs=8000});await lists.AddTracksAsync(playlist,[second]);
  Audio(Path.Combine(directory,"outside.wav"),913);var outside=await tracks.UpsertAsync(new(){LibraryRootId=library,RelativePath="outside.wav",Title="Outside source",Artist="Fixture",GenreRaw="Techno",Bpm=128,DurationMs=8000});
  // Multiple files of one recording must not increase the apparent source
  // size or allow that recording to recur before the distinct alternative.
  File.Copy(path,Path.Combine(directory,"first-copy.wav"));var firstTrack=(await tracks.GetByIdAsync(first))!;
  var firstCopy=await tracks.UpsertAsync(new(){LibraryRootId=library,RelativePath="first-copy.wav",Title=firstTrack.Title,Artist=firstTrack.Artist,DurationMs=firstTrack.DurationMs,Bpm=128,GenreRaw="Techno"});await lists.AddTracksAsync(playlist,[firstCopy]);
  await collab.EnableSharedAsync(room,Path.Combine(directory,"shared-cycle"));var cache=new StreamCache(Path.Combine(directory,"streams"));var query=new TrackQuery(new(LibraryTargetKind.Playlist,"Cycle scope",PlaylistId:playlist));
  Task<CollabRoomState> State(CollabRoomCommand? command=null)=>server.ReadListeningRoomAsync(room,command);
  async Task Act(string action,double? position=null){var before=await State();await State(new(action,before.Revision,Guid.NewGuid(),PositionMs:position));}
  async Task<CollabRoomState> End(){var before=await State();await Act("seek",before.Track!.DurationMs-30);await Task.Delay(70);return await State();}
  if(audioClient!=null){
   settings.ContinuousRoomAudioEnabled=true;
   await collab.NativePlayAsync(new(first,query,"dj","genre"),cache,settings,default,room);var initial=await State();var key=initial.ContinuousAudioKey!;
   using var lifetime=new CancellationTokenSource(TimeSpan.FromSeconds(60));using var response=await audioClient.GetAsync($"/web/api/room-radio/{key}?bitrate=320",HttpCompletionOption.ResponseHeadersRead,lifetime.Token);response.EnsureSuccessStatusCode();await using var body=await response.Content.ReadAsStreamAsync(lifetime.Token);using var encoded=new MemoryStream();var receipt=new LiveMp3Receipt();var copy=receipt.CopyAsync(body,encoded,lifetime.Token);
   var changes=0;var prior=first;
   try{while(changes<4){await Task.Delay(100,lifetime.Token);var next=await State();if(!next.Playing||next.Track==null||next.ContinuousAudioKey!=key)throw new Exception("Cycling stopped or replaced the live audio session");if(next.Track.Id!=prior){if(next.Track.Id!=first&&next.Track.Id!=second&&next.Track.Id!=firstCopy)throw new Exception("Source escape");prior=next.Track.Id;changes++;Console.WriteLine("AUDIO CYCLE HANDOFF "+changes+"/4; incoming "+next.PositionMs.ToString("0")+" ms");}}await Task.Delay(500,lifetime.Token);}finally{lifetime.Cancel();try{await copy;}catch(OperationCanceledException){}}
   if(receipt.MaxDeficitMs>200||receipt.Frames<500)throw new Exception("Source cycle starved HTTP audio: "+receipt.MaxDeficitMs);
   Console.WriteLine("PASS: Four source-cycle handoffs keep one continuous HTTP audio stream; deficit "+receipt.MaxDeficitMs.ToString("0")+" ms");return;
  }
  await collab.NativePlayAsync(new(first,query,"dj","off"),cache,settings,default,room);var history=(await State()).HistorySessionId;var previous=first;
  for(var n=0;n<6;n++){var next=await End();Check(next.Playing&&next.Track?.Id is {} id&&(id==first||id==second||id==firstCopy)&&!PlaybackIdentity.Same(await tracks.GetByIdAsync(previous),await tracks.GetByIdAsync(id))&&id!=outside,"DJ source pass "+(n+1)+" continues in the same scope without an adjacent repeat (actual "+next.Track?.Id+", previous "+previous+", playing "+next.Playing+")");Check(next.HistorySessionId==history,"Source cycling preserves the existing listening history");previous=next.Track!.Id;}
  await Act("pause");var paused=await State();await Act("seek",paused.Track!.DurationMs-1);await Task.Delay(70);var still=await State();Check(!still.Playing&&still.Track?.Id==paused.Track.Id,"A paused source does not resume or advance itself when a pass ends");
  await lists.RemoveTrackAsync(playlist,firstCopy);await Act("clear");await collab.NativePlayAsync(new(first,query,"order","off"),cache,settings,default,room);Check((await End()).Track?.Id==second,"Ordinary ordered playback still follows its source order");var finished=await End();Check(!finished.Playing&&finished.Track==null,"Ordinary ordered playback keeps its explicit end-of-list behavior");
  await lists.RemoveTrackAsync(playlist,second);await lists.RemoveTrackAsync(playlist,firstCopy);Audio(Path.Combine(directory,"duplicate.wav"),431);var original=(await tracks.GetByIdAsync(first))!;var duplicate=await tracks.UpsertAsync(new(){LibraryRootId=library,RelativePath="duplicate.wav",Title=original.Title,Artist=original.Artist,GenreRaw="Techno",Bpm=128,DurationMs=8000});await lists.AddTracksAsync(playlist,[duplicate]);
  await collab.NativePlayAsync(new(first,query,"dj","off"),cache,settings,default,room);var noAlternate=await End();Check(!noAlternate.Playing&&noAlternate.Track==null,"A duplicate-only source does not loop the same recording consecutively");
  var revision=noAlternate.Revision;for(var n=0;n<5;n++)noAlternate=await State();Check(noAlternate.Revision==revision,"An unavailable next cycle backs off instead of repeatedly rebuilding an empty source");
 }
 private static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS: "+label);}
}
