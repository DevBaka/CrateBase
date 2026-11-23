using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Cratebase.Analysis;
using Cratebase.Core.Models;

namespace Cratebase.App.Desktop.Views;

public sealed class SetVideoWindow : Window
{
    private readonly string _directory,_ffmpeg;
    private readonly CancellationTokenSource _lifetime=new();
    private CancellationTokenSource? _job;
    private readonly List<Button> _buttons=[];
    private readonly TextBox _video=new(){Name="SetVideoSource"},_clean=new(),_mic=new(),_remove=new(){PlaceholderText="Zusätzlich entfernen: Begriffe/URLs, je eine Zeile",AcceptsReturn=true,Height=65};
    private readonly TextBox _font=new(){Text="Arial"},_endText=new(){Text="Danke fürs Zuhören!\nMehr Sets auf meinem Kanal",AcceptsReturn=true,Height=65},_subscribeText=new(){Text="Gefällt dir das Set? Abonnieren!"};
    private readonly NumericUpDown _start=Num(),_end=Num(),_fadeIn=Num(2),_fadeOut=Num(3),_endSeconds=Num(20),_subscribeAt=Num(30),_trackX=Num(5,0,90),_trackY=Num(85,0,95),_fontSize=Num(32,12,100),_previewAt=Num(),_cleanOffset=Num(0,-3600,3600),_micOffset=Num(0,-3600,3600);
    private readonly CheckBox _showTracks=new(){Content="Aktuell laufende Tracks anzeigen",IsChecked=true},_subscribe=new(){Content="Lautlose Abo-Animation",IsChecked=true},_fadeAudio=new(){Content="Musik ebenfalls ein-/ausblenden"};
    private readonly ObservableCollection<SetVideoTrack> _tracks=[];
    private readonly ObservableCollection<SetVideoBubble> _bubbles=[];
    private readonly DataGrid _trackTable=new(){Name="SetVideoTracks",AutoGenerateColumns=false,CanUserResizeColumns=true,SelectionMode=DataGridSelectionMode.Extended},_bubbleTable=new(){Name="SetVideoBubbles",AutoGenerateColumns=false,CanUserResizeColumns=true,SelectionMode=DataGridSelectionMode.Extended};
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap};
    private readonly HistoryReviewPlayer _review;
    private readonly TabControl _tabs=new();
    private double _duration;
    public SetVideoWindow(string directory,string ffmpeg,string source="",string chapters="",IReadOnlyList<SetVideoTrack>? tracks=null,Action? pauseLibrary=null)
    {
        _directory=Path.Combine(directory,"video-editing");_ffmpeg=ffmpeg;_video.Text=source;
        foreach(var row in tracks??VideoTrackTitles.Parse(chapters))_tracks.Add(row);
        _trackTable.ItemsSource=_tracks;_bubbleTable.ItemsSource=_bubbles;
        Title="Set-Video · Schnitt, Trackanzeige & Sprechblasen";Width=1280;Height=900;MinWidth=960;MinHeight=700;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        _review=new(this,_directory,ffmpeg,pauseLibrary??(()=>{}),s=>_status.Text=s);
        var layout=new Grid{Margin=new Thickness(14),RowDefinitions=new("Auto,*,Auto,Auto"),RowSpacing=10};
        var file=new Grid{ColumnDefinitions=new("*,Auto,Auto"),ColumnSpacing=8};file.Children.Add(_video);var pick=Action("Video wählen …",()=>Pick(_video,["*.mp4","*.mkv","*.mov","*.webm"]));Grid.SetColumn(pick,1);file.Children.Add(pick);var probe=Action("Länge laden",Probe);Grid.SetColumn(probe,2);file.Children.Add(probe);layout.Children.Add(file);
        var cut=new StackPanel{Spacing=8,Margin=new Thickness(10)};
        cut.Children.Add(Info("Alle Zeiten beziehen sich auf die Originalaufnahme. Der Export schneidet den Bereich aus und verschiebt Einblendungen passend. Originaldateien bleiben unverändert."));
        cut.Children.Add(Row("Schnitt von / bis (Sekunden)",_start,_end));cut.Children.Add(Row("Bild-Fade-in / Schwarz-Fade-out (s)",_fadeIn,_fadeOut));cut.Children.Add(_fadeAudio);
        cut.Children.Add(Row("Endcard-Dauer (0 = aus)",_endSeconds));cut.Children.Add(_endText);cut.Children.Add(Info("Endcard blendet Text und Platz für weitere Sets ein. Klickbare YouTube-Endscreens ergänzt du nach dem Upload in YouTube Studio."));
        cut.Children.Add(_subscribe);cut.Children.Add(Row("Abo-Hinweis: Sekunden nach Schnittbeginn",_subscribeAt));cut.Children.Add(_subscribeText);
        cut.Children.Add(Info("Ausgabe: MP4, H.264, 1080p mit Seitenverhältnis-Erhalt und AAC-Audio. Der erste Audiostream des Videos wird verwendet, sofern keine saubere Musikspur gewählt ist."));
        cut.Children.Add(FileRow("Saubere Musikspur (optional)",_clean,["*.wav","*.flac","*.mp3","*.mp4","*.mkv","*.mov"]));cut.Children.Add(Row("Musikversatz: Audiozeit = Videozeit + Wert (s)",_cleanOffset));
        _tabs.Items.Add(new TabItem{Header="Schnitt & Einblendungen",Content=new ScrollViewer{Content=cut}});
        foreach(var table in new[]{_trackTable,_bubbleTable})table.Columns.Add(new DataGridCheckBoxColumn{Header="✓",Binding=new Binding("Include"),Width=new(45)});
        AddColumn(_trackTable,"Start (s)","Start",100);AddColumn(_trackTable,"Ende (0 = nächster Track)","End",170);AddColumn(_trackTable,"Artist","Artist",230);AddColumn(_trackTable,"Titel · editierbar","Title",400);
        var trackPanel=new Grid{RowDefinitions=new("Auto,*,Auto"),RowSpacing=8,Margin=new Thickness(8)};trackPanel.Children.Add(_showTracks);Grid.SetRow(_trackTable,1);trackPanel.Children.Add(_trackTable);
        var cleaning=new StackPanel{Spacing=6};cleaning.Children.Add(Info("Titeländerungen gelten nur für dieses Videoprojekt, nicht für deine Musikdateien. Überlappende Treffer können gleichzeitig angezeigt werden."));cleaning.Children.Add(_remove);
        var cleanButtons=new WrapPanel();cleanButtons.Children.Add(Action("Titel bereinigen",()=>{Commit();foreach(var t in _tracks){if(t.OriginalTitle.Length==0)t.OriginalTitle=t.Title;if(t.OriginalArtist.Length==0)t.OriginalArtist=t.Artist;t.Title=VideoTrackTitles.Clean(t.Title,(_remove.Text??"").Split('\n'));t.Artist=VideoTrackTitles.Clean(t.Artist,(_remove.Text??"").Split('\n'));}RefreshTables();return Task.CompletedTask;}));
        cleanButtons.Children.Add(Action("Originaltitel wiederherstellen",()=>{foreach(var t in _tracks){if(t.OriginalTitle.Length>0)t.Title=t.OriginalTitle;if(t.OriginalArtist.Length>0)t.Artist=t.OriginalArtist;}RefreshTables();return Task.CompletedTask;}));
        cleanButtons.Children.Add(Action("Track ergänzen",()=>{_tracks.Add(new(){Start=(double)(_previewAt.Value??0),Title="Tracktitel"});return Task.CompletedTask;}));cleaning.Children.Add(cleanButtons);cleaning.Children.Add(Row("Trackanzeige X/Y (%), Schriftgröße",_trackX,_trackY,_fontSize));cleaning.Children.Add(Row("Schriftfamilie",_font));Grid.SetRow(cleaning,2);trackPanel.Children.Add(cleaning);_tabs.Items.Add(new TabItem{Header="Trackanzeige & Titel",Content=trackPanel});
        foreach(var c in new[]{("Start (s)","Start",100),("Ende (s)","End",100),("Text (max. 220 Zeichen)","Text",330),("X %","X",70),("Y %","Y",70),("Stil","Style",100),("Hinweis","Evidence",250)})AddColumn(_bubbleTable,c.Item1,c.Item2,c.Item3);
        var bubblePanel=new Grid{RowDefinitions=new("Auto,*,Auto"),RowSpacing=8,Margin=new Thickness(8)};bubblePanel.Children.Add(Info("Sprechblasen neben deinem Gesicht platzieren: X 0–65 %, Y 0–72 %. Stile: Hell, Dunkel, Neon, Gedanke. Vorschläge aus dem Audiovergleich bleiben abgewählt und leer, bis du sie prüfst und ausfüllst."));Grid.SetRow(_bubbleTable,1);bubblePanel.Children.Add(_bubbleTable);
        var micTools=new StackPanel{Spacing=6};var bubbleButtons=new WrapPanel();bubbleButtons.Children.Add(Action("Sprechblase hinzufügen",()=>{var start=(double)(_previewAt.Value??0);_bubbles.Add(new(){Start=start,End=start+5});return Task.CompletedTask;}));
        bubbleButtons.Children.Add(Action("Ausgewählte entfernen",()=>{foreach(var b in _bubbleTable.SelectedItems.OfType<SetVideoBubble>().ToArray())_bubbles.Remove(b);return Task.CompletedTask;}));
        bubbleButtons.Children.Add(Action("Stelle im Original ansehen",async()=>{if(_bubbleTable.SelectedItem is SetVideoBubble b){await Probe();_review.Configure(_video.Text??"",_duration,[]);_tabs.SelectedIndex=3;await _review.PlayAtAsync(b.Start);}}));micTools.Children.Add(bubbleButtons);
        micTools.Children.Add(FileRow("Aufnahme Musik + Mikrofon",_mic,["*.mp4","*.mkv","*.mov","*.wav","*.flac","*.mp3"]));micTools.Children.Add(Row("Mikrofonspurzeit = saubere Spurzeit + Versatz (s)",_micOffset));
        micTools.Children.Add(Action("Mögliche Sprechstellen aus Spurenvergleich suchen",DetectMic));micTools.Children.Add(Info("Vergleicht synchronisierte Audiospuren einschließlich Musik-Ducking. Keine Erkennung des Mikrofons im Videobild und keine automatische Transkription. Versatz bei abweichenden Aufnahmestarts manuell einstellen."));Grid.SetRow(micTools,2);bubblePanel.Children.Add(micTools);_tabs.Items.Add(new TabItem{Header="Sprechblasen & Mikrofonstellen",Content=bubblePanel});
        var preview=new Grid{RowDefinitions=new("*,Auto")};preview.Children.Add(_review.VideoPanel);Grid.SetRow(_review.Controls,1);preview.Children.Add(_review.Controls);_tabs.Items.Add(new TabItem{Header="Videovorschau",Content=preview});Grid.SetRow(_tabs,1);layout.Children.Add(_tabs);
        var actions=new WrapPanel();actions.Children.Add(Row("Vorschau ab Originalsekunde",_previewAt));actions.Children.Add(Action("12 s Vorschau rendern",Preview));actions.Children.Add(Action("MP4 exportieren …",Export));actions.Children.Add(Action("Tracklist für Schnitt kopieren",async()=>{await Probe();if(Clipboard!=null)await Clipboard.SetTextAsync(SetVideoRenderer.Chapters(Snapshot()));_status.Text="Tracklist mit zum Schnitt verschobenen Zeitstempeln kopiert.";}));actions.Children.Add(Action("Projekt speichern …",Save));actions.Children.Add(Action("Projekt öffnen …",Load));var cancel=new Button{Content="Abbrechen",Margin=new Thickness(3)};cancel.Click+=(_,_)=>_job?.Cancel();actions.Children.Add(cancel);Grid.SetRow(actions,2);layout.Children.Add(actions);Grid.SetRow(_status,3);layout.Children.Add(_status);Content=layout;
        Closed+=(_,_)=>{_lifetime.Cancel();_job?.Cancel();_review.Dispose();};
    }
    private static NumericUpDown Num(decimal value=0,decimal min=0,decimal max=172800)=>new(){Value=value,Minimum=min,Maximum=max,Increment=.1m,Width=110,ShowButtonSpinner=false};
    private static TextBlock Info(string text)=>new(){Text=text,TextWrapping=TextWrapping.Wrap};
    private static Control Row(string label,params Control[] controls){var panel=new WrapPanel();panel.Children.Add(new TextBlock{Text=label,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(3)});foreach(var c in controls){c.Margin=new Thickness(3);panel.Children.Add(c);}return panel;}
    private static void AddColumn(DataGrid table,string title,string path,int width)=>table.Columns.Add(new DataGridTextColumn{Header=title,Binding=new Binding(path){Mode=BindingMode.TwoWay},Width=new(width)});
    private Button Action(string label,Func<Task> task)
    {
        var b=new Button{Content=label,Margin=new Thickness(3)};_buttons.Add(b);b.Click+=async(_,_)=>
        {
            if(_job!=null)return;using var job=_job=CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);foreach(var button in _buttons)button.IsEnabled=false;
            _trackTable.IsEnabled=false;_bubbleTable.IsEnabled=false;
            try{await task();}catch(OperationCanceledException){if(!_lifetime.IsCancellationRequested)_status.Text="Abgebrochen. Quelldateien und fertige Exporte bleiben erhalten.";}catch(Exception ex){if(!_lifetime.IsCancellationRequested)_status.Text=ex.Message;}
            finally{_job=null;if(!_lifetime.IsCancellationRequested){foreach(var button in _buttons)button.IsEnabled=true;_trackTable.IsEnabled=true;_bubbleTable.IsEnabled=true;}}
        };return b;
    }
    private CancellationToken Token=>_job?.Token??_lifetime.Token;
    private Control FileRow(string label,TextBox box,string[] types){var panel=new StackPanel{Spacing=3};panel.Children.Add(Info(label));panel.Children.Add(box);panel.Children.Add(Action("Datei auswählen · "+label,()=>Pick(box,types)));return panel;}
    private async Task Pick(TextBox box,string[] types){var files=await StorageProvider.OpenFilePickerAsync(new(){AllowMultiple=false,FileTypeFilter=[new("Medien"){Patterns=types}]});if(files.FirstOrDefault()?.TryGetLocalPath() is {} path)box.Text=path;}
    private async Task Probe(){_duration=await new SetVideoFrames(_ffmpeg).DurationAsync(_video.Text??"",Token);if((_end.Value??0)<=0)_end.Value=(decimal)_duration;if(_endSeconds.Value>_end.Value-_start.Value)_endSeconds.Value=0;_status.Text=$"Aufnahmelänge: {HistoryAudioReport.Timestamp(_duration)}";}
    private void Commit(){_trackTable.CommitEdit();_bubbleTable.CommitEdit();}
    private void RefreshTables(){_trackTable.ItemsSource=null;_trackTable.ItemsSource=_tracks;_bubbleTable.ItemsSource=null;_bubbleTable.ItemsSource=_bubbles;}
    private SetVideoProject Snapshot()
    {
        Commit();double D(NumericUpDown n)=>(double)(n.Value??0);
        var p=new SetVideoProject{Video=_video.Text??"",CleanAudio=_clean.Text??"",CleanAudioOffset=D(_cleanOffset),MicrophoneReference=_mic.Text??"",MicrophoneOffset=D(_micOffset),TrimStart=D(_start),TrimEnd=D(_end),FadeIn=D(_fadeIn),FadeOut=D(_fadeOut),FadeAudio=_fadeAudio.IsChecked==true,ShowTracks=_showTracks.IsChecked==true,TrackX=D(_trackX),TrackY=D(_trackY),FontSize=(int)D(_fontSize),Font=_font.Text??"Arial",EndCardSeconds=D(_endSeconds),EndCardText=_endText.Text??"",Subscribe=_subscribe.IsChecked==true,SubscribeAt=D(_subscribeAt),SubscribeText=_subscribeText.Text??"",Tracks=_tracks.ToList(),Bubbles=_bubbles.ToList()};
        return JsonSerializer.Deserialize<SetVideoProject>(JsonSerializer.Serialize(p))!;
    }
    private async Task Preview()
    {
        await Probe();var project=Snapshot();Directory.CreateDirectory(_directory);var output=Path.Combine(_directory,"preview-"+Guid.NewGuid().ToString("N")+".mp4");_review.Stop();
        await new SetVideoRenderer(_ffmpeg,Path.Combine(_directory,"jobs")).RenderAsync(project,output,new Progress<string>(s=>_status.Text=s),Token,(double)(_previewAt.Value??0));
        _review.Configure(output,await new SetVideoFrames(_ffmpeg).DurationAsync(output,Token),[]);_tabs.SelectedIndex=3;await _review.PlayAtAsync(0);_status.Text="Gerenderte Vorschau · alle sichtbaren Einblendungen sind im Video enthalten.";
    }
    private async Task Export()
    {
        await Probe();var project=Snapshot();var file=await StorageProvider.SaveFilePickerAsync(new(){Title="Bearbeitetes Set-Video speichern",SuggestedFileName=Path.GetFileNameWithoutExtension(project.Video)+"-YouTube.mp4",DefaultExtension="mp4",FileTypeChoices=[new("MP4"){Patterns=["*.mp4"]}]});if(file?.TryGetLocalPath() is not {} output)return;
        _review.Stop();await new SetVideoRenderer(_ffmpeg,Path.Combine(_directory,"jobs")).RenderAsync(project,output,new Progress<string>(s=>_status.Text=s),Token);_status.Text="MP4 exportiert: "+output;
    }
    private async Task DetectMic()
    {
        var clean=string.IsNullOrWhiteSpace(_clean.Text)?_video.Text:_clean.Text;if(string.IsNullOrWhiteSpace(clean)||string.IsNullOrWhiteSpace(_mic.Text))throw new ArgumentException("Saubere Musikaufnahme und Aufnahme mit Mikrofon wählen.");
        var shift=string.IsNullOrWhiteSpace(_clean.Text)?0:(double)(_cleanOffset.Value??0);
        var mic=_mic.Text!;var offset=(double)(_micOffset.Value??0);var token=Token;var progress=new Progress<string>(s=>_status.Text=s);
        var result=await Task.Run(()=>new MicrophoneMomentAnalyzer(_ffmpeg).AnalyzeAsync(clean,mic,offset,progress,token),token);
        foreach(var moment in result.Moments){moment.Start=Math.Max(0,moment.Start-shift);moment.End-=shift;if(moment.End>moment.Start&&!_bubbles.Any(b=>Math.Abs(b.Start-moment.Start)<1&&b.Evidence.StartsWith("Audio-Differenz",StringComparison.Ordinal)))_bubbles.Add(moment);}
        _status.Text=$"{result.Moments.Count} Vorschläge · {result.Warning}";
    }
    private async Task Save()
    {
        Commit();var project=Snapshot();var file=await StorageProvider.SaveFilePickerAsync(new(){SuggestedFileName="Set-Video.cbvideo.json",DefaultExtension="json",FileTypeChoices=[new("Videoprojekt"){Patterns=["*.json"]}]});
        if(file?.TryGetLocalPath() is not {} path)return;
        if(!Path.GetExtension(path).Equals(".json",StringComparison.OrdinalIgnoreCase)||new[]{project.Video,project.CleanAudio,_mic.Text}.Any(s=>!string.IsNullOrWhiteSpace(s)&&Path.GetFullPath(s).Equals(Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase)))throw new ArgumentException("Projekt als separate JSON-Datei speichern.");
        var temp=path+"."+Guid.NewGuid().ToString("N")+".partial.json";
        try{await File.WriteAllTextAsync(temp,JsonSerializer.Serialize(project,new JsonSerializerOptions{WriteIndented=true}),Token);Token.ThrowIfCancellationRequested();File.Move(temp,path,true);_status.Text="Videoprojekt gespeichert.";}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    private async Task Load()
    {
        var files=await StorageProvider.OpenFilePickerAsync(new(){AllowMultiple=false,FileTypeFilter=[new("Videoprojekt"){Patterns=["*.json"]}]});if(files.FirstOrDefault()?.TryGetLocalPath() is not {} path)return;if(new FileInfo(path).Length>4_000_000)throw new IOException("Projektdatei ist zu groß.");
        var p=JsonSerializer.Deserialize<SetVideoProject>(await File.ReadAllTextAsync(path,Token))??throw new IOException("Ungültiges Projekt.");
        if(p.Tracks==null||p.Bubbles==null||p.Tracks.Count+p.Bubbles.Count>10000)throw new IOException("Ungültige Projektzeilen.");
        _video.Text=p.Video;_clean.Text=p.CleanAudio;_mic.Text=p.MicrophoneReference;_micOffset.Value=(decimal)p.MicrophoneOffset;_cleanOffset.Value=(decimal)p.CleanAudioOffset;_start.Value=(decimal)p.TrimStart;_end.Value=(decimal)p.TrimEnd;_fadeIn.Value=(decimal)p.FadeIn;_fadeOut.Value=(decimal)p.FadeOut;_fadeAudio.IsChecked=p.FadeAudio;_showTracks.IsChecked=p.ShowTracks;_trackX.Value=(decimal)p.TrackX;_trackY.Value=(decimal)p.TrackY;_fontSize.Value=p.FontSize;_font.Text=p.Font;_endSeconds.Value=(decimal)p.EndCardSeconds;_endText.Text=p.EndCardText;_subscribe.IsChecked=p.Subscribe;_subscribeAt.Value=(decimal)p.SubscribeAt;_subscribeText.Text=p.SubscribeText;
        _tracks.Clear();foreach(var t in p.Tracks)_tracks.Add(t);_bubbles.Clear();foreach(var b in p.Bubbles)_bubbles.Add(b);_status.Text="Projekt geöffnet. Keine Mediendatei verändert.";
    }
}
