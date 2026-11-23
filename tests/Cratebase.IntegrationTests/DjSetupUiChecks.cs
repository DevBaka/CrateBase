using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Cratebase.App.Desktop.Views;
using Cratebase.Data;
using Cratebase.Import;

internal static class DjSetupUiChecks
{
    public static void Run(WorkspaceWindow window,WorkspaceStateStore state,string dir)
    {
        var traktor=Path.Combine(dir,"setup-source.nml");var vdj=Path.Combine(dir,"vdj","database.xml");Directory.CreateDirectory(Path.GetDirectoryName(vdj)!);File.WriteAllText(traktor,"<NML/>");File.WriteAllText(vdj,"<VirtualDJ_Database/>");
        var preferences=new DjLibraryPreferences{TraktorPath=traktor,VirtualDjPath=vdj};
        Field("_djPreferences").SetValue(window,preferences);Field("_djLoaded").SetValue(window,true);
        var open=(Task)typeof(WorkspaceWindow).GetMethod("DjSetupAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null)!;
        Window? dialog=null;Until(()=>{dialog=window.OwnedWindows.FirstOrDefault(w=>w.Title=="Cratebase · DJ-Software einrichten");return dialog!=null;});
        var primary=dialog!.GetLogicalDescendants().OfType<ComboBox>().Distinct().Single(c=>c.Name=="DjPrimarySoftware");primary.SelectedItem="VirtualDJ";
        dialog!.GetLogicalDescendants().OfType<Button>().Distinct().Single(b=>b.Content as string=="Einrichtung speichern").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Until(()=>open.IsCompleted);open.GetAwaiter().GetResult();
        var stored=JsonSerializer.Deserialize<DjLibraryPreferences>(Pump(state.ReadAsync(DjLibraryPreferences.StateKey))!)!;
        Check(stored.Configured&&stored.Primary=="VirtualDJ"&&stored.TraktorPath==traktor&&stored.VirtualDjPath==vdj,"Setup persists primary software independently of both chosen source files");
        var stamp=DjLibraryDiscovery.Inspect("VirtualDJ",vdj)!.Stamp;
        Pump((Task)typeof(WorkspaceWindow).GetMethod("RecordDjImportAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,["VirtualDJ",vdj,stamp,0])!);
        File.WriteAllText(vdj,"<VirtualDJ_Database Version=\"8.1\"/>");
        Pump((Task)typeof(WorkspaceWindow).GetMethod("CheckDjLibrariesAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null)!);
        var status=window.GetLogicalDescendants().OfType<TextBlock>().Distinct().Single(t=>t.Name=="DjLibraryStatus").Text!;
        Check(status.Contains("VirtualDJ: neuer/ungeprüfter Stand")&&preferences.Primary=="VirtualDJ","Source changes produce a visible pending-update message without switching the primary software");
        Pump((Task)typeof(WorkspaceWindow).GetMethod("RecordDjImportAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,["VirtualDJ",vdj,stamp,0])!);
        Check(!preferences.ImportedStamps.ContainsKey("VirtualDJ"),"A source changed during import is never falsely acknowledged as current");
    }
    private static FieldInfo Field(string name)=>typeof(WorkspaceWindow).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!;
    private static T Pump<T>(Task<T> task){Until(()=>task.IsCompleted);return task.GetAwaiter().GetResult();}
    private static void Pump(Task task){Until(()=>task.IsCompleted);task.GetAwaiter().GetResult();}
    private static void Until(Func<bool> condition){var deadline=DateTime.UtcNow.AddSeconds(15);while(!condition()){Dispatcher.UIThread.RunJobs();if(DateTime.UtcNow>deadline)throw new TimeoutException("DJ setup UI");Thread.Sleep(5);}Dispatcher.UIThread.RunJobs();}
    private static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS: "+text);}
}
