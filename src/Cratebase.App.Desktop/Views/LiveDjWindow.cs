using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Cratebase.App.Desktop.Controls;
using Cratebase.App.Desktop.ViewModels;
using Cratebase.Audio;
using Cratebase.Core.Models;
using Cratebase.Server;
using Cratebase.Core.Abstractions;
using Cratebase.Analysis;

namespace Cratebase.App.Desktop.Views;

/// <summary>Non-modal studio: the existing library stays available for source selection and tagging.</summary>
public sealed partial class LiveDjWindow:Window
{
    private readonly LibraryServer server;private readonly WorkspacePlayer player;
    private readonly IWorkspaceStateStore? workspaceState;
    private readonly CheckBox enabled=new(){Content="Automix bei Library-Doppelklick",IsEnabled=false};
    private bool preferenceLoaded;
    private readonly Func<(long? Track,TrackQuery Query)> selection;
    private readonly Func<long,CancellationToken,Task<WaveformData?>>? stripes;
    private readonly DispatcherTimer visualTimer=new(){Interval=TimeSpan.FromMilliseconds(33)};
    private double visualPosition;private long visualAt;private bool visualPlaying;
    private readonly ILibraryQuery? library;private readonly LocalPlaylistAi ai;private readonly CancellationTokenSource lifetime=new();private long[] aiPicks=[];private TrackQuery? aiSource;
    private readonly LibVlcAudioPlayer preview=new(),jingle=new();
    private readonly ComboBox rooms=new(){MinWidth=200},styles=new(){ItemsSource=new[]{"Genre / Phrasen","Kurzer Basswechsel","Sanfter Basswechsel"},SelectedIndex=0},devices=new(){MinWidth=260};
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap},now=new(){TextWrapping=TextWrapping.Wrap},warnings=new(){TextWrapping=TextWrapping.Wrap};
    private readonly WaveformView waveA=new(){Height=135,EnableZoom=true,AllowTimelinePadding=true},waveB=new(){Height=115,EnableZoom=true,AllowTimelinePadding=true},overviewA=new(){Height=36},overviewB=new(){Height=36};
    private bool syncingView;
    private readonly CheckBox talk=new(){Content="ON AIR · Musik absenken (nur dieser PC)"};
    private readonly ComboBox energy=new(){ItemsSource=new[]{"Ausgewogen","Steigend","Aufbauen / abbauen","Abwechslungsreich"},SelectedIndex=0};
    private readonly NumericUpDown minutes=new(){Minimum=10,Maximum=720,Value=60,Width=140};private readonly CheckBox review=new(){Content="Unsichere Übergänge freigeben"};
    private readonly CheckBox autonomous=new(){Content="Vollautomatisch · ohne Pflichtfreigaben",IsChecked=true};
    private readonly CheckBox automaticAi=new(){Content="Lokale KI-Vorauswahl"};private readonly TextBox brief=new(){PlaceholderText="Musikwunsch, z. B. düsterer hypnotischer Techno, langsam härter werden",MinWidth=420,MaxLength=1000};
    private readonly ComboBox overlap=new(){ItemsSource=new[]{"Überlappung: Audioanalyse","32 Beats / 8 Takte","64 Beats / 16 Takte","128 Beats / 32 Takte"},SelectedIndex=0};
    private readonly CheckBox stemAnalysis=new(){Content="Stem-Vocalcheck · bis 60 s Vorlauf"};
    private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
    private LiveTransition? data;private RoomMixMarkers? draft;private bool busy,dirty,closed,jingleActive;private long? loadedRoot;
    private double previewStop;
    private sealed record Output(string Id,string Name){public override string ToString()=>Name;}
    private readonly List<string> jingles=[];
    private string Style=>styles.SelectedIndex==2?"smooth":styles.SelectedIndex==1?"short":"genre";
    public LiveDjWindow(LibraryServer server,WorkspacePlayer player,Func<(long? Track,TrackQuery Query)> selection,ILibraryQuery? library=null,Func<long,CancellationToken,Task<WaveformData?>>? stripes=null,IWorkspaceStateStore? workspaceState=null)
    {
        this.server=server;this.player=player;this.selection=selection;this.stripes=stripes;
        this.workspaceState=workspaceState;
        this.library=library;ai=new(System.IO.Path.Combine(Environment.GetEnvironmentVariable("CRATEBASE_DATA_DIR")??System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase"),"ai"));
        Title="Cratebase · Live DJ & Radio Studio";Width=1100;Height=850;MinWidth=850;MinHeight=650;Background=Brush.Parse("#10151C");
        var content=new StackPanel{Margin=new Thickness(16),Spacing=9};
        content.Children.Add(new TextBlock{Text="LIVE DJ / RADIO",FontSize=24,Foreground=Brush.Parse("#33E78C")});
        content.Children.Add(new TextBlock{Text="Quelle, Suche und Filter im Library-Fenster auswählen. Das Studio bleibt daneben geöffnet. Vorhören auf einen separaten Kopfhörerausgang routen.",TextWrapping=TextWrapping.Wrap});
        content.Children.Add(Row(rooms,styles,Button("Gewählte Library-Quelle starten",Start),Button("Pause / Weiter",()=>Command("toggle")),Button("Nächster",()=>Command("next"))));
        content.Children.Add(enabled);content.Children.Add(BuildLearningPanel());
        Closed+=async(_,_)=>await StopLearning();
        enabled.IsCheckedChanged+=async(_,_)=>await Run(SavePreference);
        styles.SelectionChanged+=async(_,_)=>await Run(SavePreference);
        rooms.SelectionChanged+=async(_,_)=>await Run(SavePreference);
        autonomous.IsCheckedChanged+=(_,_)=>{if(autonomous.IsChecked==true)review.IsChecked=false;};review.IsCheckedChanged+=(_,_)=>{if(review.IsChecked==true)autonomous.IsChecked=false;};
        content.Children.Add(Row(energy,new TextBlock{Text="Zyklus (Min.)",VerticalAlignment=VerticalAlignment.Center},minutes,overlap,autonomous,review,automaticAi,stemAnalysis,Button("DJ-Regeln anwenden",async()=>{await server.ReadListeningRoomAsync(Root,new("dj-settings",0,Guid.NewGuid(),DjSettings:new((SetEnergyFlow)energy.SelectedIndex,(int)(minutes.Value??60),review.IsChecked==true,automaticAi.IsChecked==true,brief.Text??"",stemAnalysis.IsChecked==true,overlap.SelectedIndex switch{1=>8,2=>16,3=>32,_=>0},autonomous.IsChecked==true)));status.Text="Energiezyklus und Freigaberegel gespeichert.";}),Button("Übergang freigeben",async()=>{if(data?.Plan is {} p)await server.ReadListeningRoomAsync(Root,new("approve-mix",0,Guid.NewGuid(),ExpectedMixKey:p.Key));})));
        var picks=new TextBlock{TextWrapping=TextWrapping.Wrap};
        content.Children.Add(Row(brief,Button("Lokale KI · nächste Tracks vorschlagen",async()=>{
            if(library==null)throw new InvalidOperationException("Library nicht verfügbar.");if(!ai.Installed)throw new InvalidOperationException("Lokale KI zuerst im Set-Planer unter KI & Referenzen einrichten.");
            aiSource=null;aiPicks=[];var source=selection().Query;var current=await server.ReadListeningRoomAsync(Root);var filters=(source.Filters??[]).ToList();
            if(current.Track?.Bpm is >40){filters.Add(new("bpm",MetadataOperator.GreaterOrEqual,(current.Track.Bpm.Value/1.06).ToString(System.Globalization.CultureInfo.InvariantCulture)));filters.Add(new("bpm",MetadataOperator.LessOrEqual,(current.Track.Bpm.Value/.94).ToString(System.Globalization.CultureInfo.InvariantCulture)));}
            var candidates=await library.QueryAsync(source with{Filters=filters,Offset=0,Limit=100},lifetime.Token);var pool=new List<Track>();foreach(var t in candidates.Where(t=>!t.Trash&&t.MissingSinceUtc==null&&t.DurationMs>20000&&t.Id!=current.Track?.Id))if(!pool.Any(p=>PlaybackIdentity.Same(p,t)))pool.Add(t);
            if(pool.Count==0)throw new InvalidOperationException("Keine passenden Kandidaten in Quelle und BPM-Bereich. Quelle/Filter anpassen.");
            var result=await ai.SuggestAsync(pool,(brief.Text??"")+". Suggest up to 10 upcoming club tracks. Energy flow: "+(SetEnergyFlow)energy.SelectedIndex,[],lifetime.Token,new Progress<string>(s=>{if(!closed)picks.Text=s;}));
            aiPicks=result.Ids.Take(10).ToArray();aiSource=source;picks.Text=result.Explanation+"\n"+string.Join("\n",aiPicks.Select((id,i)=>$"{i+1}. {pool.First(t=>t.Id==id).DisplayArtist} – {pool.First(t=>t.Id==id).DisplayTitle}"));ai.Stop();
        }),Button("KI-Vorschläge einreihen",async()=>{if(aiSource==null||aiPicks.Length==0)throw new InvalidOperationException("Zuerst Vorschläge erstellen.");await server.QueueLiveTracksAsync(Root,aiPicks,aiSource,lifetime.Token);aiPicks=[];picks.Text="Vorschläge eingereiht. Audioanalyse plant die Übergänge separat.";}),Button("KI stoppen",()=>{ai.Stop();return Task.CompletedTask;})));
        content.Children.Add(picks);
        content.Children.Add(now);content.Children.Add(status);content.Children.Add(warnings);
        content.Children.Add(Row(Button("Audioanalyse einrichten / prüfen",async()=>
        {
            var directory=Environment.GetEnvironmentVariable("CRATEBASE_DATA_DIR")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase");
            await new ManagedRhythmRuntime(directory,new ServerSettings().FfmpegPath).InstallAsync(new Progress<string>(message=>{if(!closed)status.Text=message;}),lifetime.Token);
            if(!closed)status.Text="Offline-Tempo-Laufzeit wird geprüft …";
            await new ManagedRubberBandRuntime(directory).EnsureAsync(lifetime.Token);
            if(!closed)status.Text="Beat-/Downbeat- und Offline-Tempo-Analyse bereit.";
        })));
        content.Children.Add(Row(Button("OBS · Now-Playing-Link kopieren",async()=>{var link=await server.CreateObsOverlayAsync(Root,lifetime.Token);var clipboard=TopLevel.GetTopLevel(this)?.Clipboard??throw new InvalidOperationException("Zwischenablage nicht verfügbar.");await clipboard.SetTextAsync(link);status.Text="OBS-Browserquelle: Link kopiert. Nur Now Playing, kein Audio/Collection-Zugriff. Link geheim halten.";}),Button("OBS-Link widerrufen",async()=>{await server.RevokeObsOverlayAsync(Root,lifetime.Token);status.Text="OBS-Freigabe widerrufen.";})));
        content.Children.Add(Row(Button("Zoom +",()=>Zoom(.5)),Button("Zoom −",()=>Zoom(2)),Button("Übergang einpassen",()=>{Draw(true);return Task.CompletedTask;}),Button("Marker übernehmen",Save),Button("Vorschlag neu laden",async()=>{dirty=false;await Refresh();})));
        content.Children.Add(new TextBlock{Text="A · Start / Basswechsel / Fade-out · Marker ziehen; Mausrad zoomt, Gesamtübersicht verschiebt den Ausschnitt"});content.Children.Add(overviewA);content.Children.Add(waveA);
        content.Children.Add(Row(Button("Beat 1 A −1 Beat",()=>ShiftGrid(true,-1)),Button("Beat 1 A +1 Beat",()=>ShiftGrid(true,1))));
        content.Children.Add(new TextBlock{Text="B · Einstieg · gleicher Takt auf gleichem Takt; Shift beim Ziehen = frei"});content.Children.Add(overviewB);content.Children.Add(waveB);
        content.Children.Add(Row(Button("Beat 1 B −1 Beat",()=>ShiftGrid(false,-1)),Button("Beat 1 B +1 Beat",()=>ShiftGrid(false,1)),Button("Timing B −10 ms",()=>Nudge(-10)),Button("Timing B +10 ms",()=>Nudge(10))));
        content.Children.Add(Row(new TextBlock{Text="Kopfhörer / PFL",VerticalAlignment=VerticalAlignment.Center},devices,Button("Ausgänge laden",LoadDevices),Button("Übergang vorhören",Audition),Button("Vorhören stoppen",()=>{preview.Stop();return Task.CompletedTask;})));
        content.Children.Add(new TextBlock{Text="Studio-Ausgang: Jingles und Absenkung wirken auf diesem PC (z. B. für OBS). Mikrofon im Audiointerface/OBS zuführen. Sie werden noch nicht in den gemeinsamen Web-Stream gemischt.",TextWrapping=TextWrapping.Wrap});
        talk.IsCheckedChanged+=(_,_)=>ApplyDuck();content.Children.Add(talk);
        var pads=new WrapPanel();content.Children.Add(Row(Button("Jingles laden …",async()=>{
            var files=await StorageProvider.OpenFilePickerAsync(new(){Title="Eigene Jingles",AllowMultiple=true,FileTypeFilter=[new("Audio"){Patterns=["*.wav","*.mp3","*.flac","*.ogg"]}]});
            foreach(var file in files){var path=file.Path.LocalPath;if(!jingles.Contains(path)){jingles.Add(path);pads.Children.Add(Button(System.IO.Path.GetFileNameWithoutExtension(path),()=>PlayJingle(path)));}}
        }),Button("Jingle stoppen",()=>{jingle.Stop();jingleActive=false;ApplyDuck();return Task.CompletedTask;})));content.Children.Add(pads);
        Content=new ScrollViewer{Content=content};
        foreach(var (wave,overview,a) in new[]{(waveA,overviewA,true),(waveB,overviewB,false)})
        {
            wave.MarkerDragged+=(key,value)=>Move(key,value,a);wave.MarkerDragCompleted+=(key,value)=>Move(key,value,a);
            overview.SeekCommand=new CommunityToolkit.Mvvm.Input.RelayCommand<double>(value=>wave.SetViewport(value-wave.ViewLength/2,wave.ViewLength));
            wave.ViewChanged+=()=>{overview.Highlight(Math.Max(0,wave.ViewStart),Math.Max(0,Math.Min(1,wave.ViewStart+wave.ViewLength)-Math.Max(0,wave.ViewStart)));SyncViews(a);};
        }
        preview.PositionChanged+=(_,_)=>{if(preview.Position.TotalMilliseconds>=previewStop)Dispatcher.UIThread.Post(()=>{if(!closed)preview.Stop();});};
        jingle.PlaybackEnded+=(_,_)=>Dispatcher.UIThread.Post(()=>{if(!closed){jingleActive=false;ApplyDuck();}});
        timer.Tick+=async(_,_)=>await Run(Refresh);
        visualTimer.Tick+=(_,_)=>{if(data?.Plan is {} plan){var pos=visualPosition+(visualPlaying?Environment.TickCount64-visualAt:0);waveA.Progress=overviewA.Progress=Math.Clamp(pos/Math.Max(1,data.DurationA),0,1);waveB.Progress=overviewB.Progress=Math.Clamp((plan.Markers.IncomingMs+(plan.TimingAnchors is {} anchors?ElasticKickAlignment.Interpolate(anchors,pos-plan.Markers.StartMs):(pos-plan.Markers.StartMs)*plan.Tempo))/Math.Max(1,data.DurationB),0,1);}};visualTimer.Start();
        Opened+=async(_,_)=>await Run(async()=>{await server.Collaboration!.EnsureTaggedCollectionAsync(create:true);var pref=workspaceState==null?new DesktopAutomixPreference():await DesktopAutomixPreference.ReadAsync(workspaceState);rooms.ItemsSource=await server.Collaboration.ListeningRoomsAsync();rooms.SelectedItem=rooms.ItemsSource.Cast<ListeningRoomChoice>().FirstOrDefault(r=>r.RootId==(pref.Root??server.Collaboration.DesktopRoomRoot))??rooms.ItemsSource.Cast<ListeningRoomChoice>().FirstOrDefault();styles.SelectedIndex=pref.Style=="smooth"?2:pref.Style=="short"?1:0;enabled.IsChecked=pref.Enabled;preferenceLoaded=true;enabled.IsEnabled=workspaceState!=null;await LoadDevices();timer.Start();await Refresh();});
        Closed+=(_,_)=>{closed=true;lifetime.Cancel();ai.Dispose();timer.Stop();visualTimer.Stop();preview.Stop();jingle.Stop();preview.Dispose();jingle.Dispose();player.SetStudioGain(1);};
    }
    private static WrapPanel Row(params Control[] controls){var row=new WrapPanel{Orientation=Orientation.Horizontal};foreach(var c in controls){c.Margin=new Thickness(0,0,7,5);row.Children.Add(c);}return row;}
    private Button Button(string text,Func<Task> action){var b=new Button{Content=text,Padding=new Thickness(8,5)};b.Click+=async(_,_)=>await Run(action);return b;}
    private async Task Run(Func<Task> action){try{await action();}catch(Exception ex){if(!closed)status.Text=ex.Message;}}
    private long Root=>rooms.SelectedItem is ListeningRoomChoice r?r.RootId:throw new InvalidOperationException("Zuerst einen Hörraum in Collections & Collab einrichten.");
    private async Task SavePreference(){if(!preferenceLoaded||workspaceState==null)return;var pref=await DesktopAutomixPreference.ReadAsync(workspaceState);await (pref with{Enabled=enabled.IsChecked==true,Root=rooms.SelectedItem is ListeningRoomChoice r?r.RootId:null,Style=Style}).SaveAsync(workspaceState);}
    private async Task Start(){var s=selection();if(s.Track is not {} id)throw new InvalidOperationException("Track in der gewünschten gefilterten Library-Quelle auswählen.");var root=Root;var style=Style;await Task.Run(()=>server.StartLiveSourceAsync(root,id,s.Query,style,lifetime.Token),lifetime.Token);preferenceLoaded=false;enabled.IsChecked=true;preferenceLoaded=true;if(workspaceState!=null)await new DesktopAutomixPreference(true,root,style,"dj").SaveAsync(workspaceState);dirty=false;await Refresh();}
    private async Task Command(string action){var root=Root;await Task.Run(()=>server.ReadListeningRoomAsync(root,new(action,0,Guid.NewGuid()),lifetime.Token),lifetime.Token);await Refresh();}
    private async Task Refresh()
    {
        if(busy||closed||rooms.SelectedItem==null)return;busy=true;try
        {
            var root=Root;var update=await Task.Run(async()=>{var state=await server.ReadListeningRoomAsync(root,ct:lifetime.Token);return(state,await server.ReadLiveTransitionAsync(root,lifetime.Token));},lifetime.Token);var room=update.state;var result=update.Item2;if(closed)return;
            visualPosition=room.PositionMs;visualAt=Environment.TickCount64;visualPlaying=room.Playing;
            now.Text=room.Track==null?"Kein laufender Track":$"PROGRAMM · {room.Track.Artist} – {room.Track.Title} · {TimeSpan.FromMilliseconds(room.PositionMs):mm\\:ss}";
            status.Text=result.AwaitingApproval?result.Status:room.MixStatus??result.Status;
            if(dirty&&(loadedRoot!=root||data?.Plan?.TrackId!=room.Track?.Id||result.Plan!=null&&data?.Plan?.NextTrackId!=result.Plan.NextTrackId))dirty=false;
            if(data?.Plan?.Key!=result.Plan?.Key||loadedRoot!=root){if(dirty){status.Text+=" · Vorschlag geändert; ungespeicherte Marker erst verwerfen oder übernehmen.";return;}if(loadedRoot!=root&&result.Settings is {} settings){autonomous.IsChecked=settings.Autonomous;energy.SelectedIndex=(int)settings.EnergyFlow;minutes.Value=settings.CycleMinutes;review.IsChecked=settings.ReviewWarnings;automaticAi.IsChecked=settings.UseLocalAi;brief.Text=settings.Brief;stemAnalysis.IsChecked=settings.StemAnalysis;overlap.SelectedIndex=settings.OverlapBars switch{8=>1,16=>2,32=>3,_=>0};}data=result;loadedRoot=root;draft=result.Plan?.Markers;Draw(true);}
            if(result.Plan is {} plan){warnings.Text=$"{plan.OverlapBars} Takte Überlappung · {(plan.Markers.EndMs-plan.Markers.StartMs)/1000:0.#} Sekunden · Struktur-Schätzung {plan.Confidence:P0} · Beat-Sync {(plan.BeatSyncVerified?"lokal geprüft":"nicht bestätigt")}\n"+string.Join("\n",plan.Warnings??[]);waveA.Progress=room.PositionMs/Math.Max(1,result.DurationA);}
        }finally{busy=false;}
    }
    private void Draw(bool reset=false)
    {
        if(data?.Plan==null||draft==null){foreach(var wave in new[]{waveA,waveB,overviewA,overviewB}){wave.Waveform=null;wave.Markers=[];wave.Regions=[];wave.Progress=0;}warnings.Text="";return;}
        WaveformData Wave(float[][] peaks)=>new(){Columns=peaks.Select(p=>new WaveformColumn(p[0],p[1],p[2])).ToArray()};
        if(reset||waveA.Waveform==null){waveA.Waveform=data.DetailA??Wave(data.WaveA);waveB.Waveform=data.DetailB??Wave(data.WaveB);overviewA.Waveform=Wave(data.WaveA);overviewB.Waveform=Wave(data.WaveB);if(stripes!=null)_=LoadStripes(data.Plan);}
        var p=data.Plan;waveA.SnapPoints=p.TimingAnchors?.Select(anchor=>(p.Markers.StartMs+anchor.TargetMs)/data.DurationA).ToArray();waveB.SnapPoints=p.TimingAnchors?.Select(anchor=>(p.Markers.IncomingMs+anchor.SourceMs)/data.DurationB).ToArray();waveB.TimeMap=!dirty?p.TimingAnchors?.Select(anchor=>new WaveformTimePoint((p.Markers.IncomingMs+anchor.SourceMs)/data.DurationB,(p.Markers.IncomingMs+anchor.TargetMs*p.Tempo)/data.DurationB)).ToArray():null;waveA.BarStep=p.BpmA>0?240000/p.BpmA/data.DurationA:0;waveB.BarStep=p.BpmB>0?240000/p.BpmB/data.DurationB:0;
        WaveformRegion[]? Regions(Cratebase.Analysis.StemSection[]? sections,Cratebase.Analysis.VocalActivity[]? vocals,double duration)=>sections?.Select(v=>new WaveformRegion(v.StartMs/duration,v.EndMs/duration,v.Label,v.Label.Contains("Vocal")?0x556F49D9u:v.Label.Contains("Break")?0x555B7399u:0x3346B98Du)).ToArray()??vocals?.Select(v=>new WaveformRegion(v.StartMs/duration,v.EndMs/duration,"mögliche Vocals",0x556F49D9)).ToArray();
        waveA.Regions=overviewA.Regions=Regions(p.SectionsA,p.VocalsA,data.DurationA);waveB.Regions=overviewB.Regions=Regions(p.SectionsB,p.VocalsB,data.DurationB);
        waveA.SnapStep=waveA.BarStep/4;waveB.SnapStep=waveB.BarStep/4;
        waveA.GridOrigin=(draft.GridAMs??p.GridAMs)/data.DurationA;waveB.GridOrigin=(draft.GridBMs??p.GridBMs)/data.DurationB;
        waveA.Markers=overviewA.Markers=[new(draft.StartMs/data.DurationA,"Start",0xFF33E78C,true,"start"),new(draft.TradeMs/data.DurationA,"Bass",0xFFFFBF55,true,"trade"),new(draft.EndMs/data.DurationA,"Ende",0xFFFF6479,true,"end")];
        waveB.Markers=overviewB.Markers=new[]{new WaveformMarker(draft.IncomingMs/data.DurationB,"Erste Kick / Einstieg",0xFF33E78C,true,"incoming")}
            .Concat((p.KickReturnsB??[]).Where(t=>t>draft.IncomingMs+60000/p.BpmB).Select(t=>new WaveformMarker(t/data.DurationB,"Kick nach Break",0xFF56C8FF))).ToArray();
        if(reset){var window=(draft.EndMs-draft.StartMs)*1.5;waveA.SetViewport((draft.StartMs-window*.15)/data.DurationA,window/data.DurationA);}else SyncViews(true);
    }
    private void SyncViews(bool fromA)
    {
        if(syncingView||data?.Plan==null||draft==null)return;syncingView=true;try
        {
            var tempo=data.Plan.Tempo;
            if(fromA)waveB.SetViewport((draft.IncomingMs+(waveA.ViewStart*data.DurationA-draft.StartMs)*tempo)/data.DurationB,waveA.ViewLength*data.DurationA*tempo/data.DurationB);
            else waveA.SetViewport((draft.StartMs+(waveB.ViewStart*data.DurationB-draft.IncomingMs)/tempo)/data.DurationA,waveB.ViewLength*data.DurationB/tempo/data.DurationA);
        }finally{syncingView=false;}
    }
    private async Task LoadStripes(RoomMixInfo plan)
    {
        try{var a=await stripes!(plan.TrackId,lifetime.Token);var b=await stripes(plan.NextTrackId,lifetime.Token);await Dispatcher.UIThread.InvokeAsync(()=>{if(closed||data?.Plan?.Key!=plan.Key)return;if(a?.HasData==true)overviewA.Waveform=a;if(b?.HasData==true)overviewB.Waveform=b;});}
        catch(OperationCanceledException){}catch(Exception){/* Generated RGB remains available when a stripe is missing or unreadable. */}
    }
    private void Move(string key,double value,bool a)
    {
        if(draft==null||data==null)return;var ms=value*(a?data.DurationA:data.DurationB);
        draft=key switch{"start"=>draft with{StartMs=ms},"trade"=>draft with{TradeMs=ms},"end"=>draft with{EndMs=ms},_=>draft with{IncomingMs=ms}};dirty=true;Draw();
    }
    private Task Zoom(double factor){waveA.Zoom(factor,waveA.ViewStart+waveA.ViewLength/2);return Task.CompletedTask;}
    private Task Nudge(double ms){if(draft!=null&&data!=null){draft=draft with{IncomingMs=Math.Clamp(draft.IncomingMs+ms,0,data.DurationB)};dirty=true;Draw();}return Task.CompletedTask;}
    private Task ShiftGrid(bool a,int direction)
    {if(draft!=null&&data?.Plan is {} p){var beat=60000/(a?p.BpmA:p.BpmB);var bar=beat*4;var grid=(a?draft.GridAMs??p.GridAMs:draft.GridBMs??p.GridBMs)+direction*beat;grid=((grid%bar)+bar)%bar;draft=a?draft with{GridAMs=grid}:draft with{GridBMs=grid};dirty=true;Draw();}return Task.CompletedTask;}
    private async Task Save(){if(data?.Plan is not {} p||draft==null)return;await server.ReadListeningRoomAsync(Root,new("markers",0,Guid.NewGuid(),p.TrackId,Markers:draft,ExpectedNextTrackId:p.NextTrackId));dirty=false;status.Text="Marker gespeichert; Übergang wird neu vorbereitet.";}
    private Task LoadDevices(){devices.ItemsSource=preview.OutputDevices().Select(d=>new Output(d.Id,d.Name)).ToArray();devices.SelectedIndex=-1;return Task.CompletedTask;}
    private async Task Audition()
    {
        if(dirty)throw new InvalidOperationException("Marker zuerst übernehmen und das Rendering abwarten.");if(data?.Plan is not {} p)return;
        if(devices.SelectedItem is not Output output)throw new InvalidOperationException("PFL-Kopfhörerausgang ausdrücklich auswählen. Er muss vom Programmausgang getrennt sein.");
        var file=await server.LivePreviewFileAsync(Root,p.Key);preview.Stop();preview.Load(file);preview.SelectOutputDevice(output.Id);preview.Volume=.65f;previewStop=p.Markers.EndMs+1500;preview.Play();
        for(var attempt=0;attempt<20&&preview.Duration==TimeSpan.Zero;attempt++)await Task.Delay(50,lifetime.Token);
        lifetime.Token.ThrowIfCancellationRequested();preview.Seek(TimeSpan.FromMilliseconds(Math.Max(0,p.Markers.StartMs-2000)));
    }
    private Task PlayJingle(string path){jingle.Stop();jingle.Load(path);jingle.Volume=.8f;jingleActive=true;ApplyDuck();jingle.Play();return Task.CompletedTask;}
    private void ApplyDuck()=>player.SetStudioGain(talk.IsChecked==true||jingleActive?.25:1);
}
