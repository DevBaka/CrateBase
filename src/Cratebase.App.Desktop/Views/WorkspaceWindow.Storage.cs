using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Cratebase.Server;
namespace Cratebase.App.Desktop.Views;
public sealed partial class WorkspaceWindow
{
    private async Task StorageSettingsAsync()
    {
        var store=_server?.Collaboration??throw new InvalidOperationException("Collection-Verwaltung nicht verfügbar.");
        var saved=await store.ReadAsync();var dialog=Dialog("Cratebase · Dateispeicher",720,440);using var lifetime=new CancellationTokenSource();
        var form=new StackPanel{Spacing=12,Margin=new Thickness(18)};
        form.Children.Add(new TextBlock{Text="Ein Dateispeicher · mehrere Collections",FontSize=21,FontWeight=FontWeight.Bold});
        form.Children.Add(new TextBlock{Text="Collections, eigene Tags und Playlisten sind Datenbank-Zuordnungen. Gemeinsame / übernommene Musik liegt in einem Collection-Ordner. Deine ursprüngliche Musikbibliothek wird dadurch nicht verschoben. USB-/Club-Export bleibt eine separate, bewusst gestartete Kopie mit Exportstruktur.",TextWrapping=TextWrapping.Wrap});
        var directory=new TextBox{Text=saved.CollectionStorageDirectory??Collaboration.DefaultCollectionDirectory(""),Name="CollectionStorageDirectory"};form.Children.Add(directory);
        CancellationTokenSource? moving=null;
        var status=new TextBlock{TextWrapping=TextWrapping.Wrap,Name="CollectionStorageStatus"};var pick=new Button{Content="Anderen Ordner auswählen …"};var preview=new Button{Content="Verschieben prüfen"};var move=new Button{Content="Dateien zusammenführen / Speicher verschieben",Name="CollectionStorageMove"};var cancel=new Button{Content="Abbrechen",IsEnabled=false};
        var row=new WrapPanel();foreach(var control in new[]{pick,preview,move,cancel})row.Children.Add(control);form.Children.Add(row);form.Children.Add(status);dialog.Content=form;
        pick.Click+=async(_,_)=>{var chosen=await dialog.StorageProvider.OpenFolderPickerAsync(new(){Title="Cratebase-Dateispeicher",AllowMultiple=false});if(chosen.Count>0)directory.Text=chosen[0].TryGetLocalPath();};
        preview.Click+=async(_,_)=>await Safe(async()=>{var plan=await store.PlanStorageAsync(directory.Text??"",lifetime.Token);status.Text=$"{plan.TrackIds.Length:N0} bestehende Collection-Dateien · {plan.Bytes/1_000_000_000d:N2} GB · {plan.Missing:N0} nicht erreichbar. Bereits umgezogene Dateien werden übersprungen. Track-IDs, Tags, Cues und Playlisten bleiben erhalten.";});
        move.Click+=async(_,_)=>
        {
            move.IsEnabled=preview.IsEnabled=pick.IsEnabled=directory.IsEnabled=false;cancel.IsEnabled=true;
            moving=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            try
            {
                var report=new Progress<CollectionStorageProgress>(p=>status.Text=$"{p.Completed:N0}/{p.Total:N0} Dateien · {p.Bytes/1_000_000_000d:N2} GB · {p.Message}");
                var result=await store.MoveStorageAsync(directory.Text??"",report,moving.Token);
                status.Text=$"Dateispeicher gespeichert: {result.Directory}\n{result.Moved:N0} Dateien verschoben · {result.Missing:N0} fehlend · {result.RetainedOriginals:N0} gesperrte Altdateien beibehalten.";
                await ReloadBrowsers();await RefreshLists();
            }
            catch(OperationCanceledException){status.Text="Verschieben abgebrochen. Bereits geprüfte Kopien und ihre Zuordnungen bleiben erhalten; Altdateien werden bei Abbruch nicht gelöscht. Du kannst denselben Umzug erneut starten.";}
            catch(Exception ex){status.Text="Verschieben nicht abgeschlossen: "+ex.Message+" · Originale bleiben für einen erneuten Versuch erhalten.";}
            finally{moving.Dispose();moving=null;move.IsEnabled=preview.IsEnabled=pick.IsEnabled=directory.IsEnabled=true;cancel.IsEnabled=false;}
        };
        cancel.Click+=(_,_)=>moving?.Cancel();dialog.Closed+=(_,_)=>lifetime.Cancel();await dialog.ShowDialog(this);
    }
}
