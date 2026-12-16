using System.Text.Json;
using Avalonia.Platform.Storage;
using Cratebase.Core.Models;
using Cratebase.Import;

namespace Cratebase.App.Desktop.Views;

public sealed partial class WorkspaceWindow
{
    private async Task VirtualDjAsync()
    {
        if(_job!=null||_syncActive||_planningView?.Busy==true){Status("Ein Auftrag läuft bereits.");return;}
        var choice=await Choose("VirtualDJ · Library", "Import: database.xml sowie MyLists/My Lists, Folders, Playlists und History im selben VirtualDJ-Ordner. Weitere Laufwerksdatenbanken lassen sich separat importieren. Bestehende eigene Tags bleiben erhalten; lokal geänderte Playlisten werden gemeldet.\n\nExport: eigenständige VirtualDJ-Liste mit Dateiverweisen. Keine Audiodateien werden kopiert und die aktive VirtualDJ-Datenbank wird nicht verändert.", ["Gespeicherte Library importieren","Andere database.xml wählen","Aktuelle Ansicht exportieren","Club Collection exportieren","Abbrechen"]);
        if(choice<0||choice==4)return;
        string? path;
        if(choice<2)
        {
            if(_planningCues==null){Status("Cue-Repository nicht verfügbar.");return;}
            path=choice==0?JsonSerializer.Deserialize<string>(await _state.ReadAsync(VirtualDjLibrary.LastSourceKey)??"null"):null;
            if(path==null&&choice==0)
                path=DjLibraryDiscovery.Discover(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)).FirstOrDefault(s=>s.Kind=="VirtualDJ")?.Path;
            if(path==null){var files=await StorageProvider.OpenFilePickerAsync(new(){Title="VirtualDJ database.xml auswählen",AllowMultiple=false,FileTypeFilter=[new("VirtualDJ-Datenbank"){Patterns=["*.xml"]}]});path=files.FirstOrDefault()?.TryGetLocalPath();}
            if(path==null)return;
            if(!File.Exists(path)){Status("VirtualDJ-Quelle nicht erreichbar. Bitte „Andere database.xml wählen“ verwenden.");return;}
        }
        else
        {
            var file=await StorageProvider.SaveFilePickerAsync(new(){Title="VirtualDJ-Liste exportieren",SuggestedFileName=choice==3?"Cratebase-Club-Collection.vdjfolder":"Cratebase-Playlist.vdjfolder",DefaultExtension="vdjfolder",FileTypeChoices=[new("VirtualDJ-Liste"){Patterns=["*.vdjfolder"]}]});path=file?.TryGetLocalPath();if(path==null)return;
            var parent=Path.GetDirectoryName(path)!;
            if(File.Exists(Path.Combine(parent,"database.xml"))&&Path.GetFileName(path).Equals("database.xml",StringComparison.OrdinalIgnoreCase)){Status("Bitte eine separate .vdjfolder-Datei wählen.");return;}
        }
        using var job=_job=new();_syncActive=true;_cancel.IsVisible=true;
        try
        {
            if(choice<2)
            {
                await ImportVirtualDjCoreAsync(path,job.Token);
            }
            else
            {
                var pane=_panes[_active];var source=choice==3?new(LibraryTargetKind.ClubCollection,"Club Collection"):pane.Source;
                var request=choice==3?new TrackQuery(source):new(source,pane.Search,pane.Sort,pane.Descending,Filters:pane.Options.Filters,SearchField:pane.SearchField);
                var all=new List<Track>();
                for(var offset=0;;offset+=1000){var page=await _query.QueryAsync(request with{Limit=1000,Offset=offset},job.Token);all.AddRange(page);if(page.Count<1000)break;}
                if(Path.GetExtension(path).ToLowerInvariant()!=".vdjfolder")throw new IOException("Bitte als separate .vdjfolder-Datei speichern.");
                await VirtualDjListWriter.WriteAsync(path,all,await _roots.GetAllAsync(job.Token),job.Token);
                Status($"VirtualDJ: {all.Count:N0} Tracks als Liste exportiert: {path}");
            }
        }
        catch(OperationCanceledException){Status("VirtualDJ-Auftrag abgebrochen. Bereits importierte Tracks bleiben erhalten; erneuter Import ist möglich.");}
        catch(Exception ex){Status("VirtualDJ: "+ex.Message);await Choose("VirtualDJ · Fehler",ex.Message,["Schließen"]);}
        finally{_job=null;_syncActive=false;_cancel.IsVisible=false;}
    }
    private async Task ImportVirtualDjSourceAsync(string path)
    {
        if(_planningCues==null){Status("Cue-Repository nicht verfügbar.");return;}
        using var job=_job=new();_syncActive=true;_cancel.IsVisible=true;
        try{await ImportVirtualDjCoreAsync(path,job.Token);}
        catch(OperationCanceledException){Status("VirtualDJ-Import abgebrochen.");}
        catch(Exception ex){Status("VirtualDJ: "+ex.Message);}
        finally{_job=null;_syncActive=false;_cancel.IsVisible=false;}
    }
    private async Task ImportVirtualDjCoreAsync(string path,CancellationToken ct)
    {
        var before=await Task.Run(()=>DjLibraryDiscovery.Inspect("VirtualDJ",path),ct);
        var adapter=new VirtualDjLibrary(_tracks,_roots,_playlists,_planningCues!,_state);var progress=new Progress<string>(Status);
        var result=await Task.Run(()=>adapter.ImportAsync(path,progress,ct),ct);
        _revealPlaylist=result.RootId;await ReloadBrowsers();await Open(new(LibraryTargetKind.PlaylistFolder,"VirtualDJ",result.RootId),_active);await RefreshLists();
        await RecordDjImportAsync("VirtualDJ",path,before?.Stamp,result.Warnings.Count);
        Status($"VirtualDJ: {result.Tracks:N0} Tracks · {result.Lists:N0} Listen · {result.Cues:N0} Cue-/Grid-Punkte · {result.Missing:N0} nicht erreichbar · Quelle: {path}");
        if(result.Warnings.Count>0)await Choose("VirtualDJ · Hinweise",string.Join("\n",result.Warnings.Take(40)),["Schließen"]);
    }

}
