using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Cratebase.App.Desktop.Views;
using Cratebase.Core.Models;
using Cratebase.Data.Repositories;
using Cratebase.Server;
internal static class TransitionFeedbackUiChecks
{
 public static void Run(WorkspaceWindow window,SetPlanningView planner,LibraryServer server,TrackRepository tracks,LibraryRootRepository roots,string directory,long roomRoot){
  var oldEnvironment=Environment.GetEnvironmentVariable("CRATEBASE_DATA_DIR");Environment.SetEnvironmentVariable("CRATEBASE_DATA_DIR",Path.Combine(directory,"feedback-data"));
  var collaboration=server.Collaboration!;var host=typeof(Collaboration).GetField("HostRoomRoot",BindingFlags.Instance|BindingFlags.NonPublic)!;var oldHost=host.GetValue(collaboration);host.SetValue(collaboration,roomRoot);
  try{
   var root=roots.AddOrGetAsync(directory,"Feedback tests").GetAwaiter().GetResult();
   var a=new Track{LibraryRootId=root.Id,RelativePath="feedback-a.wav",Title="Reported A",Bpm=120,DurationMs=240000,GenreRaw="Techno"};a.Id=tracks.UpsertAsync(a).GetAwaiter().GetResult();
   var b=new Track{LibraryRootId=root.Id,RelativePath="feedback-b.wav",Title="Reported B",Bpm=120,DurationMs=240000,GenreRaw="Techno"};b.Id=tracks.UpsertAsync(b).GetAwaiter().GetResult();
   var plan=new RoomMixInfo("reported-AB",b.Id,new(1000,2000,3000,0),1,"genre","Captured measurements",a.Id,BpmA:120,BpmB:120,BeatSyncVerified:true,FeedbackSignature:"captured-recipe");
   var observed=new ObservedTransition(Guid.NewGuid(),roomRoot,DateTime.UtcNow,a.Id,b.Id,a.Title!,"",b.Title!,"","Test source","dj",1500,plan,null,"Active",false);
   var roomType=typeof(Collaboration).GetNestedType("Room",BindingFlags.NonPublic)!;var room=Activator.CreateInstance(roomType,true)!;roomType.GetField("LastTransition")!.SetValue(room,observed);
   var rooms=typeof(Collaboration).GetField("rooms",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(collaboration)!;rooms.GetType().GetProperty("Item")!.SetValue(rooms,room,[roomRoot]);
   var reportButton=window.GetLogicalDescendants().OfType<Button>().Single(c=>c.Name=="ReportFailedTransition");var publicBox=window.GetLogicalDescendants().OfType<CheckBox>().Single(c=>c.Name=="ListeningVisibility");
   var parent=(Panel)reportButton.Parent!;Check(parent.Children.IndexOf(reportButton)==parent.Children.IndexOf(publicBox)+1,"Failed-transition action sits directly below Public visibility");
   var opened=(Task)typeof(WorkspaceWindow).GetMethod("ReportTransitionAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null)!;Wait(opened);
   var field=typeof(WorkspaceWindow).GetField("_transitionFeedbackDialog",BindingFlags.Instance|BindingFlags.NonPublic)!;var dialog=(Window)field.GetValue(window)!;
   T Find<T>(string name) where T:Control=>dialog.GetLogicalDescendants().OfType<T>().Single(c=>c.Name==name);
   Find<TextBox>("TransitionFeedbackNote").Text="Heard a kick flam";Find<CheckBox>("TransitionFeedbackClips").IsChecked=false;
   roomType.GetField("LastTransition")!.SetValue(room,observed with{TrackA=b.Id,TrackB=a.Id,TitleA=b.Title!,TitleB=a.Title!});
   Find<Button>("SaveTransitionFeedback").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   var store=new TransitionFeedbackStore(TransitionFeedbackStore.DefaultDirectory);Until(()=>Task.Run(()=>store.ReadAsync()).GetAwaiter().GetResult().Length==1);
   var saved=Task.Run(()=>store.ReadAsync()).GetAwaiter().GetResult().Single();Check(saved.Transition.TrackA==a.Id&&saved.Transition.TrackB==b.Id&&saved.Note=="Heard a kick flam"&&saved.Signature=="captured-recipe","Saving the dialog retains the pair and diagnostics frozen on the first click even after playback moves on");Until(()=>Find<Button>("SaveTransitionFeedback").IsEnabled);
   Find<ComboBox>("TransitionFeedbackCategory").SelectedIndex=5;Find<Button>("SaveTransitionFeedback").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Until(()=>Find<Button>("SaveTransitionFeedback").IsEnabled&&Task.Run(()=>store.ReadAsync()).GetAwaiter().GetResult().Single().Good);
   var learning=new Cratebase.Analysis.DjLearningStore(Path.GetDirectoryName(TransitionFeedbackStore.DefaultDirectory)!);Check(Task.Run(()=>learning.ReadAsync()).GetAwaiter().GetResult().Single().Good==true,"Explicitly good verified feedback enters the existing supervised local style memory");
   Find<ComboBox>("TransitionFeedbackCategory").SelectedIndex=0;Find<Button>("SaveTransitionFeedback").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Until(()=>Find<Button>("SaveTransitionFeedback").IsEnabled&&!Task.Run(()=>store.ReadAsync()).GetAwaiter().GetResult().Single().Good);
   Check(Task.Run(()=>learning.ReadAsync()).GetAwaiter().GetResult().Single().Good==false,"Correcting a rating to failed removes its positive style example without duplicating reports");dialog.Close();
   Wait((Task)typeof(SetPlanningView).GetMethod("CreateFeedbackRetestsAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(planner,null)!);
   var set=(SetPlan)typeof(SetPlanningView).GetField("_plan",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(planner)!;
   Check(set.IsFeedbackRetest&&set.Entries.Select(e=>e.TrackId).SequenceEqual(new[]{a.Id,b.Id})&&set.Entries[0].Note.Contains(saved.Id.ToString("N")),"Set planner persists the reported A→B pair with a feedback reference and unverified retest label");
   var reorder=(Task)typeof(SetPlanningView).GetMethod("AnalyzeSetAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(planner,[true])!;
   try{Wait(reorder);throw new Exception("Fixed retest pair was reordered");}catch(InvalidOperationException){Check(true,"Automatic reordering cannot silently break a fixed failed pair");}
  }finally{host.SetValue(collaboration,oldHost);Environment.SetEnvironmentVariable("CRATEBASE_DATA_DIR",oldEnvironment);}
 }
 private static void Wait(Task task){Until(()=>task.IsCompleted);task.GetAwaiter().GetResult();}
 private static void Until(Func<bool> done){var end=DateTime.UtcNow.AddSeconds(15);while(!done()){Dispatcher.UIThread.RunJobs();if(DateTime.UtcNow>end)throw new TimeoutException("Transition feedback UI");Thread.Sleep(10);}Dispatcher.UIThread.RunJobs();}
 private static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS: "+label);}
}
