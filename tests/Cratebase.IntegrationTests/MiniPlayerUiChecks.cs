using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Cratebase.App.Desktop.Views;
using Cratebase.App.Desktop.ViewModels;
using Cratebase.Data;
using Cratebase.Data.Repositories;

internal static class MiniPlayerUiChecks
{
 public static void Run(WorkspaceWindow window,WorkspacePlayer player,WorkspaceStateStore state,TrackRepository tracks)
 {
  FieldInfo Field(string name)=>typeof(WorkspaceWindow).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!;
  void Open(){var task=(Task)typeof(WorkspaceWindow).GetMethod("ShowMiniPlayerAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null)!;Until(()=>task.IsCompleted);task.GetAwaiter().GetResult();}
  var flags=(System.Collections.ICollection)Field("_playerFlags").GetValue(window)!;var count=flags.Count;
  Open();var popup=(Window)Field("_miniPlayer").GetValue(window)!;Open();Check(ReferenceEquals(popup,Field("_miniPlayer").GetValue(window)),"Mini-player is a single independent window");
  T Find<T>(string name) where T:Control=>popup.GetLogicalDescendants().OfType<T>().Single(c=>c.Name==name);
  Check(popup.Topmost&&!window.OwnedWindows.Contains(popup),"Mini-player stays independent of the minimizable main window and defaults to always on top");
  window.WindowState=WindowState.Minimized;Dispatcher.UIThread.RunJobs();Check(popup.IsVisible,"Minimizing the library keeps the mini-player visible");window.WindowState=WindowState.Normal;
  var track=player.CurrentTrack??throw new Exception("Mini-player fixture has no current track");
  player.Title="Live mini-player title";Until(()=>Find<TextBlock>("MiniPlayerTitle").Text==player.Title);
  var banger=popup.GetLogicalDescendants().OfType<ToggleButton>().Single(b=>Equals(b.Content,"Banger"));var before=banger.IsChecked==true;
  banger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Until(()=>banger.IsChecked==!before&&tracks.GetByIdAsync(track.Id).GetAwaiter().GetResult()!.Banger==!before);
  Check(banger.IsChecked==!before,"Mini-player tags persist on the displayed track using the normal player tag workflow");
  track.PeerTagAuthors=new Dictionary<string,string>{{"dark","Friend"}};track.OwnTagFlags=track.OwnTagFlags.Where(f=>f!="dark").ToHashSet();track.Dark=true;
  var dark=popup.GetLogicalDescendants().OfType<ToggleButton>().Single(b=>Equals(b.Content,"Dark"));Until(()=>dark.Background is ISolidColorBrush brush&&brush.Color==Color.Parse("#3597EB"));
  Check(dark.IsChecked!=true,"Peer tags remain blue without becoming the user's own green tags");
  var commands=new List<string>();player.FollowRoom(track,Path.Combine(Path.GetTempPath(),"mini-player-room.wav"),1000,true,(command,_)=>{commands.Add(command);return Task.CompletedTask;});
  var next=Find<Button>("MiniPlayerNext");Dispatcher.UIThread.RunJobs();if(!ReferenceEquals(next.Command,player.NextCommand))throw new Exception("Mini-player transport lost its player command binding");next.Command.Execute(null);Until(()=>commands.Contains("next"));
  Check(commands.Contains("next"),"Mini-player Next uses the existing shared room controller");
  Check(popup.WindowDecorations==WindowDecorations.None&&!popup.GetLogicalDescendants().OfType<Expander>().Any(),"Overlay has no native title bar or nested tag dropdowns");
  Window Settings(){Find<Button>("MiniPlayerSettings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));return (Window)Field("_miniPlayerSettings").GetValue(window)!;}
  var settings=Settings();Check(ReferenceEquals(settings,Settings())&&settings.Owner==popup,"Gear opens a single separate settings window");
  T Option<T>(string name) where T:Control=>settings.GetLogicalDescendants().OfType<T>().Single(c=>c.Name==name);
  popup.UpdateLayout();var expandedHeight=popup.Bounds.Height;
  Option<CheckBox>("MiniPlayerTopmost").IsChecked=false;Option<Slider>("MiniPlayerOpacity").Value=.55;
  Option<CheckBox>("MiniPlayerShowTags").IsChecked=false;Option<CheckBox>("MiniPlayerShowCustomTags").IsChecked=true;Dispatcher.UIThread.RunJobs();
  Check(Find<StackPanel>("MiniPlayerTags").IsVisible&&!banger.IsVisible&&popup.GetLogicalDescendants().OfType<ToggleButton>().Where(b=>b.ContextMenu!=null).Any(b=>b.IsVisible),"Custom tags can be shown directly, independently of the standard tag buttons");
  popup.UpdateLayout();Check(popup.Bounds.Height<expandedHeight,"Hiding standard tags automatically shrinks the overlay height");
  var customHeight=popup.Bounds.Height;Option<CheckBox>("MiniPlayerShowTags").IsChecked=true;Dispatcher.UIThread.RunJobs();popup.UpdateLayout();Check(popup.Bounds.Height>customHeight,"Showing tag buttons automatically grows the overlay height");Option<CheckBox>("MiniPlayerShowTags").IsChecked=false;
  popup.Width=385;
  popup.Close();Until(()=>((Task)Field("_miniPlayerSave").GetValue(window)!).IsCompleted);
  using(var saved=JsonDocument.Parse(state.ReadAsync("mini-player-v1").GetAwaiter().GetResult()!))Check(saved.RootElement.GetProperty("Width").GetDouble()==385&&!saved.RootElement.GetProperty("Topmost").GetBoolean()&&saved.RootElement.GetProperty("Opacity").GetDouble()==.55&&!saved.RootElement.GetProperty("Reopen").GetBoolean(),"Position/layout preferences and transparency persist; manually closed pop-outs stay closed on startup");
  Check(flags.Count==count,"Closing the pop-out removes its tag controls without leaking observers or duplicate buttons");
  Open();popup=(Window)Field("_miniPlayer").GetValue(window)!;Check(popup.Width==385&&popup.SizeToContent==SizeToContent.Height&&!popup.Topmost,"Reopening restores width and pin state with automatic content height");
  settings=Settings();Check(Option<CheckBox>("MiniPlayerShowCustomTags").IsChecked==true&&Option<CheckBox>("MiniPlayerShowTags").IsChecked==false,"Custom tag visibility is saved independently");
  settings.GetLogicalDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Nur Songtitel anzeigen")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
  Check(!Find<StackPanel>("MiniPlayerTags").IsVisible&&!Find<Grid>("MiniPlayerTransport").IsVisible&&Find<TextBlock>("MiniPlayerTitle").IsVisible,"Title-only mode keeps the song visible without extra controls");
  Option<CheckBox>("MiniPlayerShowTags").IsChecked=true;Option<CheckBox>("MiniPlayerShowCustomTags").IsChecked=true;Option<CheckBox>("MiniPlayerShowControls").IsChecked=true;Option<CheckBox>("MiniPlayerShowWaveform").IsChecked=true;Option<CheckBox>("MiniPlayerAutoHover").IsChecked=true;
  Option<NumericUpDown>("MiniPlayerHoverFadeIn").Value=160;Option<NumericUpDown>("MiniPlayerHoverFadeOut").Value=180;Option<NumericUpDown>("MiniPlayerHoverDelay").Value=200;
  popup.MouseMove(new Point(-30,-30));settings.Close();Until(()=>!Find<StackPanel>("MiniPlayerTags").IsVisible);popup.UpdateLayout();
  Check(!Find<StackPanel>("MiniPlayerTags").IsVisible&&!Find<Grid>("MiniPlayerTransport").IsVisible&&!Find<Grid>("MiniPlayerHeader").IsVisible&&Find<Cratebase.App.Desktop.Controls.WaveformView>("MiniPlayerWaveform").IsVisible,"Autohover rests with only the title and enabled waveform");
  var collapsedHeight=popup.Bounds.Height;var point=Find<TextBlock>("MiniPlayerTitle").TranslatePoint(new Point(5,5),popup)!.Value;popup.MouseMove(point);Until(()=>Find<StackPanel>("MiniPlayerTags").Opacity is >0 and <1);Check(Find<TextBlock>("MiniPlayerTitle").Opacity==1&&Find<Cratebase.App.Desktop.Controls.WaveformView>("MiniPlayerWaveform").Opacity==1,"Configurable fade affects the expanded controls while title and waveform remain fully visible");Until(()=>Find<StackPanel>("MiniPlayerTags").Opacity>=.999);popup.UpdateLayout();
  Check(Find<Grid>("MiniPlayerTransport").IsVisible&&popup.Bounds.Height>collapsedHeight,"Hovering the title expands enabled controls and tags with automatic height");
  var tag=popup.GetLogicalDescendants().OfType<ToggleButton>().Single(b=>Equals(b.Content,"Banger"));popup.MouseMove(tag.TranslatePoint(new Point(5,5),popup)!.Value);Dispatcher.UIThread.RunJobs();Check(Find<StackPanel>("MiniPlayerTags").IsVisible,"Moving from the title into tag buttons keeps the overlay open");
  var collapseWatch=System.Diagnostics.Stopwatch.StartNew();popup.MouseMove(new Point(-30,-30));Check(Find<StackPanel>("MiniPlayerTags").IsVisible,"Leaving the overlay allows a short grace period instead of instantly removing controls");Until(()=>Find<StackPanel>("MiniPlayerTags").Opacity<.999);Check(collapseWatch.ElapsedMilliseconds>=150,"Collapse waits for the configured idle delay before fading out");Until(()=>!Find<StackPanel>("MiniPlayerTags").IsVisible);Check(collapseWatch.ElapsedMilliseconds>=300,"The configured fade-out completes before the overlay shrinks");
  popup.Close();Until(()=>((Task)Field("_miniPlayerSave").GetValue(window)!).IsCompleted);Open();popup=(Window)Field("_miniPlayer").GetValue(window)!;settings=Settings();Check(Option<CheckBox>("MiniPlayerAutoHover").IsChecked==true,"Autohover preference survives reopening the pop-out");Check(Option<NumericUpDown>("MiniPlayerHoverFadeIn").Value==160&&Option<NumericUpDown>("MiniPlayerHoverFadeOut").Value==180&&Option<NumericUpDown>("MiniPlayerHoverDelay").Value==200,"Independent fade-in, fade-out and idle-delay settings survive reopening");
  Option<NumericUpDown>("MiniPlayerHoverFadeIn").Value=0;Option<NumericUpDown>("MiniPlayerHoverFadeOut").Value=0;Option<NumericUpDown>("MiniPlayerHoverDelay").Value=0;popup.MouseMove(new Point(-30,-30));settings.Close();Until(()=>!Find<StackPanel>("MiniPlayerTags").IsVisible);popup.MouseMove(Find<TextBlock>("MiniPlayerTitle").TranslatePoint(new Point(5,5),popup)!.Value);Dispatcher.UIThread.RunJobs();Check(Find<StackPanel>("MiniPlayerTags").IsVisible&&Find<StackPanel>("MiniPlayerTags").Opacity==1,"Zero-duration settings disable fading without disabling autohover");popup.MouseMove(new Point(-30,-30));Until(()=>!Find<StackPanel>("MiniPlayerTags").IsVisible);
  // Leave this window open: the recorder fixture checks main-window shutdown next.
 }
 private static void Until(Func<bool> done){var end=DateTime.UtcNow.AddSeconds(12);while(!done()){Dispatcher.UIThread.RunJobs();if(DateTime.UtcNow>end)throw new TimeoutException("Mini-player UI");Thread.Sleep(10);}Dispatcher.UIThread.RunJobs();}
 private static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS: "+text);}
}
