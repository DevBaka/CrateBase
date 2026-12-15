using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Cratebase.Core.Models;
using Cratebase.Server;

namespace Cratebase.App.Desktop.Controls;

public sealed record PlayerTransitionSnapshot(long Root,CollabRoomState Room,LiveTransition Transition,string NextTitle,WaveformData? CurrentWaveform=null);

/// <summary>Compact editor of the actual prepared room transition, not a second player.</summary>
public sealed class PlayerTransitionView:StackPanel,IDisposable
{
    private readonly Func<CancellationToken,Task<PlayerTransitionSnapshot?>> read;
    private readonly Func<PlayerTransitionSnapshot,RoomMixMarkers,CancellationToken,Task> save;
    private readonly Func<PlayerTransitionSnapshot,CancellationToken,Task>? approveAction;
    private readonly Func<long,double?>? presentationClock;
    private readonly TextBlock state=new(){Name="PlayerTransitionState",FontSize=12,FontWeight=FontWeight.Bold,TextWrapping=TextWrapping.Wrap};
    private readonly Button approve=new(){Content="Vorschlag bewusst freigeben",FontSize=10,Padding=new Thickness(6,3),IsVisible=false};
    private readonly WaveformView a=new(){Name="PlayerTransitionA",Height=62,EnableZoom=true,MaximumZoom=2048,AllowTimelinePadding=true};
    private readonly WaveformView b=new(){Name="PlayerTransitionB",Height=62,EnableZoom=true,MaximumZoom=2048,AllowTimelinePadding=true};
    private readonly TextBlock next=new(){FontSize=11,TextTrimming=TextTrimming.CharacterEllipsis};
    private readonly TextBlock status=new(){FontSize=10,TextWrapping=TextWrapping.Wrap};
    private readonly ComboBox marker=new(){ItemsSource=new[]{"Timing / Einstieg B","Mixstart A","Basswechsel","Fade-out A"},SelectedIndex=0,MinWidth=145};
    private readonly ComboBox step=new(){ItemsSource=new[]{"1 ms","5 ms","10 ms"},SelectedIndex=0,Width=78};
    private readonly WrapPanel edits=new();
    private readonly Button apply=new(){Content="Timing übernehmen",FontSize=10,Padding=new Thickness(6,3)};
    private readonly CancellationTokenSource lifetime=new();
    private readonly DispatcherTimer poll=new(){Interval=TimeSpan.FromSeconds(1)},clock=new(){Interval=TimeSpan.FromMilliseconds(16)};
    private CancellationTokenSource? debounce;
    private PlayerTransitionSnapshot? snapshot;
    private RoomMixMarkers? draft;
    private bool syncing,dirty,busy,disposed,saving,waiting,settingViewport,userViewport;
    private string? drawnPlanKey;private bool? drawnEditable;
    private long sampledAt;
    public event Action<bool>? VisibilityChanged;

    public PlayerTransitionView(Func<CancellationToken,Task<PlayerTransitionSnapshot?>> read,Func<PlayerTransitionSnapshot,RoomMixMarkers,CancellationToken,Task> save,Func<PlayerTransitionSnapshot,CancellationToken,Task>? approveAction=null,Func<long,double?>? presentationClock=null)
    {
        this.read=read;this.save=save;this.approveAction=approveAction;this.presentationClock=presentationClock;IsVisible=false;Spacing=3;
        Children.Add(state);Children.Add(a);Children.Add(next);Children.Add(b);
        var tools=new WrapPanel();
        Button Add(string text,Action action){var button=new Button{Content=text,FontSize=10,Padding=new Thickness(6,3),Margin=new Thickness(0,0,4,2)};button.Click+=(_,_)=>action();tools.Children.Add(button);return button;}
        Add("Zoom +",()=>a.Zoom(.5,a.ViewStart+a.ViewLength/2));Add("Zoom −",()=>a.Zoom(2,a.ViewStart+a.ViewLength/2));Add("Übergang",Fit);
        var reset=Add("Änderung verwerfen",()=>{debounce?.Cancel();dirty=false;waiting=false;draft=snapshot?.Transition.Plan?.Markers;Draw();});
        ToolTip.SetTip(reset,"Lokale, noch nicht übernommene Korrektur verwerfen. Bereits gespeicherte Server-Marker bleiben erhalten.");
        edits.Children.Add(marker);edits.Children.Add(step);
        foreach(var direction in new[]{-1,1})
        {
            var nudge=new RepeatButton{Content=direction<0?"◀ Timing":"Timing ▶",FontSize=10,Padding=new Thickness(6,3),Delay=350,Interval=65};
            nudge.Click+=(_,_)=>Nudge(direction*(step.SelectedIndex==2?10:step.SelectedIndex==1?5:1));edits.Children.Add(nudge);
        }
        ToolTip.SetTip(edits,"Gedrückt halten: feine Timing-Schritte. Verschiebt Marker; verändert nicht die laufende Abspielgeschwindigkeit.");
        tools.Children.Add(edits);tools.Children.Add(apply);tools.Children.Add(approve);Children.Add(tools);Children.Add(status);
        apply.Click+=(_,_)=>ScheduleSave();
        ToolTip.SetTip(approve,"Nur nach eigener Prüfung: hebt die Qualitäts-Sperre für genau diesen Vorschlag auf. Kein Ersatz für sicheren automatischen Sync.");
        approve.Click+=async(_,_)=>{if(snapshot==null||approveAction==null)return;approve.IsEnabled=false;try{await approveAction(snapshot,lifetime.Token);await Refresh();}catch(OperationCanceledException){}catch(Exception ex){status.Text="Nicht freigegeben: "+ex.Message;}};
        a.ViewChanged+=()=>{if(!syncing&&!settingViewport)userViewport=true;Sync(true);};b.ViewChanged+=()=>{if(!syncing&&!settingViewport)userViewport=true;Sync(false);};
        foreach(var wave in new[]{a,b})
        {
            wave.MarkerDragged+=(id,value)=>Move(id,value,wave==a);
            wave.MarkerDragCompleted+=(id,value)=>Move(id,value,wave==a);
        }
        ToolTip.SetTip(a,"Mausrad: Zoom am Mauszeiger. Marker ziehen: Beat-Raster; Shift: frei. Mit Timing übernehmen gesammelt vorbereiten.");
        ToolTip.SetTip(b,"Einstieg B verschieben: Beat-Raster; Shift: frei. Feinabgleich mit 1/5/10-ms-Tasten.");
        poll.Tick+=async(_,_)=>await Refresh();clock.Tick+=(_,_)=>Tick();
    }
    public void Start(){poll.Start();clock.Start();_=Refresh();}
    private async Task Refresh()
    {
        if(busy||disposed)return;busy=true;
        try{var result=await Task.Run(()=>read(lifetime.Token),lifetime.Token);if(!disposed)ShowSnapshot(result);}
        catch(OperationCanceledException){}
        catch(Exception ex){if(!disposed)status.Text="Übergangsanzeige: "+ex.Message;}
        finally{busy=false;}
    }
    public void ShowSnapshot(PlayerTransitionSnapshot? value)
    {
        var visible=value!=null;if(IsVisible!=visible){IsVisible=visible;VisibilityChanged?.Invoke(visible);}
        var old=snapshot;
        var sameTrack=value?.Room.Track is {} currentIdentity&&old?.Root==value.Root&&old.Room.Track?.Id==currentIdentity.Id;
        if(!sameTrack)userViewport=false;
        // Marker preparation temporarily has no plan. Keep the already decoded
        // waveforms and local timing visible instead of blanking/reloading them.
        if(waiting&&old?.Transition.Plan is {} previous&&value is not null&&value.Root==old.Root&&
            value.Room.Track?.Id==previous.TrackId&&value.Room.Queue.Skip(value.Room.Index+1).FirstOrDefault()?.TrackId==previous.NextTrackId&&value.Transition.Plan is null)
            value=value with{Transition=old.Transition};
        sampledAt=Environment.TickCount64;snapshot=value;
        var plan=value?.Transition.Plan;
        if(value==null||plan==null||plan.TrackId!=value.Room.Track?.Id||plan.NextTrackId!=value.Room.Queue.Skip(value.Room.Index+1).FirstOrDefault()?.TrackId)
        {
            debounce?.Cancel();dirty=false;waiting=false;draft=null;
            if(!sameTrack||drawnPlanKey!=null){
                foreach(var wave in new[]{a,b}){if(wave==b||!sameTrack)wave.Waveform=null;wave.Markers=[];wave.Regions=[];wave.Progress=0;wave.Opacity=1;wave.TimeMap=null;wave.SnapPoints=null;wave.BarStep=0;wave.SnapStep=0;wave.GridOrigin=0;if(wave==b||!sameTrack)SetView(wave,0,1);}
            }
            drawnPlanKey=null;drawnEditable=null;
            if(value?.CurrentWaveform is {} current&&value.Room.Track is {} currentTrack){if(!ReferenceEquals(a.Waveform,current))a.Waveform=current;if(!sameTrack){var duration=Math.Max(1,currentTrack.DurationMs);var span=16*240000/(currentTrack.Bpm is >40?currentTrack.Bpm.Value:120);SetView(a,Math.Max(0,value.Room.PositionMs-span*.25)/duration,Math.Min(1,span/duration));}}
            state.Text=value?.Room.Track==null?"AUTOMIX BEREIT · Track auswählen":"ANALYSE · A zeigt die aktuelle Wiedergabe; B wird vorbereitet";state.Foreground=Brushes.Gray;approve.IsVisible=false;
            next.Text=value==null?"":"Nächster Track · "+value.NextTitle;status.Text=value?.Transition.Status??"";edits.IsEnabled=false;apply.IsEnabled=false;Tick();return;
        }
        var changedPair=old?.Root!=value.Root||old?.Transition.Plan?.TrackId!=plan.TrackId||old?.Transition.Plan?.NextTrackId!=plan.NextTrackId;
        var changedPlan=drawnPlanKey!=plan.Key;
        if(changedPair){debounce?.Cancel();dirty=false;waiting=false;}
        if(changedPlan&&(!dirty||changedPair))
        {
            waiting=false;draft=plan.Markers;
            WaveformData Wave(float[][] p)=>new(){Columns=p.Select(c=>new WaveformColumn(c[0],c[1],c[2])).ToArray()};
            a.Waveform=value.Transition.DetailA??Wave(value.Transition.WaveA);b.Waveform=value.Transition.DetailB??Wave(value.Transition.WaveB);
            Draw();drawnPlanKey=plan.Key;if(changedPair&&!userViewport)Fit();
        }
        next.Text="B · "+value.NextTitle;
        var editable=!plan.ContinuityFallback&&!waiting&&!saving&&value.Room.PositionMs<plan.Markers.StartMs-5000;
        var active=value.Room.Mix?.Key==plan.Key;
        state.Text=plan.ContinuityFallback?"PEGELGEFÜHRTE ÜBERBLENDUNG · ohne Beat-Sync":active?(value.Room.PositionMs>=plan.Markers.StartMs?"ÜBERBLENDUNG AKTIV":"ÜBERBLENDUNG FREIGEGEBEN · startet am Mixstart"):
            value.Transition.AwaitingApproval?"NUR VORSCHLAG · GESPERRT · wird nicht automatisch gespielt":"NICHT AKTIV · Vorschlag ist nicht zur Wiedergabe eingeplant";
        state.Foreground=active?Brush.Parse("#33E78C"):Brush.Parse("#FFBF55");a.Opacity=b.Opacity=active?1:.65;
        approve.IsVisible=approveAction!=null&&value.Transition.AwaitingApproval;approve.IsEnabled=editable&&!dirty;
        edits.IsEnabled=editable;
        if(drawnEditable!=editable)Draw();Tick();
        status.Text=dirty?"Lokaler Timing-Entwurf · sofort sichtbar · mit Timing übernehmen gesammelt speichern":waiting?"Korrektur gespeichert · Audio wird im Hintergrund vorbereitet; Waveforms bleiben sichtbar":value.Transition.Status+
            (editable?" · Mausrad: Zoom · Shift: frei ziehen":active?" · Freigegebener Mix geschützt":" · Startfenster für Änderungen geschlossen");
        if(!dirty&&!waiting&&value.Transition.AwaitingApproval)status.Text+=" · "+string.Join(" · ",(plan.Warnings??[]).Take(2));
        if(!dirty&&!waiting&&value.Room.MixStatus?.Contains("DJ-Automatik:")==true)status.Text+=" · "+value.Room.MixStatus[(value.Room.MixStatus.IndexOf("DJ-Automatik:",StringComparison.Ordinal))..];
    }
    private void Draw()
    {
        if(snapshot?.Transition.Plan is not {} p||draft is not {} d)return;
        var t=snapshot.Transition;var editable=!p.ContinuityFallback&&!waiting&&!saving&&snapshot.Room.PositionMs<p.Markers.StartMs-5000;
        drawnEditable=editable;edits.IsEnabled=editable;
        apply.IsEnabled=dirty&&!saving&&!waiting&&editable;
        a.MaximumZoom=Math.Max(128,t.DurationA/125.0);b.MaximumZoom=Math.Max(128,t.DurationB/(125*p.Tempo));
        a.SnapPoints=p.TimingAnchors?.Select(anchor=>(p.Markers.StartMs+anchor.TargetMs)/t.DurationA).ToArray();b.SnapPoints=p.TimingAnchors?.Select(anchor=>(p.Markers.IncomingMs+anchor.SourceMs)/t.DurationB).ToArray();
        b.TimeMap=!dirty?p.TimingAnchors?.Select(anchor=>new WaveformTimePoint((p.Markers.IncomingMs+anchor.SourceMs)/t.DurationB,(p.Markers.IncomingMs+anchor.TargetMs*p.Tempo)/t.DurationB)).ToArray():null;
        a.BarStep=p.BpmA>0?240000/p.BpmA/t.DurationA:0;b.BarStep=p.BpmB>0?240000/p.BpmB/t.DurationB:0;
        a.SnapStep=a.BarStep/4;b.SnapStep=b.BarStep/4;a.GridOrigin=(d.GridAMs??p.GridAMs)/t.DurationA;b.GridOrigin=(d.GridBMs??p.GridBMs)/t.DurationB;
        a.Markers=[new(d.StartMs/t.DurationA,"Mixstart",0xFF33E78C,editable,"start"),new(d.TradeMs/t.DurationA,t.Plan?.ContinuityFallback==true?"Übernahme":"Basswechsel",0xFFFFBF55,editable,"trade"),new(d.EndMs/t.DurationA,"Fade-out",0xFFFF6479,editable,"end")];
        b.Markers=new[]{new WaveformMarker(d.IncomingMs/t.DurationB,"Einstieg B",0xFF33E78C,editable,"incoming")}
            .Concat((p.KickReturnsB??[]).Where(ms=>ms>d.IncomingMs+60000/p.BpmB).Select(ms=>new WaveformMarker(ms/t.DurationB,"Kick zurück",0xFF56C8FF))).ToArray();
        a.Regions=p.SectionsA?.Select(v=>new WaveformRegion(v.StartMs/t.DurationA,v.EndMs/t.DurationA,v.Label,v.Label.Contains("Vocal")?0x556F49D9u:v.Label.Contains("Break")?0x555B7399u:0x3346B98Du)).ToArray()??p.VocalsA?.Select(v=>new WaveformRegion(v.StartMs/t.DurationA,v.EndMs/t.DurationA,"Vocal-Hinweis",0x556F49D9)).ToArray();
        b.Regions=p.SectionsB?.Select(v=>new WaveformRegion(v.StartMs/t.DurationB,v.EndMs/t.DurationB,v.Label,v.Label.Contains("Vocal")?0x556F49D9u:v.Label.Contains("Break")?0x555B7399u:0x3346B98Du)).ToArray()??p.VocalsB?.Select(v=>new WaveformRegion(v.StartMs/t.DurationB,v.EndMs/t.DurationB,"Vocal-Hinweis",0x556F49D9)).ToArray();
        Sync(true);
    }
    private void SetView(WaveformView wave,double start,double length){var wasSetting=settingViewport;settingViewport=true;try{wave.SetViewport(start,length);}finally{settingViewport=wasSetting;}}
    private void Fit(){if(snapshot==null||draft==null)return;var p=snapshot.Transition.Plan!;var length=Math.Max((draft.EndMs-draft.StartMs)*1.3,p.ContinuityFallback?16*240000/(p.BpmA>40?p.BpmA:120):0);SetView(a,(draft.StartMs-length*.1)/snapshot.Transition.DurationA,length/snapshot.Transition.DurationA);}
    private void Sync(bool fromA)
    {
        if(syncing||snapshot?.Transition.Plan is not {} p||draft is not {} d)return;syncing=true;
        try{var t=snapshot.Transition;if(fromA)b.SetViewport((d.IncomingMs+(a.ViewStart*t.DurationA-d.StartMs)*p.Tempo)/t.DurationB,a.ViewLength*t.DurationA*p.Tempo/t.DurationB);
            else a.SetViewport((d.StartMs+(b.ViewStart*t.DurationB-d.IncomingMs)/p.Tempo)/t.DurationA,b.ViewLength*t.DurationB/p.Tempo/t.DurationA);}
        finally{syncing=false;}
    }
    private void Tick()
    {
        if(snapshot?.Transition.Plan is not {} p||p.TrackId!=snapshot.Room.Track?.Id||p.NextTrackId!=snapshot.Room.Queue.Skip(snapshot.Room.Index+1).FirstOrDefault()?.TrackId){if(snapshot?.Room.Track is {} current){var ms=presentationClock?.Invoke(current.Id)??snapshot.Room.PositionMs+(snapshot.Room.Playing?Environment.TickCount64-sampledAt:0);a.Progress=ms/Math.Max(1,current.DurationMs);}return;}var t=snapshot.Transition;var pos=snapshot.Room.PositionMs+(snapshot.Room.Playing?Environment.TickCount64-sampledAt:0);
        if(presentationClock?.Invoke(p.TrackId) is {} actual&&double.IsFinite(actual))pos=actual;
        a.Progress=pos/t.DurationA;b.Progress=snapshot.Room.Mix?.Key==p.Key&&pos>=p.Markers.StartMs?(p.Markers.IncomingMs+(p.TimingAnchors is {} anchors?Cratebase.Analysis.ElasticKickAlignment.Interpolate(anchors,pos-p.Markers.StartMs):(pos-p.Markers.StartMs)*p.Tempo))/t.DurationB:0;
    }
    private void Move(string id,double value,bool outgoing)
    {
        if(draft==null||snapshot==null||!edits.IsEnabled)return;
        var ms=value*(outgoing?snapshot.Transition.DurationA:snapshot.Transition.DurationB);
        marker.SelectedIndex=id switch{"start"=>1,"trade"=>2,"end"=>3,_=>0};
        var previous=id switch{"start"=>draft.StartMs,"trade"=>draft.TradeMs,"end"=>draft.EndMs,_=>draft.IncomingMs};if(Math.Abs(ms-previous)<.0001)return;
        draft=id switch{"start"=>draft with{StartMs=ms},"trade"=>draft with{TradeMs=ms},"end"=>draft with{EndMs=ms},_=>draft with{IncomingMs=ms}};
        dirty=true;Draw();
    }
    public void Nudge(double ms)
    {
        if(draft==null||snapshot==null||!edits.IsEnabled)return;
        var id=marker.SelectedIndex switch{1=>"start",2=>"trade",3=>"end",_=>"incoming"};var outgoing=id!="incoming";
        var at=id switch{"start"=>draft.StartMs,"trade"=>draft.TradeMs,"end"=>draft.EndMs,_=>draft.IncomingMs};
        Move(id,Math.Clamp(at+ms,0,outgoing?snapshot.Transition.DurationA:snapshot.Transition.DurationB)/(outgoing?snapshot.Transition.DurationA:snapshot.Transition.DurationB),outgoing);
    }
    private void ScheduleSave(){debounce?.Cancel();debounce?.Dispose();debounce=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);_=Commit(debounce.Token);}
    private async Task Commit(CancellationToken ct)
    {
        try
        {
            await Task.Delay(1,ct);if(!dirty||snapshot==null||draft==null)return;
            var selected=snapshot;var markers=draft;saving=true;Draw();
            await save(selected,markers,ct);if(disposed)return;
            dirty=false;waiting=true;status.Text="Korrektur gespeichert · Übergang wird neu gerendert";
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(!disposed)status.Text="Nicht übernommen: "+ex.Message;}
        finally{saving=false;if(!disposed)Draw();}
    }
    public void Dispose(){if(disposed)return;disposed=true;lifetime.Cancel();debounce?.Cancel();poll.Stop();clock.Stop();debounce?.Dispose();lifetime.Dispose();}
}
