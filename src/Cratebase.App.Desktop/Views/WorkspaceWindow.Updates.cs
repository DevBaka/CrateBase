using System.Diagnostics;
using Avalonia.Controls;
using Cratebase.App.Desktop.Services;
namespace Cratebase.App.Desktop.Views;

public sealed partial class WorkspaceWindow
{
 private async Task UpdatesDialogAsync()
 {
  var dialog=Dialog("Cratebase · Updates",700,590);var panel=new StackPanel{Margin=new Avalonia.Thickness(20),Spacing=12};
  var current=GitHubUpdates.ReadBuild(AppContext.BaseDirectory);panel.Children.Add(new TextBlock{Text="GitHub · "+GitHubUpdates.Repository,FontSize=18});panel.Children.Add(new TextBlock{Text=current==null?"Lokaler Entwicklungsstand · Versionsvergleich erst nach Installation eines Release-Pakets möglich.":"Installierter Build: "+current,TextWrapping=Avalonia.Media.TextWrapping.Wrap});
  var channel=new ComboBox{ItemsSource=new[]{"Stabil · veröffentlichte Versionen","Main · Entwicklungsstand"},SelectedIndex=await _state.ReadAsync("update-channel-v1")=="main"?1:0};panel.Children.Add(channel);
  var status=new TextBlock{Text="Stabil: freigegebene Versionen. Main: neuester Commit mit automatisch gebautem Windows-Paket.",TextWrapping=Avalonia.Media.TextWrapping.Wrap};var notes=new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=Avalonia.Media.TextWrapping.Wrap,Height=130};var progress=new ProgressBar{Minimum=0,Maximum=100};panel.Children.Add(status);panel.Children.Add(progress);panel.Children.Add(notes);
  using var lifetime=new CancellationTokenSource();using var http=new HttpClient{Timeout=TimeSpan.FromMinutes(15)};var updater=new GitHubUpdates(http);DesktopRelease? release=null;string? package=null;var working=false;
  var check=new Button{Content="Nach Updates suchen",Name="CheckGitHubUpdate"};var download=new Button{Content="Update herunterladen",IsEnabled=false};
  channel.SelectionChanged+=async(_,_)=>{release=null;package=null;download.IsEnabled=false;notes.Text="";status.Text=channel.SelectedIndex==1?"Main kann unfertige Änderungen enthalten. Neue Commits werden auch während des Paketbaus angezeigt.":"Stabile veröffentlichte Versionen prüfen.";await _state.WriteAsync("update-channel-v1",channel.SelectedIndex==1?"main":"stable");};
  check.Click+=async(_,_)=>{if(working)return;working=true;channel.IsEnabled=check.IsEnabled=download.IsEnabled=false;package=null;try{
   status.Text="GitHub wird geprüft …";using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);timeout.CancelAfter(TimeSpan.FromSeconds(30));if(channel.SelectedIndex==1){
    var result=await updater.CheckMainAsync(GitHubUpdates.ReadCommit(AppContext.BaseDirectory),timeout.Token);release=result.Package;notes.Text=result.Message;
    status.Text=result.Current?"Main ist aktuell · "+result.Commit[..8]:release==null?"Neuer Main-Stand: "+result.Commit[..8]+". Windows-Paket noch nicht verfügbar: Build läuft, ist fehlgeschlagen oder der Workflow wurde noch nicht aktiviert.":"Main-Update verfügbar · "+result.Commit[..8];
   }else{release=await updater.CheckAsync(timeout.Token);notes.Text=release?.Notes;
   status.Text=release==null?"Noch kein veröffentlichtes Windows-Update verfügbar. Auf GitHub muss zuerst ein Release mit dem Installations-ZIP veröffentlicht werden.":GitHubUpdates.Newer(release.Build,current)?"Verfügbar: "+release.Tag+" · Build "+release.Build:"Du verwendest bereits diesen oder einen neueren Build.";}download.Content="Update herunterladen";download.IsEnabled=release!=null&&(channel.SelectedIndex==1||GitHubUpdates.Newer(release.Build,current));
  }catch(OperationCanceledException){if(!lifetime.IsCancellationRequested)status.Text="GitHub antwortet nicht rechtzeitig. Bitte erneut versuchen.";}catch(Exception ex){status.Text="Update-Prüfung fehlgeschlagen: "+ex.Message;}finally{working=false;channel.IsEnabled=check.IsEnabled=true;}};
  download.Click+=async(_,_)=>{
   if(working||release==null)return;
   if(package!=null){Process.Start(new ProcessStartInfo(package){UseShellExecute=true});return;}
   working=true;channel.IsEnabled=check.IsEnabled=download.IsEnabled=false;progress.Value=0;
   try{status.Text="Paket wird geladen und geprüft …";var staging=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","updates",Guid.NewGuid().ToString("N"));package=await updater.DownloadAsync(release,staging,new Progress<int>(p=>progress.Value=p),lifetime.Token);
    status.Text="Paket geprüft. Cratebase schließen und im Paketordner installer.bat starten. Als Ziel denselben Installationsordner wählen; Collections und Einstellungen bleiben erhalten.";download.Content="Paketordner öffnen";download.IsEnabled=true;
   }catch(OperationCanceledException){}catch(Exception ex){status.Text="Download abgebrochen: "+ex.Message;}finally{working=false;channel.IsEnabled=check.IsEnabled=true;}
  };
  panel.Children.Add(new WrapPanel{Children={check,download,Button("GitHub-Releases öffnen",()=>{Process.Start(new ProcessStartInfo(GitHubUpdates.ReleasesPage){UseShellExecute=true});return Task.CompletedTask;})}});
  panel.Children.Add(new TextBlock{Text="Die App lädt fertige Installationspakete. Git, Python oder ein .NET-SDK müssen Nutzer dafür nicht selbst einrichten.",TextWrapping=Avalonia.Media.TextWrapping.Wrap});dialog.Content=panel;dialog.Closed+=(_,_)=>lifetime.Cancel();await dialog.ShowDialog(this);
 }
}
