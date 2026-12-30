using Avalonia;
using Avalonia.Controls;
using Cratebase.Core.Models;
namespace Cratebase.App.Desktop.Views;
public sealed partial class WorkspaceWindow {
 private Flyout? _playerTagMenu;
 private void ShowPlayerTagMenu(Control target,string field){
  var trackId=CurrentTaggingTrack?.Id;var remote=RemoteTagPane;
  var variants=field=="love"?new[]{("happylove","Happy"),("sadlove","Sad")}:new[]{("remixrap","Rap"),("remixmetal","Metal"),("remixpop","Pop"),("remixschlager","Schlager / Ballermann"),("remixothers","Others")};
  var panel=new StackPanel{Spacing=4};var flyout=new Flyout{Content=panel};_playerTagMenu?.Hide();_playerTagMenu=flyout;
  foreach(var option in new[]{("","Ohne Untertyp")}.Concat(variants).Append(("remove","Markierung entfernen"))){
   var button=new Button{Content=option.Item2,HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch};
   button.Click+=async(_,_)=>{flyout.Hide();await Safe(async()=>{if(CurrentTaggingTrack is not {} track||track.Id!=trackId){Status("Track gewechselt · Tag-Auswahl bitte erneut öffnen.");return;}if(remote!=null){if(!ReferenceEquals(RemoteTagPane,remote)){Status("Remote-Song gewechselt.");return;}await remote.SetRemoteFlagAsync(field,option.Item1!="remove");foreach(var variant in variants)await remote.SetRemoteFlagAsync(variant.Item1,variant.Item1==option.Item1);await ReloadBrowsers();RefreshPlayerFlags();return;}await SetFlag([track.Id],field,option.Item1!="remove");foreach(var variant in variants)await SetFlag([track.Id],variant.Item1,variant.Item1==option.Item1);ScheduleCommunityRefresh();});};panel.Children.Add(button);
  }flyout.ShowAt(target);
 }
 private async Task RenamePlayerCustomTag(string key){
  if(_server?.Collaboration is not {} store)return;var state=await store.ReadAsync();
  var box=new TextBox{Text=state.CustomTagNames.GetValueOrDefault(key)??"Eigener Tag "+key[^1],MaxLength=32,MinWidth=250};
  var save=new Button{Content="Speichern"};var dialog=new Window{Title="Eigenen Tag benennen",SizeToContent=SizeToContent.WidthAndHeight,WindowStartupLocation=WindowStartupLocation.CenterOwner};
  save.Click+=async(_,_)=>await Safe(async()=>{await store.SetCustomTagNameAsync(key,box.Text??"");dialog.Close();await RefreshCommunityTargetsAsync();});dialog.Content=new StackPanel{Margin=new Thickness(16),Spacing=10,Children={new TextBlock{Text="Neuer Name (Markierungen bleiben erhalten):"},box,save}};await dialog.ShowDialog(this);
 }
}
