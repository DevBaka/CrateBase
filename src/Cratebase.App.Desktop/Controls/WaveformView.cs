using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using System.Runtime.InteropServices;
using Cratebase.Core.Models;

namespace Cratebase.App.Desktop.Controls;

public sealed record WaveformMarker(double Progress,string Label,uint Color,bool Draggable=false,string? Id=null);
public sealed record WaveformTimePoint(double Source,double Display);
public sealed record WaveformRegion(double Start,double End,string Label,uint Color);

/// <summary>
/// Ersetzt den reinen Fortschritts-Slider in der Transportleiste: zeichnet die 3-Band-Waveform
/// (<see cref="WaveformData"/>) als übereinandergelegte, halbtransparente Balken (rot=Bass,
/// grün=Mitten, blau=Höhen - "RGB-Waveform"), plus Fortschrittslinie, plus Klick-zum-Seeken.
/// Reines <see cref="Control"/> mit eigenem Render statt eines ItemsControls über 600 Elemente -
/// bei stetigem Positions-Update (mehrmals pro Sekunde) wäre das spürbar langsamer.
/// </summary>
public sealed class WaveformView : Control
{
    public WaveformView(){ClipToBounds=true;}
    public double ViewStart {get;private set;}
    public double ViewLength {get;private set;}=1;
    public event Action? ViewChanged;
    public double MaximumZoom {get;set;}=128;
    public void SetViewport(double start,double length)
    {
        var nextLength=Math.Clamp(length,1.0/Math.Max(1,MaximumZoom),AllowTimelinePadding?4:1);var nextStart=AllowTimelinePadding?Math.Clamp(start,-nextLength*.5,Math.Max(0,1-nextLength*.5)):Math.Clamp(start,0,1-nextLength);
        if(Math.Abs(nextStart-ViewStart)<1e-12&&Math.Abs(nextLength-ViewLength)<1e-12)return;
        ViewLength=nextLength;ViewStart=nextStart;InvalidateVisual();ViewChanged?.Invoke();
    }
    public void Zoom(double factor,double anchor)
    {
        var length=Math.Clamp(ViewLength*factor,1.0/Math.Max(1,MaximumZoom),AllowTimelinePadding?4:1);var relative=Math.Clamp((anchor-ViewStart)/ViewLength,0,1);
        SetViewport(anchor-relative*length,length);
    }
    private IReadOnlyList<WaveformTimePoint>? timeMap;
    public IReadOnlyList<WaveformTimePoint>? TimeMap{get=>timeMap;set{if((timeMap??[]).SequenceEqual(value??[]))return;timeMap=value;_rgbSource=null;InvalidateVisual();}}
    public double Warp(double value,bool inverse=false){var points=timeMap;if(points==null||points.Count==0)return value;double X(WaveformTimePoint p)=>inverse?p.Display:p.Source;double Y(WaveformTimePoint p)=>inverse?p.Source:p.Display;if(value<=X(points[0]))return Y(points[0])+value-X(points[0]);for(var i=1;i<points.Count;i++)if(value<=X(points[i]))return Y(points[i-1])+(value-X(points[i-1]))/(X(points[i])-X(points[i-1]))*(Y(points[i])-Y(points[i-1]));return Y(points[^1])+value-X(points[^1]);}
    private double Screen(double progress)=>(Warp(progress)-ViewStart)/ViewLength*Bounds.Width;
    private double Timeline(double x)=>Math.Clamp(Warp(ViewStart+x/Math.Max(1,Bounds.Width)*ViewLength,true),0,1);
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if(!EnableZoom){base.OnPointerWheelChanged(e);return;}
        Zoom(e.Delta.Y>0?.75:1.333333,Warp(Timeline(e.GetPosition(this).X)));e.Handled=true;
    }
    public bool EnableZoom {get;set;}
    public bool AllowTimelinePadding{get;set;}
    public double BarStep {get;set;}
    public double GridOrigin {get;set;}
    public double SnapStep {get;set;}
    public IReadOnlyList<double>? SnapPoints {get;set;}
    private double _highlightStart,_highlightLength;
    public void Highlight(double start,double length){_highlightStart=start;_highlightLength=length;InvalidateVisual();}
    private string? _dragMarker;
    private double _dragValue;
    public event Action<string,double>? MarkerDragged;
    public event Action<string,double>? MarkerDragCompleted;
    private WriteableBitmap? _stripeBitmap;
    private WaveformRaster? _bitmapSource;
    private WriteableBitmap? _rgbBitmap;private WaveformData? _rgbSource;
    private double _rgbStart,_rgbLength;private int _rgbWidth,_rgbHeight;
    public static readonly StyledProperty<IReadOnlyList<WaveformRegion>?> RegionsProperty=AvaloniaProperty.Register<WaveformView,IReadOnlyList<WaveformRegion>?>(nameof(Regions));
    public IReadOnlyList<WaveformRegion>? Regions{get=>GetValue(RegionsProperty);set=>SetValue(RegionsProperty,value);}
    public static readonly StyledProperty<WaveformData?> WaveformProperty =
        AvaloniaProperty.Register<WaveformView, WaveformData?>(nameof(Waveform));

    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<WaveformView, double>(nameof(Progress));

    public static readonly StyledProperty<bool> IsLoadingProperty =
        AvaloniaProperty.Register<WaveformView, bool>(nameof(IsLoading));

    public static readonly StyledProperty<ICommand?> SeekCommandProperty =
        AvaloniaProperty.Register<WaveformView, ICommand?>(nameof(SeekCommand));
    public static readonly StyledProperty<IReadOnlyList<WaveformMarker>?> MarkersProperty =
        AvaloniaProperty.Register<WaveformView,IReadOnlyList<WaveformMarker>?>(nameof(Markers));
    public IReadOnlyList<WaveformMarker>? Markers {get=>GetValue(MarkersProperty);set=>SetValue(MarkersProperty,value);}

    private static readonly IBrush BackgroundBrush = new SolidColorBrush(Color.Parse("#08090B"));
    private static readonly IBrush LowBrush = new SolidColorBrush(Color.Parse("#CCFF5C5C"));
    private static readonly IBrush MidBrush = new SolidColorBrush(Color.Parse("#CC33E78C"));
    private static readonly IBrush HighBrush = new SolidColorBrush(Color.Parse("#CC4CC3FF"));
    private static readonly IBrush ProgressBrush = new SolidColorBrush(Colors.White);
    private static readonly IBrush EmptyBrush = new SolidColorBrush(Color.Parse("#2B2E35"));

    static WaveformView()
    {
        AffectsRender<WaveformView>(WaveformProperty, ProgressProperty, IsLoadingProperty,MarkersProperty,RegionsProperty);
    }

    public WaveformData? Waveform
    {
        get => GetValue(WaveformProperty);
        set => SetValue(WaveformProperty, value);
    }

    /// <summary>0..1</summary>
    public double Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public bool IsLoading
    {
        get => GetValue(IsLoadingProperty);
        set => SetValue(IsLoadingProperty, value);
    }

    /// <summary>Wird mit dem Klick-Anteil (0..1) als Parameter aufgerufen.</summary>
    public ICommand? SeekCommand
    {
        get => GetValue(SeekCommandProperty);
        set => SetValue(SeekCommandProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        using var clip=context.PushClip(bounds);
        context.FillRectangle(BackgroundBrush, bounds);

        var data = Waveform;
        var height = Bounds.Height;
        var width = Bounds.Width;
        var mid = height / 2;

        if(data?.Raster is { } raster && width>0&&timeMap==null)
        {
            if(!ReferenceEquals(_bitmapSource,raster))
            {
                _stripeBitmap?.Dispose();
                _stripeBitmap=new WriteableBitmap(new PixelSize(raster.Width,raster.Height),new Vector(96,96),PixelFormat.Rgba8888,AlphaFormat.Premul);
                using(var buffer=_stripeBitmap.Lock())
                    for(var row=0;row<raster.Height;row++) Marshal.Copy(raster.Rgba,row*raster.Width*4,buffer.Address+row*buffer.RowBytes,raster.Width*4);
                _bitmapSource=raster;
            }
            context.DrawImage(_stripeBitmap!,new Rect(ViewStart*raster.Width,0,ViewLength*raster.Width,raster.Height),bounds);
        }
        else if (data is null || data.Columns.Count == 0 || width <= 0)
        {
            // Ruhige, flache Linie statt leerer Fläche - signalisiert "keine Waveform", ohne wie ein Rendering-Fehler auszusehen.
            context.DrawLine(new Pen(EmptyBrush, 1), new Point(0, mid), new Point(width, mid));
        }
        else
        {
            RenderRgb(context,data,bounds);
        }

        foreach(var region in Regions??[])
        {
            var left=Math.Max(0,Screen(region.Start));var right=Math.Min(width,Screen(region.End));if(right<=left)continue;
            context.FillRectangle(new SolidColorBrush(Color.FromUInt32(region.Color)),new Rect(left,0,right-left,height));
            if(right-left>85&&height>40)context.DrawText(new FormattedText(region.Label,System.Globalization.CultureInfo.CurrentCulture,FlowDirection.LeftToRight,Typeface.Default,10,Brushes.White),new Point(left+3,height-22));
        }
        if(BarStep>0&&BarStep/ViewLength*width>12)
        {
            var first=(int)Math.Ceiling((ViewStart-GridOrigin)/BarStep);
            for(var n=first;n<first+1000;n++)
            {
                var x=Screen(GridOrigin+n*BarStep);if(x>width)break;
                context.DrawLine(new Pen(new SolidColorBrush(Color.Parse(n%8==0?"#667B91AA":"#223C4A5A")),1),new Point(x,0),new Point(x,height));
            }
        }
        if(_highlightLength>0&&_highlightLength<1)
        {
            var viewport=new Rect(Screen(_highlightStart),0,_highlightLength/ViewLength*width,height);
            context.DrawRectangle(new SolidColorBrush(Color.Parse("#224CC3FF")),new Pen(Brushes.LightBlue,1),viewport);
        }
        var progressX = Screen(Math.Clamp(Progress, 0, 1));
        if(double.IsFinite(progressX)&&progressX>=0&&progressX<=width)
            context.DrawLine(new Pen(ProgressBrush, 2), new Point(progressX, 0), new Point(progressX, height));
        var markerIndex=0;
        foreach(var marker in Markers??[])
        {
            if(!double.IsFinite(marker.Progress)||marker.Progress<ViewStart||marker.Progress>ViewStart+ViewLength)continue;
            var x=Screen(Math.Clamp(marker.Progress,0,1));var brush=new SolidColorBrush(Color.FromUInt32(marker.Color));
            context.DrawLine(new Pen(brush,1),new Point(x,0),new Point(x,height));
            if(marker.Draggable)context.FillRectangle(brush,new Rect(Math.Clamp(x-4,0,Math.Max(0,width-8)),Math.Max(0,height-9),8,9));
            if(marker.Label.Length>0)
            {
                var text=new FormattedText(marker.Label,System.Globalization.CultureInfo.CurrentCulture,FlowDirection.LeftToRight,Typeface.Default,10,brush);
                var labelPoint=new Point(Math.Clamp(x+3,0,Math.Max(0,width-text.Width)),(markerIndex++%3)*12);
                context.FillRectangle(new SolidColorBrush(Color.Parse("#D908090B")),new Rect(labelPoint.X,labelPoint.Y,text.Width+2,12));
                context.DrawText(text,labelPoint);
            }
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _stripeBitmap?.Dispose(); _stripeBitmap=null; _bitmapSource=null;
        _rgbBitmap?.Dispose();_rgbBitmap=null;_rgbSource=null;
        base.OnDetachedFromVisualTree(e);
    }

    private void RenderRgb(DrawingContext context,WaveformData data,Rect bounds)
    {
        var width=Math.Clamp((int)Math.Ceiling(bounds.Width),1,4096);var height=Math.Clamp((int)Math.Ceiling(bounds.Height),1,512);
        if(_rgbBitmap==null||!ReferenceEquals(_rgbSource,data)||_rgbStart!=ViewStart||_rgbLength!=ViewLength||_rgbWidth!=width||_rgbHeight!=height)
        {
            var pixels=new byte[width*height*4];
            for(var x=0;x<width;x++)
            {
                var position=Warp(ViewStart+ViewLength*(x+.5)/width,true);if(position<0||position>=1)continue;
                var from=Math.Clamp((int)(Warp(ViewStart+ViewLength*x/width,true)*data.Columns.Count),0,data.Columns.Count-1);
                var to=Math.Clamp((int)(Warp(ViewStart+ViewLength*(x+1)/width,true)*data.Columns.Count),from+1,data.Columns.Count);
                float low=0,mid=0,high=0;for(var i=from;i<to;i++){var c=data.Columns[i];low=Math.Max(low,c.Low);mid=Math.Max(mid,c.Mid);high=Math.Max(high,c.High);}
                var peak=Math.Clamp(Math.Max(low,Math.Max(mid,high)),0,1);var total=Math.Max(.001f,Math.Max(low,Math.Max(mid,high)));
                var red=(byte)Math.Clamp(25+230*low/total,0,255);var green=(byte)Math.Clamp(30+225*mid/total,0,255);var blue=(byte)Math.Clamp(40+215*high/total,0,255);
                var half=Math.Max(1,(int)(peak*height*.48));var center=height/2;
                for(var y=Math.Max(0,center-half);y<Math.Min(height,center+half);y++){var at=(y*width+x)*4;pixels[at]=red;pixels[at+1]=green;pixels[at+2]=blue;pixels[at+3]=255;}
            }
            _rgbBitmap?.Dispose();_rgbBitmap=new(new PixelSize(width,height),new Vector(96,96),PixelFormat.Rgba8888,AlphaFormat.Premul);
            using(var buffer=_rgbBitmap.Lock())for(var row=0;row<height;row++)Marshal.Copy(pixels,row*width*4,buffer.Address+row*buffer.RowBytes,width*4);
            _rgbSource=data;_rgbStart=ViewStart;_rgbLength=ViewLength;_rgbWidth=width;_rgbHeight=height;
        }
        context.DrawImage(_rgbBitmap,bounds);
    }

    private static void DrawBand(DrawingContext context, IBrush brush, double x, double mid, double barWidth, float amplitude, double maxHeight)
    {
        var barHeight = Math.Max(1.0, amplitude * maxHeight);
        var rect = new Rect(x, mid - barHeight / 2, Math.Max(1.0, barWidth - 0.5), barHeight);
        context.FillRectangle(brush, rect);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Bounds.Width <= 0)
        {
            return;
        }

        var fraction = Timeline(e.GetPosition(this).X);
        if(e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            var point=e.GetPosition(this);var markers=(Markers??[]).Where(m=>m.Progress>=ViewStart&&m.Progress<=ViewStart+ViewLength).ToArray();
            var labeled=markers.Where(m=>m.Label.Length>0).Select((m,i)=>(Marker:m,Row:i%3)).FirstOrDefault(m=>m.Marker.Draggable&&m.Marker.Id!=null&&point.Y>=m.Row*12&&point.Y<m.Row*12+12&&point.X>=Math.Clamp(Screen(m.Marker.Progress)+3,0,Math.Max(0,Bounds.Width-m.Marker.Label.Length*7))&&point.X<=Math.Clamp(Screen(m.Marker.Progress)+3,0,Math.Max(0,Bounds.Width-m.Marker.Label.Length*7))+m.Marker.Label.Length*7);
            var marker=labeled.Marker??markers.Where(m=>m.Draggable&&m.Id!=null&&Math.Abs(Screen(m.Progress)-point.X)<=8).OrderBy(m=>Math.Abs(Screen(m.Progress)-point.X)).FirstOrDefault();
            if(marker!=null){_dragMarker=marker.Id;_dragValue=marker.Progress;e.Pointer.Capture(this);e.Handled=true;return;}
        }
        if (SeekCommand?.CanExecute(fraction) == true)
        {
            SeekCommand.Execute(fraction);
        }
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);if(_dragMarker==null||Bounds.Width<=0)return;
        _dragValue=Timeline(e.GetPosition(this).X);if(!e.KeyModifiers.HasFlag(KeyModifiers.Shift)){var nearest=SnapPoints is {Count:>0} points?points.MinBy(p=>Math.Abs(p-_dragValue)):double.NaN;if(double.IsFinite(nearest)&&Math.Abs(nearest-_dragValue)<=Math.Max(SnapStep*.5,.000001))_dragValue=nearest;else if(SnapStep>0)_dragValue=Math.Clamp(GridOrigin+Math.Round((_dragValue-GridOrigin)/SnapStep)*SnapStep,0,1);}MarkerDragged?.Invoke(_dragMarker,_dragValue);e.Handled=true;
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);if(_dragMarker is not {} id)return;
        _dragMarker=null;e.Pointer.Capture(null);MarkerDragCompleted?.Invoke(id,_dragValue);e.Handled=true;
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {base.OnPointerCaptureLost(e);if(_dragMarker is {} id){_dragMarker=null;MarkerDragCompleted?.Invoke(id,_dragValue);}}
}
