using System.Runtime.InteropServices;
namespace Cratebase.Analysis;

/// <summary>Pitch-coupled offline resampling: preserves attack positions instead of
/// resynthesizing transients. The caller must independently verify the rendered audio.</summary>
public static class SampleRateTempoRenderer
{
    private const int Rate=44100,Radius=16,Phases=2048;
    private static readonly double[][] Kernels=Enumerable.Range(0,Phases).Select(p=>
    {
        var values=new double[Radius*2];var phase=p/(double)Phases;double sum=0;
        // The small allowed speed increase needs a fixed anti-alias margin.
        const double cutoff=.88;
        for(var i=0;i<values.Length;i++){var x=i-(Radius-1)-phase;var y=Math.PI*x*cutoff;var sinc=Math.Abs(y)<1e-12?1:Math.Sin(y)/y;values[i]=cutoff*sinc*(.5+.5*Math.Cos(Math.PI*x/Radius));sum+=values[i];}
        for(var i=0;i<values.Length;i++)values[i]/=sum;return values;
    }).ToArray();
    public static async Task RenderAsync(string ffmpeg,string source,string output,double entry,double duration,double tempo,IReadOnlyList<TempoAnchor>? anchors,CancellationToken ct)
    {
        if(!double.IsFinite(entry)||!double.IsFinite(duration)||entry<0||duration is <500 or >300000||!double.IsFinite(tempo)||tempo is <.94 or >1.06)throw new ArgumentException("Ungültiges Resampling-Fenster.");
        var points=(anchors is {Count:>=24}?anchors:new[]{new TempoAnchor(0,0),new(duration*tempo,duration)}).ToArray();
        if(points[0].SourceMs>0&&points[0].TargetMs>0)points=points.Prepend(new TempoAnchor(0,0)).ToArray();
        if(points[0].SourceMs!=0||points[0].TargetMs!=0)throw new ArgumentException("Zeitkarte muss am Sample-Ursprung beginnen.");
        for(var i=1;i<points.Length;i++){
            var ds=points[i].SourceMs-points[i-1].SourceMs;var dt=points[i].TargetMs-points[i-1].TargetMs;
            if(!double.IsFinite(ds)||!double.IsFinite(dt)||ds<=0||dt<=0||ds/dt is <.88 or >1.12)throw new ArgumentException("Ungültiger lokaler Tempoverlauf.");
        }
        var raw=output+".resample-input.raw";var part=output+".resample.partial";
        try
        {
            var sourceLength=Math.Max(duration*tempo,points[^1].SourceMs)+2;
            await TransitionRenderer.RunAsync(ffmpeg,["-nostdin","-v","error","-y","-i",source,"-af",AudioSampleClock.Slice(entry,entry+sourceLength),"-ac","2","-ar","44100","-f","f32le",raw],ct);
            var bytes=await File.ReadAllBytesAsync(raw,ct);var input=MemoryMarshal.Cast<byte,float>(bytes).ToArray();var frames=input.Length/2;
            var count=checked((int)Math.Round(duration*Rate/1000));
            await Task.Run(()=>
            {
                using var writer=new BinaryWriter(File.Create(part));var size=checked(count*8);
                writer.Write("RIFF"u8);writer.Write(36+size);writer.Write("WAVEfmt "u8);writer.Write(16);writer.Write((short)3);writer.Write((short)2);writer.Write(Rate);writer.Write(Rate*8);writer.Write((short)8);writer.Write((short)32);writer.Write("data"u8);writer.Write(size);
                var segment=1;
                for(var n=0;n<count;n++)
                {
                    if((n&4095)==0)ct.ThrowIfCancellationRequested();
                    var target=n*1000d/Rate;
                    while(segment<points.Length-1&&target>points[segment].TargetMs)segment++;
                    var a=points[segment-1];var b=points[segment];
                    var sourceMs=target<=b.TargetMs?a.SourceMs+(target-a.TargetMs)/(b.TargetMs-a.TargetMs)*(b.SourceMs-a.SourceMs):b.SourceMs+(target-b.TargetMs)*tempo;
                    var position=sourceMs*Rate/1000;var index=(int)Math.Floor(position);var phase=Math.Clamp((int)((position-index)*Phases),0,Phases-1);var kernel=Kernels[phase];
                    double left=0,right=0;
                    for(var k=0;k<kernel.Length;k++){var at=index+k-(Radius-1);if(at>=0&&at<frames){left+=input[at*2]*kernel[k];right+=input[at*2+1]*kernel[k];}}
                    writer.Write((float)left);writer.Write((float)right);
                }
            },ct);
            ct.ThrowIfCancellationRequested();File.Move(part,output,true);
        }
        finally{if(File.Exists(raw))File.Delete(raw);if(File.Exists(part))File.Delete(part);}
    }
}
