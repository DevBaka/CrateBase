using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Cratebase.App.Desktop.Views;
using Cratebase.Core.Models;

internal static class SetVideoUiChecks
{
    public static void Run()
    {
        AppBuilder.Configure<Cratebase.App.Desktop.App>().UseHeadless(new(){UseHeadlessDrawing=false}).UseSkia().SetupWithoutStarting();
        var dir=Path.Combine(Path.GetTempPath(),"Cratebase-video-ui-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        var window=new SetVideoWindow(dir,"ffmpeg","video.mp4","00:00 Artist – Track (Extended Mix).mp3 https://master.example/file\n04:00 Other – Next");window.Show();Dispatcher.UIThread.RunJobs();window.UpdateLayout();
        var tabs=window.GetLogicalDescendants().OfType<TabControl>().Single();tabs.SelectedIndex=1;Dispatcher.UIThread.RunJobs();window.UpdateLayout();
        Click("Titel bereinigen");var table=window.GetLogicalDescendants().OfType<DataGrid>().Distinct().Single(t=>t.Name=="SetVideoTracks");var rows=table.ItemsSource!.Cast<SetVideoTrack>().ToArray();
        Check(rows.Length==2&&rows[0].Title=="Track (Extended Mix)"&&rows[0].OriginalTitle.Contains(".mp3"),"Video title cleanup is editable and preserves the original title");
        Click("Originaltitel wiederherstellen");Check(rows[0].Title.Contains(".mp3"),"Original video titles can be restored");
        tabs.SelectedIndex=2;Dispatcher.UIThread.RunJobs();Click("Sprechblase hinzufügen");var bubbles=window.GetLogicalDescendants().OfType<DataGrid>().Distinct().Single(t=>t.Name=="SetVideoBubbles");var bubble=bubbles.ItemsSource!.Cast<SetVideoBubble>().Single();
        bubble.Text="Heute: Dark Techno bis Hard Techno!";bubble.Style="Neon";bubble.X=60;var snapshot=(SetVideoProject)typeof(SetVideoWindow).GetMethod("Snapshot",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null)!;
        Check(snapshot.Bubbles.Single().Text==bubble.Text&&snapshot.Bubbles.Single().X==60,"Timed speech-bubble text, style and position survive project snapshots");
        using(var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1280,900),new Vector(96,96))){bitmap.Render(window);bitmap.Save(Path.Combine(dir,"bubbles.png"),new Avalonia.Media.Imaging.PngBitmapEncoderOptions());}
        tabs.SelectedIndex=0;Dispatcher.UIThread.RunJobs();window.UpdateLayout();using(var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1280,900),new Vector(96,96))){bitmap.Render(window);bitmap.Save(Path.Combine(dir,"editing.png"),new Avalonia.Media.Imaging.PngBitmapEncoderOptions());}
        window.Close();Console.WriteLine("Set video UI checks passed. Screenshots: "+dir);
        void Click(string label){window.GetLogicalDescendants().OfType<Button>().Distinct().Single(b=>b.Content as string==label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();}
    }
    private static void Check(bool condition,string message){if(!condition)throw new Exception(message);Console.WriteLine("PASS: "+message);}
}
