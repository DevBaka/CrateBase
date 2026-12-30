using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;
using Cratebase.App.Desktop.Services;
namespace Cratebase.App.Desktop.Views;

public sealed partial class WorkspaceWindow
{
 internal async Task ShowUpdateResultAsync(string report)
 {
  try
  {
   var root=Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","updates"))+Path.DirectorySeparatorChar;
   var path=Path.GetFullPath(report);
   if(!path.StartsWith(root,StringComparison.OrdinalIgnoreCase)||!File.Exists(path)||new FileInfo(path).Length>32768)return;
   using var json=System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(path));
   if(json.RootElement.GetProperty("phase").GetString()=="failed")await Choose("Update nicht installiert",json.RootElement.GetProperty("message").GetString()+"\nDie vorherige Version wurde wieder gestartet.\nDetails: "+path,["Schließen"]);
  }catch(Exception ex) when(ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException){Status("Updatebericht konnte nicht gelesen werden: "+ex.Message);}
 }
 private Task UpdatesDialogAsync()=>UpdatesDialogCoreAsync(null);
 private async Task UpdatesDialogCoreAsync(HttpClient? suppliedHttp)
 {
  var dialog=Dialog("Cratebase · Updates",700,590);var panel=new StackPanel{Margin=new Avalonia.Thickness(20),Spacing=12};
  var current=GitHubUpdates.ReadBuild(AppContext.BaseDirectory);panel.Children.Add(new TextBlock{Text="GitHub · "+GitHubUpdates.Repository,FontSize=18});panel.Children.Add(new TextBlock{Text=current==null?"Lokaler Entwicklungsstand · Versionsvergleich erst nach Installation eines Release-Pakets möglich.":"Installierter Build: "+current,TextWrapping=Avalonia.Media.TextWrapping.Wrap});
  var channel=new ComboBox{ItemsSource=new[]{"Stabil · veröffentlichte Versionen","Main · Entwicklungsstand"},SelectedIndex=await _state.ReadAsync("update-channel-v1")=="main"?1:0};panel.Children.Add(channel);
  var status=new TextBlock{Text="Stabil: freigegebene Versionen. Main: neuester Commit mit automatisch gebautem Windows-Paket.",TextWrapping=Avalonia.Media.TextWrapping.Wrap};var notes=new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=Avalonia.Media.TextWrapping.Wrap,Height=130};var progress=new ProgressBar{Minimum=0,Maximum=100};panel.Children.Add(status);panel.Children.Add(progress);panel.Children.Add(notes);
  using var lifetime=new CancellationTokenSource();using var http=suppliedHttp??new HttpClient{Timeout=TimeSpan.FromMinutes(15)};var updater=new GitHubUpdates(http);DesktopRelease? release=null;string? package=null;var working=false;var reinstall=false;
  var check=new Button{Content="Nach Updates suchen",Name="CheckGitHubUpdate"};var download=new Button{Content="Aktualisieren & neu starten",Name="DownloadGitHubUpdate",IsEnabled=false};
  var retry=new DispatcherTimer{Interval=TimeSpan.FromMinutes(1)};var retries=0;var automatic=false;var buildLink="https://github.com/"+GitHubUpdates.Repository+"/actions/workflows/main-build.yml";
  retry.Tick+=(_,_)=>{if(working||channel.SelectedIndex!=1||retries<=0){if(retries<=0)retry.Stop();return;}retries--;automatic=true;check.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));};
  channel.SelectionChanged+=async(_,_)=>{retry.Stop();retries=0;release=null;package=null;download.IsEnabled=false;notes.Text="";status.Text=channel.SelectedIndex==1?"Main kann unfertige Änderungen enthalten. Neue Commits werden auch während des Paketbaus angezeigt.":"Stabile veröffentlichte Versionen prüfen.";await _state.WriteAsync("update-channel-v1",channel.SelectedIndex==1?"main":"stable");};
  check.Click+=async(_,_)=>{if(working)return;if(!automatic)retries=5;automatic=false;retry.Stop();working=true;channel.IsEnabled=check.IsEnabled=download.IsEnabled=false;package=null;try{
   status.Text="GitHub wird geprüft …";using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);timeout.CancelAfter(TimeSpan.FromSeconds(30));if(channel.SelectedIndex==1){
    var result=await updater.CheckMainAsync(GitHubUpdates.ReadCommit(AppContext.BaseDirectory),timeout.Token);release=result.Package;notes.Text=result.Message;
    reinstall=result.Current&&release!=null;status.Text=GitHubUpdates.Describe(result);if(reinstall)status.Text+=" · Installationspaket kann erneut geladen werden.";if(result.BuildUrl!=null)buildLink=result.BuildUrl;if(result.Waiting&&retries>0)retry.Start();else if(result.Waiting)status.Text+=" Bitte später erneut prüfen.";
   }else{release=await updater.CheckAsync(timeout.Token);notes.Text=release?.Notes;
   if(release is {BuildKnown:false}){var verifiedBuild=await _state.ReadAsync("update-release-build-"+release.Sha256);if(verifiedBuild!=null&&GitHubUpdates.Newer(verifiedBuild,null))release=release with{Build=verifiedBuild,BuildKnown=true};}
   reinstall=false;status.Text=release==null?"Noch kein veröffentlichtes Windows-Update verfügbar. Auf GitHub muss zuerst ein Release mit dem Installations-ZIP veröffentlicht werden.":!release.BuildKnown?"Verfügbar: "+release.Tag+" · enthaltener Build wird beim Download geprüft.":GitHubUpdates.Newer(release.Build,current)?"Verfügbar: "+release.Tag+" · Build "+release.Build:"Du verwendest bereits diesen oder einen neueren Build.";}download.Content=reinstall?"Erneut installieren & neu starten":"Aktualisieren & neu starten";download.IsEnabled=release!=null&&(channel.SelectedIndex==1||!release.BuildKnown||GitHubUpdates.Newer(release.Build,current));
  }catch(OperationCanceledException){if(!lifetime.IsCancellationRequested)status.Text="GitHub antwortet nicht rechtzeitig. Bitte erneut versuchen.";}catch(Exception ex){status.Text="Update-Prüfung fehlgeschlagen: "+ex.Message;}finally{working=false;channel.IsEnabled=check.IsEnabled=true;}};
  download.Click+=async(_,_)=>{
   if(working||release==null)return;
   retry.Stop();
   if(_job!=null||_syncActive||_planningView?.Busy==true||_recorder.IsRecording||_recorder.StartRecordingCommand.IsRunning||_recorder.StopRecordingCommand.IsRunning){status.Text="Bitte laufende Aufträge und Aufnahmen zuerst beenden. Danach kann das Update mit automatischem Neustart starten.";return;}
   working=true;channel.IsEnabled=check.IsEnabled=download.IsEnabled=false;progress.Value=0;
   try{if(package==null){status.Text="Paket wird geladen und geprüft …";var staging=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","updates",Guid.NewGuid().ToString("N"));package=await updater.DownloadAsync(release,staging,new Progress<int>(p=>progress.Value=p),lifetime.Token);}
    var verified=GitHubUpdates.ReadBuild(Path.Combine(package,"payload","desktop"));if(verified!=null)await _state.WriteAsync("update-release-build-"+release.Sha256,verified);
    if(channel.SelectedIndex==0&&verified!=null&&current!=null&&!GitHubUpdates.Newer(verified,current)){status.Text="Paket geprüft · Build "+verified+". Dieser Build ist bereits installiert oder älter; keine Aktualisierung erforderlich.";release=null;return;}
    var prepared=await DesktopUpdateInstaller.PrepareAsync(package,AppContext.BaseDirectory,new Progress<string>(text=>status.Text=text),lifetime.Token);
    if(_job!=null||_syncActive||_planningView?.Busy==true||_recorder.IsRecording||_recorder.StartRecordingCommand.IsRunning||_recorder.StopRecordingCommand.IsRunning)throw new IOException("Ein Auftrag oder eine Aufnahme läuft. Bitte beenden und das Update erneut starten.");
    status.Text="Update geprüft. Cratebase speichert und startet automatisch neu …";
    await DesktopUpdateInstaller.StartHelperAsync(prepared,lifetime.Token);
    DesktopUpdateInstaller.CommitShutdown(prepared);
    dialog.Close();Close();
   }catch(OperationCanceledException){}catch(Exception ex){status.Text="Aktualisierung abgebrochen: "+ex.Message;download.Content=package==null?"Download erneut versuchen":"Installation erneut versuchen";}finally{working=false;channel.IsEnabled=check.IsEnabled=true;download.IsEnabled=!lifetime.IsCancellationRequested&&release!=null;}
  };
  panel.Children.Add(new WrapPanel{Children={check,download,Button("GitHub-Releases öffnen",()=>{Process.Start(new ProcessStartInfo(GitHubUpdates.ReleasesPage){UseShellExecute=true});return Task.CompletedTask;}),Button("GitHub-Build öffnen",()=>{Process.Start(new ProcessStartInfo(buildLink){UseShellExecute=true});return Task.CompletedTask;})}});
  panel.Children.Add(new TextBlock{Text="Ein Klick lädt und prüft das Update, installiert es und startet Cratebase neu. Wiedergabe wird dabei kurz unterbrochen; Collections und Einstellungen bleiben erhalten. Die vorherige Programmversion bleibt als Sicherung erhalten. Git, Python oder .NET-SDK sind nicht nötig.",TextWrapping=Avalonia.Media.TextWrapping.Wrap});dialog.Content=panel;dialog.Closed+=(_,_)=>{retry.Stop();lifetime.Cancel();};await dialog.ShowDialog(this);
 }
}
