using Cratebase.Core.Models;
using Cratebase.Data.Repositories;
using Cratebase.Server;
internal static class RadioSourceSelectionChecks
{
 public static async Task RunAsync(LibraryServer server,TrackRepository tracks,PlaylistRepository lists,long library,long room,long first,string file,string directory,ServerSettings settings){
  async Task<long> Add(string name,string genre,double bpm){File.Copy(file,Path.Combine(directory,name+".wav"));return await tracks.UpsertAsync(new(){LibraryRootId=library,RelativePath=name+".wav",Title=name,Artist="Source selection fixture",GenreRaw=genre,Bpm=bpm,DurationMs=45000});}
  var unrelated=await Add("Unrelated genre but closest tempo","Rock",128);var far=await Add("Same genre farther tempo","Techno",130);var near=await Add("Same genre closest tempo","Techno",129);
  var list=await lists.CreateAsync("Selection source",PlaylistNodeType.Playlist,null);await lists.AddTracksAsync(list.Id,[first,unrelated,far,near]);
  var source=new TrackQuery(new(LibraryTargetKind.Playlist,"Selection source",PlaylistId:list.Id));
  await server.Collaboration!.EnableSharedAsync(room,Path.Combine(directory,"selection-shared"));var cache=new StreamCache(Path.Combine(directory,"selection-cache"));
  async Task Start()=>await server.Collaboration.NativePlayAsync(new(first,source,"dj","off"),cache,settings,default,room);
  async Task<CollabRoomState> End(){var before=await server.ReadListeningRoomAsync(room);await server.ReadListeningRoomAsync(room,new("seek",before.Revision,Guid.NewGuid(),PositionMs:before.Track!.DurationMs-30));await Task.Delay(70);return await server.ReadListeningRoomAsync(room);}
  await Start();var second=await End();Check(second.Track?.Id==near,"Natural source exhaustion selects a matching genre before an unrelated nearest-BPM file without requiring a prefilled queue");
  await Start();var afterSourceChange=await End();Check(afterSourceChange.Track?.Id==far,"Restarting a source retains room-wide recording memory and selects the unheard compatible song");
 }
 private static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS: "+label);}
}
