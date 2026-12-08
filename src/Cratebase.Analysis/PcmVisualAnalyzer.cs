using System.Threading.Channels;
using Cratebase.Core.Models;
namespace Cratebase.Analysis;
/// <summary>Bounded, lossy visual analysis. The audio consumer never waits for FFT or a client.</summary>
public sealed class PcmVisualAnalyzer:IDisposable {
 private sealed record Block(byte[] Bytes,double PositionMs);
 private readonly Channel<Block> input=Channel.CreateBounded<Block>(new BoundedChannelOptions(2){FullMode=BoundedChannelFullMode.DropOldest,SingleReader=true,SingleWriter=false});
 private readonly object gate=new();private readonly Queue<AudioVisualFrame> history=new();private readonly Task worker;private bool disposed;
 public PcmVisualAnalyzer(){worker=Task.Run(Run);}
 public void Offer(ReadOnlySpan<byte> stereoFloat,double positionMs){if(disposed||stereoFloat.Length<1024||stereoFloat.Length>65536)return;input.Writer.TryWrite(new(stereoFloat.ToArray(),positionMs));}
 public AudioVisualFrame Read(double positionMs){lock(gate){var frame=history.LastOrDefault(f=>f.PositionMs<=positionMs+25);return frame!=null&&positionMs-frame.PositionMs<1000?frame:AudioVisualFrame.Silent;}}
 private async Task Run(){
  var smooth=new double[48];var samples=new double[1024];long sampleCount=0;double last=0;
  await foreach(var block in input.Reader.ReadAllAsync()){
   const int n=1024;var frames=block.Bytes.Length/8;for(var i=0;i<frames;i++){var at=i*8;var value=(BitConverter.ToSingle(block.Bytes,at)+BitConverter.ToSingle(block.Bytes,at+4))*.5;samples[sampleCount++%n]=double.IsFinite(value)?value:0;}if(sampleCount<n)continue;var real=new double[n];var imag=new double[n];double power=0;
   for(var i=0;i<n;i++){var sample=samples[(sampleCount+i)%n];power+=sample*sample;real[i]=sample*(.5-.5*Math.Cos(2*Math.PI*i/(n-1)));}
   for(int i=1,j=0;i<n;i++){var bit=n>>1;for(; (j&bit)!=0;bit>>=1)j^=bit;j^=bit;if(i<j)(real[i],real[j],imag[i],imag[j])=(real[j],real[i],imag[j],imag[i]);}
   for(var length=2;length<=n;length<<=1){var angle=-2*Math.PI/length;for(var start=0;start<n;start+=length)for(var j=0;j<length/2;j++){var c=Math.Cos(angle*j);var s=Math.Sin(angle*j);var a=start+j;var b=a+length/2;var r=real[b]*c-imag[b]*s;var im=real[b]*s+imag[b]*c;real[b]=real[a]-r;imag[b]=imag[a]-im;real[a]+=r;imag[a]+=im;}}
   var dt=Math.Clamp((block.PositionMs-last)/1000,.005,.2);last=block.PositionMs;
   for(var band=0;band<48;band++){var low=35*Math.Pow(16000d/35,band/48d);var high=35*Math.Pow(16000d/35,(band+1)/48d);var first=Math.Max(1,(int)Math.Floor(low*n/44100));var end=Math.Min(n/2,Math.Max(first+1,(int)Math.Ceiling(high*n/44100)));double peak=0;for(var k=first;k<end;k++)peak=Math.Max(peak,Math.Sqrt(real[k]*real[k]+imag[k]*imag[k])*4/n);var value=Math.Clamp(Math.Log10(1+peak*20)/Math.Log10(21),0,1);var tau=value>smooth[band]?.12:.65;smooth[band]+=(value-smooth[band])*(1-Math.Exp(-dt/tau));}
   var frame=new AudioVisualFrame(block.PositionMs,smooth.Take(13).Average(),smooth.Skip(13).Take(20).Average(),smooth.Skip(33).Average(),Math.Clamp(Math.Sqrt(power/n),0,1),smooth.ToArray());
   lock(gate){history.Enqueue(frame);while(history.Count>160)history.Dequeue();}
  }
 }
 public void Dispose(){disposed=true;input.Writer.TryComplete();}
 public Task Completion=>worker;
}
