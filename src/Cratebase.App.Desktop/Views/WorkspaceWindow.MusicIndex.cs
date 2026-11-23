using Cratebase.Core.Abstractions;
using Avalonia.Platform.Storage;
using Cratebase.Core.Models;
namespace Cratebase.App.Desktop.Views;
public sealed partial class WorkspaceWindow
{
    private readonly Avalonia.Controls.TextBlock _musicIndexStatus=new(){FontSize=11,TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    private readonly Avalonia.Threading.DispatcherTimer _musicIndexTimer=new(){Interval=TimeSpan.FromSeconds(3)};
    private void WatchMusicIndex()
    {
        _musicIndexTimer.Tick+=async(_,_)=>{if(_closing){_musicIndexTimer.Stop();return;}try{var file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","music-index-progress.json");if(!File.Exists(file))return;using var doc=System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(file));var data=doc.RootElement;var progress=data.GetProperty("progress");_musicIndexStatus.Text=$"Musikindex {data.GetProperty("status").GetString()}: {progress.GetProperty("FilesSeen").GetInt32():N0} Dateien · {progress.GetProperty("FilesAdded").GetInt32():N0} neu";if(data.GetProperty("status").GetString()=="fertig"){_musicIndexTimer.Stop();await ReloadBrowsers();await RefreshLists();}}catch(IOException){}catch(System.Text.Json.JsonException){}catch(InvalidOperationException){}};_musicIndexTimer.Start();
    }

    private async Task IndexMusicAsync()
    {
        if(_job!=null){Status("Ein Auftrag läuft bereits.");return;}
        var picked=(await StorageProvider.OpenFolderPickerAsync(new(){Title="Musikordner vollständig indexieren",AllowMultiple=false})).FirstOrDefault()?.TryGetLocalPath();if(picked==null)return;
        var path=Path.GetFullPath(picked);var root=(await _roots.GetAllAsync()).Where(r=>path.Equals(Path.GetFullPath(r.Path).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)||path.StartsWith(Path.GetFullPath(r.Path).TrimEnd('\\')+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)).OrderByDescending(r=>r.Path.Length).FirstOrDefault()??await _roots.AddOrGetAsync(path,"Musik");
        _job=new();_cancel.IsVisible=true;try{await Task.Run(()=>_scanner.ScanFolderAsync(root,path,new Progress<ScanProgress>(p=>Status($"Musikindex: {p.FilesSeen:N0} Dateien · {p.FilesAdded:N0} neu · {p.FilesUnchanged:N0} unverändert · {p.FilesFailed:N0} nicht lesbar")),_job.Token));await ReloadBrowsers();await RefreshLists();Status("Musikordner vollständig indexiert. Für die Websuche den Musikordner als Suchbereich wählen.");}finally{_job.Dispose();_job=null;_cancel.IsVisible=false;}
    }
}
