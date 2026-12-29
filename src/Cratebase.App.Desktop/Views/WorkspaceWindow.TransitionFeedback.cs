using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Cratebase.Server;
namespace Cratebase.App.Desktop.Views;
public sealed partial class WorkspaceWindow
{
    private Window? _transitionFeedbackDialog;
    private async Task ReportTransitionAsync(){
        if(_transitionFeedbackDialog is {} existing){existing.Activate();return;}
        if(_server?.Collaboration is not {} collaboration)throw new InvalidOperationException("Kein lokaler Hörraum aktiv.");
        var root=collaboration.DesktopRoomRoot??(await DesktopAutomixPreference.ReadAsync(_state)).Root;
        var captured=await collaboration.CaptureTransitionFeedbackAsync(root??throw new InvalidOperationException("Kein Hörraum ausgewählt."));
        if(captured==null)throw new InvalidOperationException("Noch kein tatsächlich gestarteter oder abgeschlossener Übergang erfasst. Ein bloßer Vorschlag wird nicht als gehörter Fehler gemeldet.");
        var clientTrack=_player.CurrentTrack?.Id;var clientPosition=_player.VisualPositionMs;
        var store=new TransitionFeedbackStore(TransitionFeedbackStore.DefaultDirectory);
        var previous=(await store.ReadAsync()).LastOrDefault(r=>r.Transition.RoomRoot==captured.RoomRoot&&r.Transition.OccurrenceId==captured.OccurrenceId);
        var dialog=_transitionFeedbackDialog=new Window{Title="Übergang bewerten",Width=510,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var panel=new StackPanel{Margin=new Thickness(16),Spacing=9};dialog.Content=panel;
        panel.Children.Add(new TextBlock{Text=captured.ArtistA+" · "+captured.TitleA+"\n→ "+captured.ArtistB+" · "+captured.TitleB,TextWrapping=TextWrapping.Wrap,FontWeight=FontWeight.Bold});
        panel.Children.Add(new TextBlock{Text=captured.Completed?"Letzter abgeschlossener Wechsel":"Bereits gestarteter Übergang",FontSize=11});
        var categories=new[]{"Offbeat / doppelte Kicks","Falsches Phrasing / Vocals","Bass- oder Energieloch","Kein Übergang / Pause","Anderer Fehler","Nachtest gut"};
        var category=new ComboBox{Name="TransitionFeedbackCategory",ItemsSource=categories,SelectedIndex=Math.Max(0,Array.IndexOf(categories,previous?.Category)),HorizontalAlignment=HorizontalAlignment.Stretch};panel.Children.Add(category);
        var note=new TextBox{Name="TransitionFeedbackNote",PlaceholderText="Optional: Was war wann zu hören?",AcceptsReturn=true,MaxLength=2000,MinHeight=65,Text=previous?.Note??""};panel.Children.Add(note);
        var clips=new CheckBox{Name="TransitionFeedbackClips",Content="Kurze lokale Hörproben sichern (max. 500 MB insgesamt)",IsChecked=await _state.ReadAsync("transition-feedback-clips-v1")=="true"};panel.Children.Add(clips);
        panel.Children.Add(new TextBlock{Text="Trackpaar, Mixmarker, Sync-/Renderwerte und Wiedergabekontext werden lokal gespeichert. Die beanstandete Mix-Version wird nicht erneut automatisch freigegeben. Keine automatische KI-Nachschulung und kein Upload.",TextWrapping=TextWrapping.Wrap,FontSize=11});
        var result=new TextBlock{TextWrapping=TextWrapping.Wrap};panel.Children.Add(result);
        var save=new Button{Name="SaveTransitionFeedback",Content=category.SelectedIndex==5?"Guten Nachtest speichern":"Fehler speichern",HorizontalAlignment=HorizontalAlignment.Stretch};panel.Children.Add(save);
        category.SelectionChanged+=(_,_)=>save.Content=category.SelectedIndex==5?"Guten Nachtest speichern":"Fehler speichern";
        save.Click+=async(_,_)=>{
            save.IsEnabled=false;category.IsEnabled=false;clips.IsEnabled=false;var wantsClips=clips.IsChecked==true;
            try{
                var report=new TransitionFeedback(previous?.Id??Guid.NewGuid(),DateTime.UtcNow,captured,category.SelectedIndex==5,categories[category.SelectedIndex],note.Text??"",captured.Plan?.FeedbackSignature??"",previous?.Clips??[],clientTrack,clientPosition);
                await store.SaveAsync(report);await _state.WriteAsync("transition-feedback-clips-v1",wantsClips?"true":"false");
                result.Text="Bericht gespeichert.";previous=report;
                if(captured.Plan is {ContinuityFallback:false,BeatSyncVerified:true,RequiresReview:false,BpmA:>=40 and <=300,BpmB:>=40 and <=300} learned){
                    try{var a=await _tracks.GetByIdAsync(captured.TrackA);var b=await _tracks.GetByIdAsync(captured.TrackB);await new Cratebase.Analysis.DjLearningStore(Path.GetDirectoryName(TransitionFeedbackStore.DefaultDirectory)!).SaveAsync(new(report.Id,report.ReportedUtc,"cratebase-feedback",a?.GenreRaw??"",b?.GenreRaw??"",learned.BpmA,learned.BpmB,learned.Markers.StartMs,learned.Markers.IncomingMs,learned.Markers.TradeMs,learned.Markers.EndMs,report.Good));}
                    catch(Exception ex){result.Text="Bericht gespeichert; Stilpräferenz nicht gespeichert: "+ex.Message;}
                }
                if(wantsClips&&report.Clips.Length==0){result.Text="Bericht gespeichert · sichere Hörproben …";try{var paths=await store.SaveClipsAsync(report,_serverSettings.FfmpegPath);report=report with{Clips=paths};await store.SaveAsync(report);previous=report;result.Text=paths.Length>0?$"Bericht und {paths.Length} Hörproben lokal gespeichert.":"Bericht gespeichert; keine Hörprobe verfügbar (kein Mixaudio, Datei entfernt oder Speicherlimit).";}catch(Exception ex){result.Text="Bericht gespeichert; Hörprobe nicht verfügbar: "+ex.Message;}}
                Status("Übergangsbewertung lokal gespeichert · Set-Planer → Übergangs-Nachtests");
            }catch(Exception ex){result.Text=ex.Message;}finally{save.IsEnabled=true;category.IsEnabled=true;clips.IsEnabled=true;}
        };
        dialog.Closed+=(_,_)=>_transitionFeedbackDialog=null;dialog.Show(this);
    }
}
