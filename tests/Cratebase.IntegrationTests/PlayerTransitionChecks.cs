using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Cratebase.App.Desktop.Controls;
using Cratebase.Core.Models;
using Cratebase.Server;

internal static class PlayerTransitionChecks
{
    public static void Run()
    {
        AppBuilder.Configure<Cratebase.App.Desktop.App>().UseHeadless(new(){UseHeadlessDrawing=false}).UseSkia().SetupWithoutStarting();
        RoomMixMarkers? saved=null;var saves=0;
        double? actualPosition=null;
        using var editor=new PlayerTransitionView(_=>Task.FromResult<PlayerTransitionSnapshot?>(null),(s,m,ct)=>{saved=m;saves++;return Task.CompletedTask;},presentationClock:_=>actualPosition);
        var detail=new WaveformData{DurationMs=300000,Columns=Enumerable.Range(0,60000).Select(i=>new WaveformColumn((float)Math.Abs(Math.Sin(i*.17)),.3f,.2f)).ToArray()};
        var p=new RoomMixInfo("plan-a",2,new(180000,210000,240000,1000),128.0/130,"short","Test",1,0,1000,128,130,32,.8);
        var room=new CollabRoomState(1,[new(Guid.NewGuid(),1,"Fixture","Track A"),new(Guid.NewGuid(),2,"Fixture","Track B")],0,true,1000,DateTime.UtcNow,"Fixture",CollabTrack.From(new(){Id=1,Title="Track A",DurationMs=300000}),"dj");
        p=p with{RenderedAdvanceMs=50,SectionsA=[new Cratebase.Analysis.StemSection(180000,200000,"Outro · Rhythmus",0,.8)],SectionsB=[new Cratebase.Analysis.StemSection(1000,12000,"Vocal-Phrase",.8,.7)]};
        var transition=new LiveTransition(p,[],[],300000,210000,"Bereit",DetailA:detail,DetailB:detail);
        var snapshot=new PlayerTransitionSnapshot(42,room,transition,"Track B");editor.ShowSnapshot(snapshot);
        var window=new Window{Content=editor,Width=950,Height=300};window.Show();Dispatcher.UIThread.RunJobs();
        foreach(var width in new[]{950,650}){window.Measure(new(width,320));window.Arrange(new(0,0,width,320));window.UpdateLayout();Check(editor.GetLogicalDescendants().OfType<WaveformView>().All(w=>w.Bounds.Width>500),"Compact two-lane player fits width "+width);}
        var waves=editor.GetLogicalDescendants().OfType<WaveformView>().ToArray();var a=waves[0];var b=waves[1];
        Check(a.Regions!.Any(r=>r.Label.Contains("Outro"))&&b.Regions!.Any(r=>r.Label.Contains("Vocal")),"Both player lanes display measured structure sections from the prepared plan");
        b.TimeMap=[new(.1,.1),new(.2,.21),new(.3,.3)];Check(Math.Abs(b.Warp(.2)-.21)<1e-9&&Math.Abs(b.Warp(.21,true)-.2)<1e-9,"Measured elastic waveform warp and precise mouse timeline are inverse mappings");b.TimeMap=null;
        Check(waves.All(w=>w.ClipToBounds),"Zoomed playheads and grids are clipped to their waveform instead of painting across volume controls");
        Check(waves.Length==2&&a.Markers!.Count==3&&b.Markers!.Any(m=>m.Id=="incoming"),"Both player lanes expose the actual prepared transition markers");
        double X(WaveformView w,double ms,double duration)=>(ms/duration-w.ViewStart)/w.ViewLength;
        Check(Math.Abs(X(a,180000,300000)-X(b,1000,210000))<1e-8,"A mix start and B entry share the same screen position despite unequal durations, tempo and compensated DSP latency");
        a.SetViewport(180000/300000.0,.0005);
        Check(Math.Abs(a.ViewLength*300000-b.ViewLength*210000/p.Tempo)<.01&&a.ViewLength*300000<200,"Deep zoom retains the same sub-second time scale in both lanes");
        editor.Nudge(1);Check(Math.Abs(b.Markers!.First(m=>m.Id=="incoming").Progress*210000-1001)<.001,"Fine timing button moves the incoming marker by exactly one millisecond");
        for(var n=0;n<100;n++)editor.Nudge(1);
        Check(saves==0&&Math.Abs(b.Markers!.First(m=>m.Id=="incoming").Progress*210000-1101)<.001,"Repeated timing taps update the local waveform without any render/save request");
        var viewport=a.ViewLength;
        editor.GetLogicalDescendants().OfType<Button>().Single(button=>Equals(button.Content,"Timing übernehmen")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        var until=Environment.TickCount64+1500;while(saves==0&&Environment.TickCount64<until){Thread.Sleep(5);Dispatcher.UIThread.RunJobs();}
        Check(saves==1&&saved?.IncomingMs==1101,"Explicit apply sends the accumulated timing correction once");
        editor.ShowSnapshot(snapshot with{Transition=new(null,[],[],0,0,"Render läuft")});
        Check(waves.All(w=>w.Waveform!=null)&&Math.Abs(a.ViewLength-viewport)<1e-10,"Pending audio rendering retains decoded waveforms and precise zoom");
        editor.ShowSnapshot(snapshot with{Room=room with{PositionMs=190000},Transition=transition with{Plan=p with{Key="plan-b",Markers=saved!}}});
        Check(Math.Abs(a.ViewLength-viewport)<1e-10,"A completed timing render does not reset the user's zoom");
        Check(waves.SelectMany(w=>w.Markers??[]).All(m=>!m.Draggable),"An already audible transition is protected from marker edits");
        editor.ShowSnapshot(snapshot with{Room=room with{PositionMs=190000},Transition=transition with{AwaitingApproval=true}});
        Check(editor.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Name=="PlayerTransitionState"&&t.Text!.Contains("NUR VORSCHLAG"))&&b.Progress==0,"A blocked proposal is prominently labeled and never advances B's playback marker");
        editor.ShowSnapshot(snapshot with{Room=room with{PositionMs=190000,Mix=p}});
        Check(editor.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Name=="PlayerTransitionState"&&t.Text!.Contains("AKTIV"))&&b.Progress>0,"Only the actually scheduled mix advances the incoming lane and receives active status");
        actualPosition=192000;editor.ShowSnapshot(snapshot with{Room=room with{PositionMs=190000,Mix=p}});
        Check(Math.Abs(a.Progress*300000-192000)<1&&Math.Abs(b.Progress*210000-(p.Markers.IncomingMs+12000*p.Tempo))<1,"Both transition playheads use the same actual local output clock despite a two-second-old room position");actualPosition=null;
        window.Measure(new(950,320));window.Arrange(new(0,0,950,320));using(var image=new RenderTargetBitmap(new PixelSize(950,320),new Vector(96,96))){image.Render(window);var dir=Path.Combine(Path.GetTempPath(),"Cratebase-player-transition-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);image.Save(Path.Combine(dir,"player-transition.png"),new PngBitmapEncoderOptions());Console.WriteLine("Player fixture: "+dir);}
        editor.ShowSnapshot(snapshot with{Room=room with{Queue=[room.Queue[0],new(Guid.NewGuid(),3,"Fixture","Alternative")]}});
        Check(a.Waveform==detail&&b.Waveform==null,"A queued alternative clears the old B waveform while retaining the unchanged current A");
        editor.ShowSnapshot(snapshot with{Transition=new(null,[],[],0,0,"Analyse läuft")});Check(b.Waveform==null&&waves.All(w=>(w.Markers?.Count??0)==0),"Next-pair analysis clears stale transition markers and incoming audio");
        editor.ShowSnapshot(snapshot with{Room=room with{PlaybackMode="order"}});
        Check(editor.IsVisible&&waves.All(w=>w.Waveform!=null),"Both decks remain visible for sequential playback with automix enabled");
        var stableMarkers=a.Markers;var stableRegions=a.Regions;
        editor.ShowSnapshot(snapshot with{Room=room with{PositionMs=2000}});
        Check(ReferenceEquals(stableMarkers,a.Markers)&&ReferenceEquals(stableRegions,a.Regions),"Unchanged room polls reuse existing waveform annotations instead of rebuilding them");
        editor.ShowSnapshot(snapshot with{CurrentWaveform=detail,Transition=new(null,[],[],0,0,"Analyse läuft")});
        a.SetViewport(.28,.0123);var pendingStart=a.ViewStart;var pendingLength=a.ViewLength;
        for(var update=0;update<10;update++)editor.ShowSnapshot(snapshot with{Room=room with{PositionMs=5000+update*1000},CurrentWaveform=detail,Transition=new(null,[],[],0,0,"Analyse läuft")});
        Check(Math.Abs(a.ViewStart-pendingStart)<1e-10&&Math.Abs(a.ViewLength-pendingLength)<1e-10,"Repeated analysis polls preserve manual zoom and viewport exactly");
        editor.ShowSnapshot(snapshot with{Transition=transition with{Plan=p with{Key="ready-after-analysis"}}});
        Check(Math.Abs(a.ViewStart-pendingStart)<1e-10&&Math.Abs(a.ViewLength-pendingLength)<1e-10,"A completed analysis retains the user's viewport instead of fitting the transition again");
        editor.ShowSnapshot(snapshot with{Room=room with{Queue=[room.Queue[0],new(Guid.NewGuid(),3,"Fixture","Alternative")]},Transition=transition with{Plan=p with{Key="other-candidate",NextTrackId=3}}});
        Check(Math.Abs(a.ViewStart-pendingStart)<1e-10&&Math.Abs(a.ViewLength-pendingLength)<1e-10,"An alternative incoming track retains A's manual zoom and synchronizes B to that scale");
        actualPosition=40000;var pulse=typeof(PlayerTransitionView).GetMethod("Tick",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!;
        pulse.Invoke(editor,null);var firstProgress=a.Progress;actualPosition+=16;pulse.Invoke(editor,null);
        Check(Math.Abs((a.Progress-firstProgress)*300000-16)<.001,"Presentation clock advances between room polls without reloading waveforms");actualPosition=null;
        actualPosition=30000;editor.ShowSnapshot(snapshot with{CurrentWaveform=detail,Transition=new(null,[],[],0,0,"Analyse läuft")});
        Check(a.Waveform==detail&&b.Waveform==null&&a.TimeMap==null&&b.TimeMap==null&&a.Markers?.Count==0,"Pending next-pair analysis shows actual A only and clears old timing maps and markers");
        Check(Math.Abs(a.Progress*300000-30000)<2,"Current A retains the audible output clock while the next transition is still preparing");actualPosition=null;
        var remoteB=new WaveformData{DurationMs=210000,Columns=[new(.8f,.2f,.7f),new(.6f,.1f,.5f)]};
        editor.ShowSnapshot(snapshot with{Room=room with{Queue=[room.Queue[0],room.Queue[1] with{TrackId=-42}]},Transition=transition with{Plan=p with{Key="remote-pair",NextTrackId=-42},DetailB=remoteB}});
        Check(ReferenceEquals(a.Waveform,detail)&&ReferenceEquals(b.Waveform,remoteB)&&b.Markers!.Any(m=>m.Id=="incoming"),"A shared remote pair with a display-only next ID shows distinct A/B waveforms and incoming markers");
        editor.ShowSnapshot(null);Check(!editor.IsVisible,"Solo or a non-DJ mode hides the additional editor");window.Close();
        var clippedWave=new WaveformView{Progress=.45};clippedWave.SetViewport(.5,.5);
        var gutter=new Grid{ColumnDefinitions=new("80,*")};gutter.Children.Add(new Border{Background=Avalonia.Media.Brushes.Magenta});Grid.SetColumn(clippedWave,1);gutter.Children.Add(clippedWave);
        var clipWindow=new Window{Content=gutter,Width=380,Height=80};clipWindow.Show();gutter.Measure(new(380,80));gutter.Arrange(new(0,0,380,80));gutter.UpdateLayout();
        using(var frame=new RenderTargetBitmap(new PixelSize(380,80),new Vector(96,96)))
        {
            frame.Render(gutter);var pixel=System.Runtime.InteropServices.Marshal.AllocHGlobal(4);
            try{frame.CopyPixels(new PixelRect(50,20,1,1),pixel,4,4);var color=new byte[4];System.Runtime.InteropServices.Marshal.Copy(pixel,color,0,4);Check(color[0]>240&&color[1]<10&&color[2]>240,"An off-screen playhead leaves the rendered neighboring control area unchanged");}
            finally{System.Runtime.InteropServices.Marshal.FreeHGlobal(pixel);}
        }
        clipWindow.Close();
    }
    private static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS: "+message);}
}
