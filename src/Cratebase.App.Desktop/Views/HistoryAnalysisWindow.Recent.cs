using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Cratebase.Core.Models;
using Cratebase.Import;

namespace Cratebase.App.Desktop.Views;

public sealed partial class HistoryAnalysisWindow
{
    private string[] _historySources=[];
    private sealed class RecentChoice(RecentTraktorHistory history)
    {
        public bool Include {get;set;}
        public RecentTraktorHistory History {get;}=history;
        public string Name=>History.Name;
        public string Version=>History.Version;
        public string Date=>History.SessionDate.ToString("dd.MM.yyyy");
        public string Modified=>History.ModifiedUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm");
        public string Hint=>History.Hint;
        public string Path=>History.Path;
    }
    internal static IReadOnlyList<HistoryAudioTrack> ReadHistoryCandidates(IReadOnlyList<string> paths,CancellationToken ct)
    {
        var result=new Dictionary<string,HistoryAudioTrack>(StringComparer.OrdinalIgnoreCase);
        foreach(var path in paths){ct.ThrowIfCancellationRequested();foreach(var track in TraktorHistoryReader.Read(path)){ct.ThrowIfCancellationRequested();result.TryAdd(track.Path,track);}}
        return result.Values.Select((track,i)=>new HistoryAudioTrack(i+1,track.Path,track.Artist,track.Title)).ToArray();
    }
    private async Task PickRecentHistoryAsync()
    {
        var saved=Path.Combine(_directory,"history-search-folders.json");
        var folders=HistorySessionCatalog.DefaultFolders().ToList();
        try{if(File.Exists(saved))folders.AddRange(JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(saved,_job!.Token))??[]);}catch(JsonException){}catch(IOException){}
        if(_historySources.Length>0)folders.AddRange(_historySources.Select(p=>Path.GetDirectoryName(p)!));
        else if(File.Exists(_history.Text))folders.Add(Path.GetDirectoryName(_history.Text!)!);
        var recording=_recording.Text;var token=_job!.Token;
        var window=new Window{Title="Passende Traktor-History suchen",Width=1160,Height=720,MinWidth=850,MinHeight=600,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var panel=new Grid{Margin=new Thickness(16),RowDefinitions=new("Auto,Auto,*,Auto,Auto,Auto"),RowSpacing=8};
        panel.Children.Add(new TextBlock{Text="Letzte Historys aus allen gefundenen Traktor-Versionsordnern. Datum der Aufnahme dient nur zur Vorauswahl. Den tatsächlichen Song-Nachweis liefert anschließend der Audio-Abgleich. Bei geteilten Sessions mehrere Historys gemeinsam verwenden.",TextWrapping=TextWrapping.Wrap});
        var limit=new ComboBox{Name="RecentHistoryLimit",ItemsSource=new[]{10,20},SelectedItem=20,Width=80};var controls=new WrapPanel();controls.Children.Add(new TextBlock{Text="Letzte",VerticalAlignment=VerticalAlignment.Center});controls.Children.Add(limit);
        var reload=new Button{Content="Aktualisieren",Margin=new Thickness(4)};controls.Children.Add(reload);var folderButton=new Button{Content="History-Ordner hinzufügen …",Margin=new Thickness(4)};controls.Children.Add(folderButton);Grid.SetRow(controls,1);panel.Children.Add(controls);
        var table=new DataGrid{Name="RecentTraktorHistories",AutoGenerateColumns=false,CanUserResizeColumns=true,IsReadOnly=false,SelectionMode=DataGridSelectionMode.Extended,RowHeight=28,FontSize=12};
        table.Columns.Add(new DataGridCheckBoxColumn{Header="✓",Binding=new Binding("Include"),Width=new(40)});
        foreach(var c in new[]{("History","Name",290),("Traktor-Version","Version",200),("Session-Datum","Date",125),("Geändert","Modified",165),("Einordnung zur Aufnahme","Hint",450)})table.Columns.Add(new DataGridTextColumn{Header=c.Item1,Binding=new Binding(c.Item2),Width=new(c.Item3),IsReadOnly=true});
        Grid.SetRow(table,2);panel.Children.Add(table);var details=new TextBox{IsReadOnly=true,AcceptsReturn=true,Height=100,TextWrapping=TextWrapping.Wrap};Grid.SetRow(details,3);panel.Children.Add(details);
        var message=new TextBlock{TextWrapping=TextWrapping.Wrap};Grid.SetRow(message,4);panel.Children.Add(message);var actions=new WrapPanel();var use=new Button{Content="Ausgewählte History übernehmen",Margin=new Thickness(3)};var combine=new Button{Content="Markierte Historys gemeinsam prüfen",Margin=new Thickness(3)};actions.Children.Add(use);actions.Children.Add(combine);var all=new Button{Content="Alle angezeigten gemeinsam prüfen",Margin=new Thickness(3)};actions.Children.Add(all);var cancel=new Button{Content="Schließen",Margin=new Thickness(3)};cancel.Click+=(_,_)=>window.Close();actions.Children.Add(cancel);Grid.SetRow(actions,5);panel.Children.Add(actions);window.Content=panel;
        var generation=0;var previewGeneration=0;var closed=false;
        window.Closed+=(_,_)=>{closed=true;generation++;previewGeneration++;};
        async Task Load()
        {
            var epoch=++generation;var paths=folders.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();var count=(int)(limit.SelectedItem??20);reload.IsEnabled=false;folderButton.IsEnabled=false;use.IsEnabled=false;combine.IsEnabled=false;all.IsEnabled=false;message.Text="Historys werden gesucht …";
            try
            {
                var found=await Task.Run(()=>RecentTraktorHistories.Find(paths,count,recording,token),token);if(closed||generation!=epoch)return;
                var rows=found.Select(h=>new RecentChoice(h)).ToArray();table.ItemsSource=rows;table.SelectedItem=rows.FirstOrDefault();
                message.Text=$"{rows.Length} Historys · {paths.Length} Suchordner · "+(found.Any(r=>r.DateDistance!=null)?"nach Nähe zum Aufnahmedatum vorsortiert":"neueste zuerst")+". Identische Kopien werden nur einmal angezeigt.";
                if(rows.Length==0)details.Text="Kein History-Ordner gefunden? Über „History-Ordner hinzufügen“ deinen Traktor-History-Ordner wählen.";
            }
            catch(OperationCanceledException){}catch(Exception ex){if(!closed)message.Text=ex.Message;}
            finally{if(!closed&&generation==epoch){reload.IsEnabled=true;folderButton.IsEnabled=true;use.IsEnabled=true;combine.IsEnabled=true;all.IsEnabled=true;}}
        }
        table.SelectionChanged+=async(_,_)=>
        {
            var epoch=++previewGeneration;if(table.SelectedItem is not RecentChoice choice)return;
            try
            {
                var path=choice.Path;var tracks=await Task.Run(()=>TraktorHistoryReader.Read(path),token);if(closed||previewGeneration!=epoch)return;
                details.Text=choice.Path+"\n"+$"{tracks.Count} verschiedene Track-Kandidaten:\n"+string.Join(" · ",tracks.Take(8).Select(t=>t.Artist+" – "+t.Title));
            }
            catch(Exception ex){if(!closed&&previewGeneration==epoch)details.Text=choice.Path+"\nNicht lesbar: "+ex.Message;}
        };
        async Task Accept(bool multiple)
        {
            table.CommitEdit();var paths=multiple?table.ItemsSource!.Cast<RecentChoice>().Where(c=>c.Include).Select(c=>c.Path).ToArray():table.SelectedItem is RecentChoice selected?[selected.Path]:[];
            if(paths.Length==0){message.Text="Bitte eine History auswählen oder mehrere Checkboxen markieren.";return;}
            try
            {
                var candidates=await Task.Run(()=>ReadHistoryCandidates(paths,token),token);if(closed)return;
                _historySources=paths;_history.Text=paths.Length==1?paths[0]:$"{paths.Length} Historys · {candidates.Count} verschiedene Track-Kandidaten";
                _status.Text=$"History-Auswahl übernommen: {paths.Length} Datei(en), {candidates.Count} Kandidaten. „Audio-Abgleich starten“ prüft sie in der Aufnahme.";window.Close();
            }
            catch(Exception ex){if(!closed)message.Text="Auswahl nicht übernommen: "+ex.Message;}
        }
        all.Click+=async(_,_)=>{foreach(var row in table.ItemsSource!.Cast<RecentChoice>())row.Include=true;await Accept(true);};
        use.Click+=async(_,_)=>await Accept(false);combine.Click+=async(_,_)=>await Accept(true);reload.Click+=async(_,_)=>await Load();limit.SelectionChanged+=async(_,_)=>await Load();
        folderButton.Click+=async(_,_)=>
        {
            try
            {
                var selected=await window.StorageProvider.OpenFolderPickerAsync(new(){Title="Traktor-History-Ordner wählen",AllowMultiple=false});if(selected.FirstOrDefault()?.TryGetLocalPath() is not {} path)return;
                if(Directory.Exists(Path.Combine(path,"History")))path=Path.Combine(path,"History");folders.Add(path);Directory.CreateDirectory(_directory);await File.WriteAllTextAsync(saved,JsonSerializer.Serialize(folders.Distinct(StringComparer.OrdinalIgnoreCase)),token);await Load();
            }
            catch(Exception ex){if(!closed)message.Text=ex.Message;}
        };
        window.Opened+=async(_,_)=>await Load();await window.ShowDialog(this);
    }
}
