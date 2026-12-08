using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace Cratebase.Analysis;
public sealed partial class StemVocalProbe
{
    // Inference blocks bound memory, not musical duration. Overlap protects separation edges.
    private async Task<StemVocalReport> AnalyzeSpansAsync(string a,string b,double fromA,double toA,double fromB,double toB,CancellationToken ct,IProgress<string>? progress)
    {
        var folder=Path.Combine(dataDirectory,"live-analysis");Directory.CreateDirectory(folder);
        string Identity(string file){var info=new FileInfo(file);return $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";}
        var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"stem-spans-v3-sample-clock|{Identity(a)}|{Identity(b)}|{fromA:R}|{toA:R}|{fromB:R}|{toB:R}")));
        var destination=Path.Combine(folder,"span-"+key+".json");
        async Task RegisterSpan(){await RegisterRangeAsync(Identity(a),fromA,toA,destination,ct,0);await RegisterRangeAsync(Identity(b),fromB,toB,destination,ct,1);}
        if(File.Exists(destination)){
            try{var cached=JsonSerializer.Deserialize<StemVocalReport>(await File.ReadAllTextAsync(destination,ct));if(cached?.Version==1&&cached.Windows.Length==2&&cached.Windows.All(w=>w.StepMs==250&&w.Energy.Length>0&&w.Energy.All(e=>e.Length==4&&e.All(v=>double.IsFinite(v)&&v>=0)))&&Math.Abs(cached.Windows[0].StartMs-fromA)<1&&Math.Abs(cached.Windows[1].StartMs-fromB)<1&&cached.Windows[0].Energy.Length*250>=toA-fromA&&cached.Windows[1].Energy.Length*250>=toB-fromB){await RegisterSpan();return cached with{ElapsedSeconds=0};}}catch(JsonException){}catch(IOException){}
        }
        var watch=System.Diagnostics.Stopwatch.StartNew();string model="htdemucs",device="unknown";
        async Task<StemEnergyWindow> Collect(string file,double from,double to){
            var parts=new List<StemEnergyWindow>();
            for(var cursor=from;cursor<to;cursor+=116000){
                ct.ThrowIfCancellationRequested();var left=Math.Max(from,cursor-2000);var right=Math.Min(to,cursor+118000);
                var report=await AnalyzeAsync(file,file,left,right,left,right,ct,progress);parts.Add(report.Windows[0]);model=report.Model;device=report.Device;
            }
            return Stitch(parts,from,to);
        }
        var wa=await Collect(a,fromA,toA);var wb=await Collect(b,fromB,toB);
        var result=new StemVocalReport(1,model,device,watch.Elapsed.TotalSeconds,[wa,wb]);var temporary=destination+"."+Guid.NewGuid().ToString("N")+".partial";
        try{await File.WriteAllTextAsync(temporary,JsonSerializer.Serialize(result),ct);ct.ThrowIfCancellationRequested();File.Move(temporary,destination,true);}finally{if(File.Exists(temporary))File.Delete(temporary);}
        await RegisterSpan();return result;
    }
    public static StemEnergyWindow Stitch(IReadOnlyList<StemEnergyWindow> parts,double from,double to)
    {
        if(parts.Count==0||!double.IsFinite(from)||!double.IsFinite(to)||from<0||to<=from)throw new ArgumentException("Analysefenster fehlen.");
        StemEnergyWindow At(double time)=>parts.Where(w=>time>=w.StartMs-1&&time<w.StartMs+w.Energy.Length*w.StepMs+1).MaxBy(w=>Math.Min(time-w.StartMs,w.StartMs+w.Energy.Length*w.StepMs-time))??throw new ArgumentException("Lücke zwischen Analyseblöcken.");
        var energy=Enumerable.Range(0,(int)Math.Ceiling((to-from)/250)).Select(i=>{var t=Math.Min(to-.001,from+(i+.5)*250);var w=At(t);return w.Energy[Math.Clamp((int)((t-w.StartMs)/w.StepMs),0,w.Energy.Length-1)].ToArray();}).ToArray();
        var step=parts.Min(w=>w.DrumStepMs>0?w.DrumStepMs:10);var size=(int)Math.Ceiling((to-from)/step);
        double Sample(StemEnergyWindow w,double t,bool attack){var data=attack?w.DrumAttack:w.DrumEnvelope;if(data==null||w.DrumStepMs<=0)return 0;var p=(t-w.DrumStartMs)/w.DrumStepMs;var i=(int)Math.Floor(p);if(i<0||i>=data.Length)return 0;return i+1<data.Length?data[i]*(1-(p-i))+data[i+1]*(p-i):data[i];}
        var drums=new double[size];var attacks=new double[size];
        for(var i=0;i<size;i++){var t=Math.Min(to-.001,from+i*step);var w=At(t);drums[i]=Sample(w,t,false);attacks[i]=Sample(w,t,true);}
        return new(from,250,energy,from,step,drums,attacks);
    }
}
