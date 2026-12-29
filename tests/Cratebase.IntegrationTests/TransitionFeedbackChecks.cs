using System.Reflection;
using Cratebase.Core.Models;
using Cratebase.Server;
internal static class TransitionFeedbackChecks
{
 public static async Task RunAsync(){
  var directory=Path.Combine(Path.GetTempPath(),"Cratebase-feedback-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
  var a=Path.Combine(directory,"a.wav");var b=Path.Combine(directory,"b.wav");await File.WriteAllTextAsync(a,"source A");await File.WriteAllTextAsync(b,"source B");
  var plan=new RoomMixInfo("one",2,new(1000,2000,3000,0),1,"genre","tested",1,BeatSyncVerified:true);
  var signature=TransitionFeedbackStore.Signature(plan,a,b);var store=new TransitionFeedbackStore(Path.Combine(directory,"reports"));
  var observation=new ObservedTransition(Guid.NewGuid(),42,DateTime.UtcNow,1,2,"A","Artist A","B","Artist B","Techno","dj",1500,plan,null,"Active",false);
  var report=new TransitionFeedback(Guid.NewGuid(),DateTime.UtcNow,observation,false,"Offbeat","isolated flam",signature,[]);
  await Task.WhenAll(store.SaveAsync(report),store.SaveAsync(report with{Id=Guid.NewGuid(),Transition=observation with{OccurrenceId=Guid.NewGuid()}}));
  Check((await store.ReadAsync()).Length==2&&await store.IsRejectedAsync(signature),"Concurrent local feedback writes retain both reports and quarantine the exact failed recipe");
  Check(signature==TransitionFeedbackStore.Signature(plan with{Key="another-cache-key"},a,b)&&signature!=TransitionFeedbackStore.Signature(plan with{Markers=plan.Markers with{IncomingMs=12}},a,b),"Recipe identity ignores incidental cache keys but distinguishes corrected timing");
  await File.AppendAllTextAsync(b," changed");Check(signature!=TransitionFeedbackStore.Signature(plan,a,b),"Replacing source audio invalidates the old failed recipe identity");
  await store.SaveAsync(report with{Good=true,ReportedUtc=DateTime.UtcNow.AddSeconds(1)});Check(!await store.IsRejectedAsync(signature),"An explicitly good replay of the same recipe can resolve its negative rating");
  Check((await store.SaveClipsAsync(report,"missing-ffmpeg")).Length==0,"A missing or non-rendered transition retains feedback without inventing an audio clip");
  CaptureChecks();PlannerChecks();
 }
 private static void CaptureChecks(){
  var type=typeof(Collaboration).GetNestedType("Room",BindingFlags.NonPublic)!;var room=Activator.CreateInstance(type,true)!;
  void Set(string name,object value)=>type.GetField(name)!.SetValue(room,value);
  ObservedTransition? Last()=>(ObservedTransition?)type.GetField("LastTransition")!.GetValue(room);
  var now=DateTime.UtcNow;var first=new CollabRoomEntry(Guid.NewGuid(),1,"Test","A");var second=new CollabRoomEntry(Guid.NewGuid(),2,"Test","B");var third=new CollabRoomEntry(Guid.NewGuid(),3,"Test","C");
  Set("Queue",new List<CollabRoomEntry>{first,second,third});Set("Index",0);Set("Playing",true);Set("Updated",now);Set("PositionMs",500d);Set("MixActive",true);
  var info=new RoomMixInfo("AB",2,new(1000,2000,3000,0),1,"genre","",1);Set("MixJob",Task.FromResult(new RoomMixResult(info,"mix.flac",[],[],10000,10000)));
  var observe=typeof(Collaboration).GetMethod("ObserveTransition",BindingFlags.Static|BindingFlags.NonPublic)!;void Observe(bool completed=false)=>observe.Invoke(null,[42L,room,now,completed]);
  Observe();Check(Last()==null,"A prepared future transition cannot be reported as already heard");
  Set("PositionMs",1500d);Observe();var captured=Last()!;Check(captured.TrackA==1&&captured.TrackB==2&&captured.Plan?.Key=="AB","An actually started transition captures its own directed pair and exact plan");
  Observe(true);Set("Index",1);Set("PositionMs",500d);Set("MixJob",Task.FromResult(new RoomMixResult(info with{Key="BC",TrackId=2,NextTrackId=3},"next.flac",[],[],10000,10000)));Observe();
  Check(Last()!.Plan?.Key=="AB"&&Last()!.Completed&&captured.Plan?.Key=="AB","Preparing B→C after handoff retains the heard A→B and an open report snapshot stays immutable");
  Set("MixActive",false);Observe(true);Check(Last()!.TrackA==2&&Last()!.TrackB==3&&Last()!.Plan==null,"A completed change without a mix is captured explicitly as no transition");
 }
 private static void PlannerChecks(){
  Track T(long id,double bpm,string genre="Techno")=>new(){Id=id,Title="Track "+id,Bpm=bpm,DurationMs=240000,GenreRaw=genre};
  var a=T(1,120);var b=T(2,120);var c=T(3,128);var d=T(4,128);var bridge=T(5,124);var hardA=T(6,160,"Hardstyle");var hardB=T(7,160,"Hardstyle");
  var pairs=new[]{new TransitionRetestPair(Guid.NewGuid(),a,b,"Offbeat"),new TransitionRetestPair(Guid.NewGuid(),c,d,"Phrasing"),new TransitionRetestPair(Guid.NewGuid(),hardA,hardB,"Bass")};
  var sets=TransitionRetestPlanner.Build(pairs,[bridge],new(60,4,false));
  Check(sets.Length==2&&sets.SelectMany(s=>s.Tests).Count()==3,"Unconnectable genre/tempo groups become separate test sets without losing failed pairs");
  Check(sets[0].Tracks.Select(t=>t.Id).SequenceEqual(new long[]{1,2,5,3,4}),"Metadata-compatible bridge tracks connect intact failed pairs in their original A→B direction");
  foreach(var set in sets)foreach(var edge in set.Tests){var original=pairs.Single(p=>p.FeedbackId==edge.FeedbackId);Check(set.Tracks[edge.Index].Id==original.A.Id&&set.Tracks[edge.Index+1].Id==original.B.Id,"Retest adjacency and feedback identity survive set assembly");}
  var joined=TransitionRetestPlanner.Build([pairs[0],new(Guid.NewGuid(),b,c,"Test")],[],new(60,4,false));Check(joined[0].Tracks.Select(t=>t.Id).SequenceEqual(new long[]{1,2,3}),"Shared pair boundary reuses the same song once rather than replaying it twice consecutively");
 }
 private static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS: "+label);}
}
