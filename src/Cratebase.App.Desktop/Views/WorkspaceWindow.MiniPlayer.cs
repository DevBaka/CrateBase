using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Cratebase.App.Desktop.Controls;

namespace Cratebase.App.Desktop.Views;

public sealed partial class WorkspaceWindow
{
    private const string MiniPlayerKey="mini-player-v1";
    private sealed record MiniPlayerPreferences(double Width=420,double Height=510,int? X=null,int? Y=null,bool Topmost=true,double Opacity=.88,bool Tags=true,bool Waveform=false,bool Compact=false,bool Reopen=false,bool Controls=true,bool Artist=true,bool Time=true,bool SessionHint=true,bool CustomTags=false,bool AutoHover=false,int HoverFadeInMs=180,int HoverFadeOutMs=220,int HoverCollapseDelayMs=600);
    private Window? _miniPlayer,_miniPlayerSettings;
    private Task _miniPlayerSave=Task.CompletedTask;
    private async Task RestoreMiniPlayerAsync(){var p=JsonSerializer.Deserialize<MiniPlayerPreferences>(await _state.ReadAsync(MiniPlayerKey)??"{}")??new();if(p.Reopen&&!_closing)await ShowMiniPlayerAsync();}
    private async Task CloseMiniPlayerAsync(){_miniPlayer?.Close();await _miniPlayerSave;}
    private async Task ShowMiniPlayerAsync()
    {
        if(_closing)return;
        if(_miniPlayer is {} existing){existing.WindowState=WindowState.Normal;existing.Activate();return;}
        await _miniPlayerSave;
        var p=JsonSerializer.Deserialize<MiniPlayerPreferences>(await _state.ReadAsync(MiniPlayerKey)??"{}")??new();
        if(_closing)return;if(_miniPlayer is {} opened){opened.Activate();return;}
        var showTags=p.Tags&&!p.Compact;var showControls=p.Controls&&!p.Compact;var showWave=p.Waveform&&!p.Compact;
        var showArtist=p.Artist;var showTime=p.Time;var showHint=p.SessionHint;var showCustom=p.CustomTags;var alpha=double.IsFinite(p.Opacity)?Math.Clamp(p.Opacity,.35,1):.88;
        var autoHover=p.AutoHover;var hovered=false;
        var fadeInMs=Math.Clamp(p.HoverFadeInMs,0,3000);var fadeOutMs=Math.Clamp(p.HoverFadeOutMs,0,3000);var collapseDelayMs=Math.Clamp(p.HoverCollapseDelayMs,0,10000);
        var window=_miniPlayer=new Window{Title="Cratebase · Mini-Player",Width=Math.Clamp(p.Width,showTags?340:260,1000),MinWidth=showTags?340:260,MinHeight=58,Topmost=p.Topmost,ShowInTaskbar=false,ShowActivated=false,CanResize=true,WindowDecorations=WindowDecorations.None,SizeToContent=SizeToContent.Height,Background=Brushes.Transparent,TransparencyLevelHint=[WindowTransparencyLevel.Transparent,WindowTransparencyLevel.None],DataContext=_player};
        var root=new Grid{RowDefinitions=new("Auto,*")};
        var surface=new Border{Child=root,CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),BorderBrush=Brush.Parse("#344754")};
        var frame=new Grid();frame.Children.Add(surface);window.Content=frame;
        var header=new Grid{Name="MiniPlayerHeader",ColumnDefinitions=new("*,Auto"),ColumnSpacing=5,Margin=new Thickness(8,4,5,0)};root.Children.Add(header);
        var mode=new TextBlock{FontSize=10,Foreground=Accent,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        var drag=new Border{Name="MiniPlayerDragArea",Child=mode,MinHeight=22,Background=Brushes.Transparent,Cursor=new Cursor(StandardCursorType.SizeAll)};header.Children.Add(drag);
        ToolTip.SetTip(drag,"Ziehen zum Verschieben · Rechtsklick für Einstellungen oder Schließen");
        drag.PointerPressed+=(_,e)=>{if(e.GetCurrentPoint(drag).Properties.IsLeftButtonPressed){window.BeginMoveDrag(e);e.Handled=true;}};
        var gear=new Button{Name="MiniPlayerSettings",Content="⚙",Padding=new Thickness(5,1),FontSize=16,MinHeight=24,Background=Brushes.Transparent,BorderThickness=new Thickness(0)};ToolTip.SetTip(gear,"Anzeige und Verhalten einstellen");Grid.SetColumn(gear,1);header.Children.Add(gear);
        var body=new StackPanel{Spacing=5,Margin=new Thickness(8,2,8,8)};
        var scroll=new ScrollViewer{Name="MiniPlayerBody",Content=body,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto};Grid.SetRow(scroll,1);root.Children.Add(scroll);
        var title=new TextBlock{Name="MiniPlayerTitle",FontSize=17,FontWeight=FontWeight.Bold,TextWrapping=TextWrapping.Wrap,MaxLines=2};body.Children.Add(title);
        title.PointerPressed+=(_,e)=>{if(e.GetCurrentPoint(title).Properties.IsLeftButtonPressed){window.BeginMoveDrag(e);e.Handled=true;}};
        var details=new Grid{ColumnDefinitions=new("*,Auto"),ColumnSpacing=7};body.Children.Add(details);
        var artist=new TextBlock{Name="MiniPlayerArtist",FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis};details.Children.Add(artist);
        var time=new TextBlock{Name="MiniPlayerTime",FontSize=11,Foreground=Muted};time.Bind(TextBlock.TextProperty,new Binding("Time"));Grid.SetColumn(time,1);details.Children.Add(time);
        var transport=new Grid{Name="MiniPlayerTransport",ColumnDefinitions=new("Auto,*,Auto"),ColumnSpacing=7};body.Children.Add(transport);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,Spacing=3};transport.Children.Add(buttons);
        foreach(var (label,hint,command,name) in new[]{("⏮","Zurück","PreviousCommand","MiniPlayerPrevious"),("⏯","Play/Pause","ToggleCommand","MiniPlayerToggle"),("⏭","Weiter","NextCommand","MiniPlayerNext")}){
            var b=new Button{Name=name,Content=label,Padding=new Thickness(8,4),MinWidth=32,FontSize=13};ToolTip.SetTip(b,hint);b.Bind(Avalonia.Controls.Button.CommandProperty,new Binding(command));buttons.Children.Add(b);
        }
        var volume=new Slider{Name="MiniPlayerVolume",Minimum=0,Maximum=100,MinWidth=60};volume.Bind(Slider.ValueProperty,new Binding("Volume"){Mode=BindingMode.TwoWay});Grid.SetColumn(volume,1);transport.Children.Add(volume);ToolTip.SetTip(volume,"Lautstärke dieses Players");
        var session=Button("Session",OpenListeningSessionMenuAsync);session.FontSize=11;session.Padding=new Thickness(6,4);Grid.SetColumn(session,2);transport.Children.Add(session);
        var wave=new WaveformView{Name="MiniPlayerWaveform",Height=42};wave.Bind(WaveformView.WaveformProperty,new Binding("Waveform"));wave.Bind(WaveformView.ProgressProperty,new Binding("Progress"));wave.Bind(WaveformView.SeekCommandProperty,new Binding("SeekCommand"));body.Children.Add(wave);
        var flagHost=new StackPanel{Name="MiniPlayerTags"};var registered=AddPlayerFlags(flagHost,includeCommunity:false,inlineCustom:true);body.Children.Add(flagHost);
        var custom=(Control)registered.First(pair=>pair.Key=="custom1").Value.Parent!;
        registered.First(pair=>pair.Key=="remixbootleg").Value.Content="Remix/Bootleg";
        var grip=new Border{Name="MiniPlayerResize",Width=12,Height=12,Background=Brushes.Transparent,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,Cursor=new Cursor(StandardCursorType.SizeWestEast),Child=new TextBlock{Text="↔",FontSize=10,Foreground=Muted}};frame.Children.Add(grip);ToolTip.SetTip(grip,"Breite ziehen · Höhe passt sich automatisch an");
        grip.PointerPressed+=(_,e)=>{if(e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed){window.BeginResizeDrag(WindowEdge.East,e);e.Handled=true;}};
        void KeepOnScreen(){
            if(window.Screens.ScreenFromWindow(window) is not {} screen)return;
            var area=screen.WorkingArea;var maximum=Math.Max(90,area.Height/window.RenderScaling-10);window.MaxHeight=maximum;scroll.MaxHeight=Math.Max(40,maximum-34);
            window.Width=Math.Min(window.Width,area.Width/window.RenderScaling);
            window.Position=new PixelPoint(Math.Clamp(window.Position.X,area.X,Math.Max(area.X,area.Right-(int)(window.Width*window.RenderScaling))),Math.Clamp(window.Position.Y,area.Y,Math.Max(area.Y,area.Bottom-(int)(window.Height*window.RenderScaling))));
        }
        var fitPending=false;
        void Fit(){
            window.SizeToContent=SizeToContent.Height;
            if(fitPending)return;fitPending=true;
            Dispatcher.UIThread.Post(()=>{fitPending=false;if(ReferenceEquals(_miniPlayer,window)&&window.IsVisible)KeepOnScreen();},DispatcherPriority.Background);
        }
        var preview=false;
        CancellationTokenSource? revealAnimation=null;bool? revealTarget=null;var reveal=1d;
        bool OwnTagMenuOpen()=>_playerTagMenu is {IsOpen:true,Target:{} target}&&ReferenceEquals(TopLevel.GetTopLevel(target),window)||registered.Any(pair=>pair.Value.ContextMenu?.IsOpen==true);
        void ApplyVisibility(){
            var target=!autoHover||hovered||_miniPlayerSettings!=null||OwnTagMenuOpen();
            if(revealTarget!=target){
                var first=revealTarget==null;revealTarget=target;revealAnimation?.Cancel();var duration=target?fadeInMs:fadeOutMs;
                if(first||duration==0)reveal=target?1:0;
                else{var animation=revealAnimation=new CancellationTokenSource();_=AnimateRevealAsync(animation,target,duration);}
            }
            var expanded=target||reveal>0;
            header.IsVisible=grip.IsVisible=expanded;transport.IsVisible=showControls&&expanded;flagHost.IsVisible=(showTags||showCustom)&&expanded;
            custom.IsVisible=showCustom;foreach(var pair in registered.Where(pair=>!pair.Key.StartsWith("custom",StringComparison.Ordinal)))pair.Value.IsVisible=showTags;
            wave.IsVisible=showWave&&!preview;artist.IsVisible=showArtist&&expanded;time.IsVisible=showTime&&!preview&&expanded;details.IsVisible=(showArtist||showTime&&!preview)&&expanded;
            foreach(var element in new Control[]{header,grip,transport,flagHost,details})element.Opacity=reveal;
        }
        async Task AnimateRevealAsync(CancellationTokenSource animation,bool target,int duration){
            var from=reveal;var to=target?1d:0d;var watch=System.Diagnostics.Stopwatch.StartNew();var total=Math.Max(1,duration*Math.Abs(to-from));
            try{while(true){await Task.Delay(16,animation.Token).ConfigureAwait(false);var done=await Dispatcher.UIThread.InvokeAsync(()=>{if(!ReferenceEquals(_miniPlayer,window)||animation.IsCancellationRequested)return true;var t=Math.Clamp(watch.Elapsed.TotalMilliseconds/total,0,1);reveal=from+(to-from)*t*t*(3-2*t);ApplyVisibility();if(t>=1)Fit();return t>=1;});if(done)return;}}
            catch(OperationCanceledException){}finally{await Dispatcher.UIThread.InvokeAsync(()=>{if(ReferenceEquals(revealAnimation,animation))revealAnimation=null;animation.Dispose();});}
        }
        void Apply(){
            surface.Background=new SolidColorBrush(Color.FromArgb((byte)Math.Round(alpha*255),15,21,28));
            ApplyVisibility();
            window.MinWidth=showTags||showCustom?340:260;window.Width=Math.Max(window.MinWidth,window.Width);Fit();
        }
        CancellationTokenSource? hoverLeave=null;
        root.PointerEntered+=(_,_)=>{hoverLeave?.Cancel();if(!hovered){hovered=true;Apply();}};
        root.PointerExited+=(_,_)=>{
            hoverLeave?.Cancel();var delay=hoverLeave=new CancellationTokenSource();_=CollapseAsync(delay);
        };
        async Task CollapseAsync(CancellationTokenSource delay){
            try{while(true){await Task.Delay(collapseDelayMs,delay.Token).ConfigureAwait(false);var done=await Dispatcher.UIThread.InvokeAsync(()=>{if(!ReferenceEquals(_miniPlayer,window)||root.IsPointerOver)return true;if(_miniPlayerSettings!=null||OwnTagMenuOpen())return false;hovered=false;Apply();return true;});if(done)return;await Task.Delay(100,delay.Token).ConfigureAwait(false);}}
            catch(OperationCanceledException){}finally{await Dispatcher.UIThread.InvokeAsync(()=>{if(ReferenceEquals(hoverLeave,delay))hoverLeave=null;delay.Dispose();});}
        }
        void OpenSettings(){
            if(_miniPlayerSettings is {} existingSettings){existingSettings.Activate();return;}
            var settings=_miniPlayerSettings=new Window{Title="Mini-Player · Einstellungen",Width=390,SizeToContent=SizeToContent.Height,CanResize=false,ShowInTaskbar=false,Topmost=window.Topmost,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var options=new StackPanel{Margin=new Thickness(16),Spacing=7};
            options.Children.Add(new TextBlock{Text="Sichtbare Bereiche",FontSize=16,FontWeight=FontWeight.Bold});
            CheckBox Check(string name,string text,bool value,Action<bool> set){var box=new CheckBox{Name=name,Content=text,IsChecked=value};box.IsCheckedChanged+=(_,_)=>{set(box.IsChecked==true);Apply();};options.Children.Add(box);return box;}
            var tagOption=Check("MiniPlayerShowTags","Tag-Buttons",showTags,value=>showTags=value);
            var customOption=Check("MiniPlayerShowCustomTags","Eigene Tag-Felder",showCustom,value=>showCustom=value);
            var waveOption=Check("MiniPlayerShowWaveform","Aktuelle Waveform",showWave,value=>showWave=value);
            var controlsOption=Check("MiniPlayerShowControls","Wiedergabesteuerung und Lautstärke",showControls,value=>showControls=value);
            var artistOption=Check("MiniPlayerShowArtist","Artist",showArtist,value=>showArtist=value);
            var timeOption=Check("MiniPlayerShowTime","Spielzeit",showTime,value=>showTime=value);
            var hintOption=Check("MiniPlayerShowSessionHint","Session-Hinweis in der Kopfzeile",showHint,value=>{showHint=value;mode.Text=value?(_player.FollowingRoom?"Shared Listening":"Eigene Session"):"";});
            Check("MiniPlayerAutoHover","Beim Darüberfahren ausklappen",autoHover,value=>{autoHover=value;hovered=root.IsPointerOver;});
            options.Children.Add(new TextBlock{Text="Autohover: Ohne Maus nur Songtitel und aktivierte Waveform. Tags und Bedienung erscheinen beim Darüberfahren; die Checkboxen oben bestimmen, welche Bereiche aufklappen.",TextWrapping=TextWrapping.Wrap,FontSize=11,Foreground=Muted});
            void Timing(string name,string label,int value,int maximum,Action<int> set){options.Children.Add(new TextBlock{Text=label,FontSize=11});var number=new NumericUpDown{Name=name,Minimum=0,Maximum=maximum,Increment=50,Value=value,FormatString="0",HorizontalAlignment=HorizontalAlignment.Stretch};number.ValueChanged+=(_,_)=>set((int)(number.Value??0));options.Children.Add(number);}
            Timing("MiniPlayerHoverFadeIn","Einblendzeit (ms · 0 = sofort)",fadeInMs,3000,value=>fadeInMs=value);
            Timing("MiniPlayerHoverFadeOut","Ausblendzeit (ms · 0 = sofort)",fadeOutMs,3000,value=>fadeOutMs=value);
            Timing("MiniPlayerHoverDelay","Wartezeit vor dem Einklappen (ms)",collapseDelayMs,10000,value=>collapseDelayMs=value);
            Check("MiniPlayerTopmost","Immer im Vordergrund",window.Topmost,value=>{window.Topmost=value;settings.Topmost=value;});
            options.Children.Add(new TextBlock{Text="Hintergrund-Deckkraft · Schrift bleibt lesbar",FontSize=11});
            var opacity=new Slider{Name="MiniPlayerOpacity",Minimum=.35,Maximum=1,Value=alpha};opacity.ValueChanged+=(_,_)=>{alpha=opacity.Value;Apply();};options.Children.Add(opacity);
            options.Children.Add(Button("Nur Songtitel anzeigen",()=>{tagOption.IsChecked=customOption.IsChecked=waveOption.IsChecked=controlsOption.IsChecked=artistOption.IsChecked=timeOption.IsChecked=hintOption.IsChecked=false;return Task.CompletedTask;}));
            options.Children.Add(new TextBlock{Text="Ziehen an der Kopfzeile verschiebt das Overlay. Der kleine Griff unten rechts ändert die Breite. Die Höhe folgt automatisch dem Inhalt.",TextWrapping=TextWrapping.Wrap,FontSize=11,Foreground=Muted});
            options.Children.Add(Button("Library öffnen",()=>{WindowState=WindowState.Normal;Activate();return Task.CompletedTask;}));
            options.Children.Add(Button("Overlay schließen",()=>{window.Close();return Task.CompletedTask;}));
            settings.Content=new ScrollViewer{Content=options,MaxHeight=650};settings.Closed+=(_,_)=>{if(ReferenceEquals(_miniPlayerSettings,settings))_miniPlayerSettings=null;hovered=root.IsPointerOver;Apply();};settings.Show(window);Apply();
        }
        gear.Click+=(_,_)=>OpenSettings();drag.ContextMenu=new ContextMenu{Items={Menu("Einstellungen …",()=>{OpenSettings();return Task.CompletedTask;}),Menu("Overlay schließen",()=>{window.Close();return Task.CompletedTask;})}};
        window.KeyDown+=(_,e)=>{if(e.Key==Key.Escape&&_miniPlayerSettings!=null){_miniPlayerSettings.Close();e.Handled=true;}};
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(250)};
        void Refresh(){
            var previousPreview=preview;preview=_remotePanes.Any(v=>v?.Playing==true);
            var nextTitle=preview?"Freigabe wird separat vorgehört":_player.Title;var nextArtist=preview?"Bewertung unter Freunde & Musik":_player.Artist;
            var changedTitle=title.Text!=nextTitle||artist.Text!=nextArtist;title.Text=nextTitle;artist.Text=nextArtist;ToolTip.SetTip(title,title.Text);
            mode.Text=showHint?(preview?"Freigabe-Vorhören":_player.FollowingRoom?"Shared Listening":"Eigene Session"):"";
            transport.IsEnabled=flagHost.IsEnabled=!preview;ApplyVisibility();
            RefreshPlayerFlags();if(changedTitle||previousPreview!=preview)Fit();
        }
        Apply();Refresh();timer.Tick+=(_,_)=>Refresh();
        System.ComponentModel.PropertyChangedEventHandler changed=(_,e)=>{if(e.PropertyName is "Title" or "Artist" or "CurrentTrack" or "FollowingRoom"){if(Dispatcher.UIThread.CheckAccess())Refresh();else Dispatcher.UIThread.Post(()=>{if(ReferenceEquals(_miniPlayer,window))Refresh();});}};
        _player.PropertyChanged+=changed;
        window.PropertyChanged+=(_,e)=>{if(e.Property==WidthProperty)Fit();};
        window.Closed+=(_,_)=>{
            timer.Stop();hoverLeave?.Cancel();revealAnimation?.Cancel();_player.PropertyChanged-=changed;_miniPlayerSettings?.Close();_miniPlayerSettings=null;foreach(var pair in registered)_playerFlags.Remove(pair);_playerTagMenu?.Hide();_miniPlayer=null;
            var saved=new MiniPlayerPreferences(window.Width,window.Height,window.Position.X,window.Position.Y,window.Topmost,alpha,showTags,showWave,false,_closing,showControls,showArtist,showTime,showHint,showCustom,autoHover,fadeInMs,fadeOutMs,collapseDelayMs);
            var previous=_miniPlayerSave;_miniPlayerSave=SaveAsync();
            async Task SaveAsync(){try{await previous;await _state.WriteAsync(MiniPlayerKey,JsonSerializer.Serialize(saved));}catch(Exception ex){Status("Mini-Player-Einstellungen: "+ex.Message);}}
        };
        window.Show();if(p.X is {} x&&p.Y is {} y){var candidate=new PixelPoint(x,y);if(window.Screens.All.Any(s=>s.WorkingArea.Contains(candidate)))window.Position=candidate;}
        KeepOnScreen();Fit();timer.Start();await RefreshCommunityTargetsAsync();
    }
}
