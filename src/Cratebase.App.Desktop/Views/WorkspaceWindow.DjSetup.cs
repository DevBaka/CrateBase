using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Cratebase.Import;

namespace Cratebase.App.Desktop.Views;

public sealed partial class WorkspaceWindow
{
    private DjLibraryPreferences _djPreferences=new();
    private bool _djLoaded,_djChecking;
    private readonly SemaphoreSlim _djCheckGate=new(1,1);
    private readonly TextBlock _djStatus=new(){Name="DjLibraryStatus",TextWrapping=TextWrapping.Wrap,FontSize=12};
    private readonly DispatcherTimer _djTimer=new(){Interval=TimeSpan.FromSeconds(30)};
    private Control BuildDjBanner()
    {
        var grid=new Grid{ColumnDefinitions=new("*,Auto,Auto"),ColumnSpacing=8,Margin=new Thickness(0,8,0,0)};grid.Children.Add(_djStatus);
        var setup=Button("DJ-Software einrichten",DjSetupAsync);setup.Name="DjLibrarySetup";Grid.SetColumn(setup,1);grid.Children.Add(setup);
        var refresh=Button("Library-Stände übernehmen",UpdateDjLibrariesAsync);ToolTip.SetTip(refresh,"Gespeicherte Quellen in Cratebase einlesen. Kein ungefragtes Schreiben in DJ-Datenbanken.");Grid.SetColumn(refresh,2);grid.Children.Add(refresh);return grid;
    }
    private async Task LoadDjPreferencesAsync()
    {
        if(_djLoaded)return;
        _djPreferences=JsonSerializer.Deserialize<DjLibraryPreferences>(await _state.ReadAsync(DjLibraryPreferences.StateKey)??"{}")??new();_djLoaded=true;
        if(!_djPreferences.Configured){_djPreferences.TraktorPath??=await _sync.GetSourcePathAsync();_djPreferences.VirtualDjPath??=JsonSerializer.Deserialize<string>(await _state.ReadAsync(VirtualDjLibrary.LastSourceKey)??"null");}
    }
    private Task SaveDjPreferencesAsync()=>_state.WriteAsync(DjLibraryPreferences.StateKey,JsonSerializer.Serialize(_djPreferences));
    private async Task InitializeDjLibrariesAsync()
    {
        await LoadDjPreferencesAsync();await CheckDjLibrariesAsync();
        _djTimer.Tick+=async(_,_)=>{if(!_djChecking)await Safe(CheckDjLibrariesAsync);};_djTimer.Start();
        Closed+=(_,_)=>_djTimer.Stop();
    }
    private async Task<IReadOnlyList<DjLibrarySource>> DiscoverDjSourcesAsync()
    {
        var documents=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);var roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var paths=new[]{("Traktor",_djPreferences.TraktorPath),("VirtualDJ",_djPreferences.VirtualDjPath)};
        return await Task.Run(()=>DjLibraryDiscovery.Discover(documents,local,roaming,paths));
    }
    private async Task CheckDjLibrariesAsync()
    {
        if(_closing)return;await _djCheckGate.WaitAsync();_djChecking=true;
        try
        {
            await LoadDjPreferencesAsync();var sources=await DiscoverDjSourcesAsync();if(_closing)return;
            if(!_djPreferences.Configured){_djStatus.Text="Ersteinrichtung: Hauptsoftware wählen (Traktor / VirtualDJ). "+(sources.Count>0?$"{sources.Count} Library-Quelle(n) gefunden; zuletzt geändert: {sources[0].Kind}.":"Quellen lassen sich manuell auswählen.");return;}
            var hints=new List<string>{$"Primär: {_djPreferences.Primary}"};
            var running=await Task.Run(()=>new[]{("Traktor","Traktor"),("VirtualDJ","virtualdj")}.Where(pair=>Running(pair.Item2)).Select(pair=>pair.Item1).ToArray());
            if(running.Length>0)hints.Add("Geöffnet: "+string.Join(" / ",running));
            if(sources.Count>0)hints.Add($"Zuletzt geänderte Library: {sources[0].Kind} ({sources[0].ModifiedUtc.ToLocalTime():dd.MM. HH:mm}; Nutzung nur vermutet)");
            if(_djPreferences.WatchChanges)
            {
                foreach(var (kind,path) in new[]{("Traktor",_djPreferences.TraktorPath),("VirtualDJ",_djPreferences.VirtualDjPath)})
                {
                    if(string.IsNullOrWhiteSpace(path))continue;
                    var source=sources.FirstOrDefault(s=>s.Kind==kind&&s.Path.Equals(System.IO.Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase));
                    if(source==null)hints.Add(kind+": Quelle nicht erreichbar");
                    else if(_djPreferences.ImportedStamps.GetValueOrDefault(kind)!=source.Stamp)hints.Add(kind+": neuer/ungeprüfter Stand – übernehmen");
                    else hints.Add(kind+": importierter Stand aktuell"+(_djPreferences.PreservedConflicts.GetValueOrDefault(kind)>0?"; lokale Konflikte beibehalten":""));
                }
            }
            else hints.Add("Änderungsüberwachung aus");
            hints.Add("Rückweg: Traktor-NML-Abgleich · VirtualDJ-Listenexport");_djStatus.Text=string.Join(" · ",hints);
        }
        finally{_djChecking=false;_djCheckGate.Release();}
        static bool Running(string name){try{var processes=Process.GetProcessesByName(name);var result=processes.Length>0;foreach(var p in processes)p.Dispose();return result;}catch(InvalidOperationException){return false;}catch(System.ComponentModel.Win32Exception){return false;}}
    }
    private async Task RecordDjImportAsync(string kind,string path,string? before,int conflicts=0)
    {
        await LoadDjPreferencesAsync();var after=await Task.Run(()=>DjLibraryDiscovery.Inspect(kind,path));
        if(kind=="Traktor")_djPreferences.TraktorPath=path;else _djPreferences.VirtualDjPath=path;
        if(after!=null&&after.Stamp==before)_djPreferences.ImportedStamps[kind]=after.Stamp;
        else _djPreferences.ImportedStamps.Remove(kind);
        _djPreferences.PreservedConflicts[kind]=conflicts;await SaveDjPreferencesAsync();await CheckDjLibrariesAsync();
    }
    private async Task UpdateDjLibrariesAsync()
    {
        if(_job!=null||_syncActive||_planningView?.Busy==true){Status("Bitte den laufenden Auftrag abwarten.");return;}
        await LoadDjPreferencesAsync();if(!_djPreferences.Configured){await DjSetupAsync();return;}
        foreach(var kind in new[]{_djPreferences.Primary,_djPreferences.Primary=="Traktor"?"VirtualDJ":"Traktor"})
        {
            var path=kind=="Traktor"?_djPreferences.TraktorPath:_djPreferences.VirtualDjPath;if(string.IsNullOrWhiteSpace(path))continue;
            if(!File.Exists(path)){Status(kind+": Quelle nicht erreichbar: "+path);continue;}
            if(kind=="Traktor"){await _state.WriteAsync("traktor-nml-source",JsonSerializer.Serialize(path));await ImportAsync();}
            else await ImportVirtualDjSourceAsync(path);
        }
        await CheckDjLibrariesAsync();
    }
    private async Task DjSetupAsync()
    {
        if(_job!=null||_syncActive||_planningView?.Busy==true){Status("Bitte den laufenden Auftrag abwarten.");return;}
        await LoadDjPreferencesAsync();var sources=(await DiscoverDjSourcesAsync()).ToList();
        var window=Dialog("Cratebase · DJ-Software einrichten",940,700);var panel=new StackPanel{Margin=new Thickness(20),Spacing=10};
        panel.Children.Add(new TextBlock{Text="Welche DJ-Software nutzt du hauptsächlich?",FontSize=22});
        panel.Children.Add(new TextBlock{Text="Die Hauptsoftware bleibt deine feste Vorgabe. Geöffnete Programme und zuletzt geänderte Libraries werden zusätzlich erkannt und angezeigt; Dateiänderungen können auch durch Kopieren oder Syncthing entstehen.",TextWrapping=TextWrapping.Wrap});
        var primary=new ComboBox{Name="DjPrimarySoftware",ItemsSource=new[]{"Traktor","VirtualDJ"},SelectedItem=_djPreferences.Configured?_djPreferences.Primary:sources.FirstOrDefault()?.Kind??"Traktor"};panel.Children.Add(primary);
        var picks=new Dictionary<string,ComboBox>();
        foreach(var kind in new[]{"Traktor","VirtualDJ"})
        {
            panel.Children.Add(new TextBlock{Text=kind=="Traktor"?"Traktor collection.nml (optional)":"VirtualDJ database.xml (optional)"});
            var list=sources.Where(s=>s.Kind==kind).ToList();var saved=kind=="Traktor"?_djPreferences.TraktorPath:_djPreferences.VirtualDjPath;
            var picker=new ComboBox{Name="DjSource"+kind,ItemsSource=list,HorizontalAlignment=HorizontalAlignment.Stretch,SelectedItem=list.FirstOrDefault(s=>s.Path.Equals(saved,StringComparison.OrdinalIgnoreCase))??list.FirstOrDefault()};picks[kind]=picker;panel.Children.Add(picker);
            var row=new WrapPanel();var browse=new Button{Content=kind+"-Quelle auswählen …",Margin=new Thickness(3)};
            browse.Click+=async(_,_)=>
            {
                try
                {
                    var files=await window.StorageProvider.OpenFilePickerAsync(new(){AllowMultiple=false,Title=kind+"-Library wählen",FileTypeFilter=[new(kind){Patterns=kind=="Traktor"?["*.nml"]:["*.xml"]}]});if(files.FirstOrDefault()?.TryGetLocalPath() is not {} path)return;
                    var source=await Task.Run(()=>DjLibraryDiscovery.Inspect(kind,path));if(source==null){Status("Quelle nicht erreichbar.");return;}
                    list.RemoveAll(s=>s.Path.Equals(source.Path,StringComparison.OrdinalIgnoreCase));list.Insert(0,source);picker.ItemsSource=list.ToArray();picker.SelectedItem=source;
                }
                catch(Exception ex){Status(ex.Message);}
            };row.Children.Add(browse);var none=new Button{Content="Nicht verbinden",Margin=new Thickness(3)};none.Click+=(_,_)=>picker.SelectedItem=null;row.Children.Add(none);panel.Children.Add(row);
        }
        var watch=new CheckBox{Content="Library-Dateien alle 30 Sekunden auf Änderungen prüfen und im UI melden",IsChecked=_djPreferences.WatchChanges};panel.Children.Add(watch);
        panel.Children.Add(new TextBlock{Text="Übernahme nach Cratebase: Traktor mit NML-Konfliktvorschau; VirtualDJ mit Schutz lokaler Tags/Playlisten. Zurück nach Traktor: separate NML exportieren, dort übernehmen und bestätigen. Zurück nach VirtualDJ: Listenexport; noch kein vollständiger Metadaten-/Cue-Rückabgleich. Originaldatenbanken werden nicht im Hintergrund überschrieben.",TextWrapping=TextWrapping.Wrap,Foreground=Muted});
        var message=new TextBlock{TextWrapping=TextWrapping.Wrap};panel.Children.Add(message);var buttons=new WrapPanel();
        var save=new Button{Content="Einrichtung speichern",Margin=new Thickness(3)};save.Click+=async(_,_)=>
        {
            var kind=primary.SelectedItem as string??"Traktor";if(picks[kind].SelectedItem is not DjLibrarySource){message.Text="Bitte eine Quelle für die Hauptsoftware wählen oder später einrichten.";return;}
            try
            {
                _djPreferences.Primary=kind;_djPreferences.TraktorPath=(picks["Traktor"].SelectedItem as DjLibrarySource)?.Path;_djPreferences.VirtualDjPath=(picks["VirtualDJ"].SelectedItem as DjLibrarySource)?.Path;_djPreferences.WatchChanges=watch.IsChecked==true;_djPreferences.Configured=true;
                await _state.WriteAsync("traktor-nml-source",JsonSerializer.Serialize(_djPreferences.TraktorPath));await _state.WriteAsync(VirtualDjLibrary.LastSourceKey,JsonSerializer.Serialize(_djPreferences.VirtualDjPath));
                await SaveDjPreferencesAsync();window.Close();await CheckDjLibrariesAsync();Status("Einrichtung gespeichert. Mit „Library-Stände übernehmen“ die Quellen importieren.");
            }
            catch(Exception ex){message.Text=ex.Message;}
        };buttons.Children.Add(save);var cancel=new Button{Content="Später",Margin=new Thickness(3)};cancel.Click+=(_,_)=>window.Close();buttons.Children.Add(cancel);panel.Children.Add(buttons);window.Content=new ScrollViewer{Content=panel};await window.ShowDialog(this);
    }
}
