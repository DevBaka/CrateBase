using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cratebase.App.Desktop.Views;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Server;
using System.Net;
using System.Net.Sockets;
internal static class VisualizerUiChecks {
 public static void Run(){
  AppBuilder.Configure<Cratebase.App.Desktop.App>().UseHeadless(new(){UseHeadlessDrawing=false}).UseSkia().SetupWithoutStarting();
  var dir=Path.Combine(Path.GetTempPath(),"Cratebase-visual-ui-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);var factory=new SqliteConnectionFactory(Path.Combine(dir,"test.db"));DatabaseInitializer.EnsureCreated(factory);
  var tracks=new TrackRepository(factory);var roots=new LibraryRootRepository(factory);var lists=new PlaylistRepository(factory);var query=new LibraryQuery(factory);var state=new WorkspaceStateStore(factory);
  var server=new LibraryServer(tracks,roots,lists,query,new Cratebase.Scanning.TargetActions(tracks,roots,lists,new Cratebase.Tagging.TagLibTagReader(),query),new JsonFavoriteProfileStore(Path.Combine(dir,"favorites.json")),Path.Combine(dir,"streams"),collaborationState:state);
  var socket=new TcpListener(IPAddress.Loopback,0);socket.Start();var port=((IPEndPoint)socket.LocalEndpoint).Port;socket.Stop();Pump(server.StartAsync(new(){Port=port}));
  var window=new VisualizerWindow(server){Height=1100};window.Show();Until(()=>window.GetLogicalDescendants().OfType<TextBox>().Any(t=>t.Text?.StartsWith("http")==true));
  var effect=window.GetLogicalDescendants().OfType<ComboBox>().Single(c=>c.ItemsSource is string[] choices&&choices.Contains("Schwarzes Loch"));effect.SelectedIndex=1;
  try{Until(()=>Pump(server.ReadVisualizerOptionsAsync()).Effect=="nebula");}catch(Exception ex){throw new Exception("Local="+System.Text.Json.JsonSerializer.Serialize(typeof(VisualizerWindow).GetField("options",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(window))+" Ready="+typeof(VisualizerWindow).GetField("ready",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(window)+" Selected="+effect.SelectedIndex+" Saved="+System.Text.Json.JsonSerializer.Serialize(Pump(server.ReadVisualizerOptionsAsync()))+" UI="+string.Join(" | ",window.GetLogicalDescendants().OfType<TextBlock>().Select(t=>t.Text)),ex);}
  var canvas=window.GetLogicalDescendants().OfType<Canvas>().Single();var mask=canvas.Children.OfType<Border>().First();var scroll=window.GetLogicalDescendants().OfType<ScrollViewer>().First();scroll.Offset=new Vector(0,350);window.UpdateLayout();Dispatcher.UIThread.RunJobs();
  var from=mask.TranslatePoint(new Point(40,40),window)!.Value;var to=from+new Vector(36,-20);window.MouseMove(from);window.MouseDown(from,MouseButton.Left);window.MouseMove(to);window.MouseUp(to,MouseButton.Left);
  Until(()=>Math.Abs(Pump(server.ReadVisualizerOptionsAsync()).Mask.X-.06)<.003);
  var original=Pump(server.ReadVisualizerOptionsAsync()).Mask;var grip=mask.GetVisualDescendants().OfType<Border>().Single(b=>b.Width==12);var resize=grip.TranslatePoint(new Point(6,6),window)!.Value;window.MouseMove(resize);window.MouseDown(resize,MouseButton.Left);window.MouseMove(resize+new Vector(20,-15));window.MouseUp(resize+new Vector(20,-15),MouseButton.Left);
  Until(()=>Pump(server.ReadVisualizerOptionsAsync()).Mask.Width>original.Width+.02);
  var staticBox=window.GetLogicalDescendants().OfType<CheckBox>().Single(c=>Equals(c.Content,"Statischer Modus"));staticBox.IsChecked=true;window.Close();Until(()=>!window.IsVisible);
  if(!Pump(server.ReadVisualizerOptionsAsync()).Static)throw new Exception("Closing the window lost pending visual settings");Pump(server.DisposeAsync().AsTask());
  Console.WriteLine("PASS: Desktop visualizer settings save effects, drag and resize normalized mask geometry, and flush pending changes when closed");
 }
 private static T Pump<T>(Task<T> task){Until(()=>task.IsCompleted);return task.GetAwaiter().GetResult();}private static void Pump(Task task){Until(()=>task.IsCompleted);task.GetAwaiter().GetResult();}
 private static void Until(Func<bool> condition){var end=DateTime.UtcNow.AddSeconds(12);while(!condition()){if(DateTime.UtcNow>end)throw new TimeoutException("Visualizer UI did not settle");Dispatcher.UIThread.RunJobs();Thread.Sleep(10);}Dispatcher.UIThread.RunJobs();}
}
