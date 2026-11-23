using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using Cratebase.Core.Models;

namespace Cratebase.Analysis;

public sealed record MicrophoneMoments(IReadOnlyList<SetVideoBubble> Moments,double Coverage,string Warning);
/// <summary>Aligned PCM regression removes correlated music, including music ducking. Suggestions are never confirmed speech.</summary>
public sealed class MicrophoneMomentAnalyzer(string ffmpeg)
{
    public async Task<MicrophoneMoments> AnalyzeAsync(string clean,string withMic,double offset,IProgress<string>? progress,CancellationToken ct)
    {
        if(!double.IsFinite(offset)||Math.Abs(offset)>3600)throw new ArgumentException("Ungültiger Spurenversatz.");
        using var a=Start(clean,Math.Max(0,-offset));using var b=Start(withMic,Math.Max(0,offset));
        using var cancel=ct.Register(()=>{Kill(a);Kill(b);});var ea=a.StandardError.ReadToEndAsync();var eb=b.StandardError.ReadToEndAsync();
        var left=new byte[3200];var right=new byte[3200];var active=new List<(double Start,double End)>();var frames=0;double? begin=null;double last=0;
        try
        {
            while(true)
            {
                var reads=await Task.WhenAll(Read(a.StandardOutput.BaseStream,left,ct),Read(b.StandardOutput.BaseStream,right,ct));if(reads.Min()<3200)break;
                double xx=0,yy=0,xy=0;
                for(var i=0;i<3200;i+=4)
                {
                    var x=BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(left.AsSpan(i,4)));var y=BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(right.AsSpan(i,4)));
                    xx+=x*x;yy+=y*y;xy+=x*y;
                }
                var residual=Math.Max(0,yy-xy*xy/Math.Max(xx,1e-12));var correlation=xy/Math.Sqrt(Math.Max(1e-18,xx*yy));
                var candidate=yy/800>1e-5&&residual/Math.Max(yy,1e-12)>.18&&Math.Abs(correlation)<.94;
                var time=Math.Max(0,-offset)+frames*.1;frames++;
                if(candidate){begin??=time;last=time+.1;}
                else if(begin.HasValue&&time-last>.7){if(last-begin.Value>=1)active.Add((Math.Max(0,begin.Value-.25),last+.4));begin=null;}
                if(frames%300==0)progress?.Report($"Spurenvergleich: {TimeSpan.FromSeconds(time):hh\\:mm\\:ss} · {active.Count} mögliche Sprechstellen");
            }
            if(begin.HasValue&&last-begin.Value>=1)active.Add((Math.Max(0,begin.Value-.25),last+.4));
            // One recording may be longer. Stop its remaining decode rather than waiting on a full output pipe.
            Kill(a);Kill(b);await Task.WhenAll(a.WaitForExitAsync(CancellationToken.None),b.WaitForExitAsync(CancellationToken.None));ct.ThrowIfCancellationRequested();
            var errors=(await ea)+(await eb);if(frames==0)throw new IOException("Kein vergleichbares Audio dekodiert. "+errors[..Math.Min(errors.Length,500)]);
            var coverage=active.Sum(m=>m.End-m.Start)/Math.Max(.1,frames*.1);
            return new(active.Select(m=>new SetVideoBubble{Start=m.Start,End=m.End,Include=false,Evidence="Audio-Differenz; bitte prüfen",Text=""}).ToArray(),coverage,
                coverage>.6?"Große Teile unterscheiden sich: Versatz, Drift, unterschiedliche Musikmischung oder Effekte prüfen. Keine verlässliche Spracherkennung.":"Vermutete Sprechstellen, keine Transkription. Versatz und Auswahl vor Verwendung prüfen; Effekte/Encoder können Fehlalarme auslösen.");
        }
        finally{Kill(a);Kill(b);await Task.WhenAll(a.WaitForExitAsync(CancellationToken.None),b.WaitForExitAsync(CancellationToken.None));}
    }
    private Process Start(string file,double seconds)
    {
        var info=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
        foreach(var arg in new[]{"-nostdin","-v","error","-ss",seconds.ToString(CultureInfo.InvariantCulture),"-i",Path.GetFullPath(file),"-map","0:a:0","-vn","-af","highpass=f=150,lowpass=f=3500","-ac","1","-ar","8000","-f","f32le","pipe:1"})info.ArgumentList.Add(arg);
        return Process.Start(info)??throw new IOException("Spurenvergleich konnte nicht starten.");
    }
    private static async Task<int> Read(Stream stream,byte[] buffer,CancellationToken ct){var total=0;while(total<buffer.Length){var n=await stream.ReadAsync(buffer.AsMemory(total),ct);if(n==0)break;total+=n;}return total;}
    private static void Kill(Process p){try{if(!p.HasExited)p.Kill(true);}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}}
}
