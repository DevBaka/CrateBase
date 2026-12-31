using System.Text.Json;
using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class Collaboration {
 private sealed record SessionResume(Guid Host,long Root);
 private sealed record SessionTrackResume(long Track,SessionResume Source,long RemoteTrack,string? Hash);
 private sealed record SourceResume(Guid Grant,long Node,string Search,long Start,string? Options,string Label,LibraryTarget? NativeSource,int Offset,bool Exhausted,long[] Played,SessionResume? Session=null);
 private sealed record RoomResume(CollabRoomEntry[] Queue,int Index,bool Playing,double Position,string Mode,string Style,ShufflePreferences Preferences,LiveDjSettings Dj,SourceResume? Source,Dictionary<long,Guid> Origins,long[] NativeTracks,Guid? History,Guid? Logged,Track[]? Recent=null,SessionTrackResume[]? SessionTracks=null);
 private async Task SaveRoomResume(long root,Room room,bool force=false){
  if(!room.ResumeChecked)return;
  if(!force&&DateTime.UtcNow-room.ResumeSavedUtc<TimeSpan.FromSeconds(5))return;
  var now=DateTime.UtcNow;var index=room.Index;var position=room.Position(now);
  if(room.MixActive&&room.MixJob?.IsCompletedSuccessfully==true&&position>=room.MixJob.Result.Info.Markers.TradeMs&&index+1<room.Queue.Count){var mix=room.MixJob.Result.Info;position=mix.Markers.IncomingMs+(mix.TimingAnchors is {Length:>=24} anchors?Cratebase.Analysis.ElasticKickAlignment.Interpolate(anchors,position-mix.Markers.StartMs):(position-mix.Markers.StartMs)*mix.Tempo);index++;}
  var savedState=await ReadAsync();var s=room.Source;var source=s==null?null:new SourceResume(s.Grant,s.Node,s.Search,s.Start,s.Options,s.Label,s.NativeSource,s.Offset,s.Exhausted,s.Played.TakeLast(4096).ToArray(),s.SessionSourceId is {} session?await DescribeResumeSession(root,session,savedState):null);
  var retained=room.Queue.Select(e=>e.TrackId).ToHashSet();
  var origins=roomSources.Where(p=>p.Key.Item1==root&&retained.Contains(p.Key.Item2)&&p.Value!=nativeLibraryGrant?.Id).ToDictionary(p=>p.Key.Item2,p=>p.Value);
  var native=roomSources.Where(p=>p.Key.Item1==root&&retained.Contains(p.Key.Item2)&&p.Value==nativeLibraryGrant?.Id).Select(p=>p.Key.Item2).ToArray();
  var sessionTracks=new List<SessionTrackResume>();
  foreach(var pair in sessionAliases.Where(p=>retained.Contains(p.Value)))if(await DescribeResumeSession(root,pair.Key.Source,savedState) is {} reference)sessionTracks.Add(new(pair.Value,reference,pair.Key.Remote,savedState.FileHashes.GetValueOrDefault(pair.Value)));
  var snapshot=new RoomResume(room.Queue.ToArray(),index,room.Playing,Math.Max(0,position),room.Mode,room.MixStyle,room.Preferences,room.DjSettings,source,origins,native,room.HistorySessionId,index==room.Index?room.LoggedHistoryEntry:room.LoggedIncomingHistoryEntry,room.RecentAudible.ToArray(),sessionTracks.ToArray());
  await state.WriteAsync("room-resume-v1:"+root,JsonSerializer.Serialize(snapshot));room.ResumeSavedUtc=now;
 }
 private async Task RestoreRoomResume(long root,Room room,CollabGrant grant,CancellationToken ct){
  if(room.ResumeChecked)return;room.ResumeChecked=true;
  RoomResume? saved;try{saved=JsonSerializer.Deserialize<RoomResume>(await state.ReadAsync("room-resume-v1:"+root,ct)??"null");}catch(JsonException){return;}
  if(saved==null||saved.Queue==null||saved.NativeTracks==null||saved.Origins==null||saved.Dj==null||saved.Preferences==null||saved.Queue.Length>500||!double.IsFinite(saved.Position)||saved.Position<0||saved.Index < -1||saved.Index>=saved.Queue.Length||saved.Source is {Played:null})return;
  try{saved.Dj.Validate();saved.Preferences.Validate();}catch(ArgumentException){return;}
  var current=await ReadAsync(ct);
  if(saved.SessionTracks?.Length>0||saved.Source?.Session!=null)
  {
   room.ResumeCancel??=new CancellationTokenSource(TimeSpan.FromSeconds(45));
   var resumeToken=room.ResumeCancel.Token;var resumeSnapshot=saved;
   room.ResumeTask??=Task.Run(()=>PrepareSessionResume(root,resumeSnapshot,resumeToken));
   if(!room.ResumeTask.IsCompleted){room.ResumeChecked=false;throw new SessionResumePendingException(new IOException("Quelle wird geprüft."));}
   try
   {
    var prepared=await room.ResumeTask;saved=prepared.Saved;
    if(prepared.Source is {} source&&saved.Source is {} originSource)room.Source=new RoomSource(grant.Id,originSource.Node,originSource.Search,originSource.Start,originSource.Options){SessionSourceId=source,Label=originSource.Label,Offset=originSource.Offset,Exhausted=originSource.Exhausted,Played=originSource.Played.ToHashSet()};
    room.ResumeTask=null;room.ResumeCancel.Dispose();room.ResumeCancel=null;
   }
   catch(Exception ex){CancelSessionResume(room);room.ResumeChecked=false;throw new SessionResumePendingException(ex);}
  }
  if(saved.Source?.NativeSource!=null||saved.NativeTracks.Length>0)await NativeGrant(ct,root);
  var retained=saved.Queue.Select(e=>e.TrackId).ToHashSet();
  foreach(var pair in saved.Origins.Where(p=>retained.Contains(p.Key)))if(RoomGrant(current,pair.Value) is {Rights.Stream:true})roomSources[(root,pair.Key)]=pair.Value;
  if(nativeLibraryGrant!=null)foreach(var id in saved.NativeTracks.Where(retained.Contains))roomSources[(root,id)]=nativeLibraryGrant.Id;
  var origin=saved.Source;
  if(origin!=null&&origin.Session==null){var sourceGrant=origin.NativeSource!=null?nativeLibraryGrant?.Id:RoomGrant(current,origin.Grant) is {Rights.Stream:true} allowed?allowed.Id:(Guid?)null;if(sourceGrant.HasValue){room.Source=new RoomSource(sourceGrant.Value,origin.Node,origin.Search,origin.Start,origin.Options){Label=origin.Label,NativeSource=origin.NativeSource,Offset=origin.Offset,Exhausted=origin.Exhausted,Played=origin.Played.ToHashSet()};}}
  if(saved.Recent!=null){foreach(var recent in saved.Recent.TakeLast(100))RememberAudible(room,recent);}
  else if(saved.History is {} history){
   var data=await new Cratebase.Core.Services.ListeningSessionStore(state,playlists,tracks).ReadAsync(history,ct);
   if(data!=null){var entries=data.Entries.TakeLast(100).ToArray();var known=(await tracks.GetByIdsAsync(entries.Select(e=>e.TrackId).Distinct().ToArray(),ct)).ToDictionary(t=>t.Id);foreach(var entry in entries)RememberAudible(room,known.GetValueOrDefault(entry.TrackId)??new Track{Id=entry.TrackId,Title=entry.Title,Artist=entry.Artist});}
  }
  room.Queue=saved.Queue.ToList();room.Index=saved.Index;room.PositionMs=saved.Position;room.Updated=DateTime.UtcNow;room.Playing=saved.Playing;room.Mode=saved.Mode is "off" or "order" or "shuffle" or "dj"?saved.Mode:"order";room.MixStyle=saved.Style is "off" or "short" or "smooth" or "genre"?saved.Style:"off";room.DjSettings=saved.Dj;room.Preferences=saved.Preferences;room.HistorySessionId=saved.History;room.LoggedHistoryEntry=saved.Logged;room.ChangedBy="Wiedergabe fortgesetzt";room.Revision++;
 }
}
