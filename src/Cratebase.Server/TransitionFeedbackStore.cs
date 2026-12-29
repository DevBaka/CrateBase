using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace Cratebase.Server;

public sealed record ObservedTransition(Guid OccurrenceId,long RoomRoot,DateTime ObservedUtc,long TrackA,long TrackB,string TitleA,string ArtistA,string TitleB,string ArtistB,string Source,string Mode,double PositionMs,RoomMixInfo? Plan,string? MixFile,string? Status,bool Completed);
public sealed record TransitionFeedback(Guid Id,DateTime ReportedUtc,ObservedTransition Transition,bool Good,string Category,string Note,string Signature,string[] Clips,long? ClientTrackId=null,double? ClientPositionMs=null);

/// <summary>Local explicit feedback. A rejected recipe is not a ban on either song.</summary>
public sealed class TransitionFeedbackStore(string directory)
{
    private static readonly SemaphoreSlim Gate=new(1,1);
    public static string DefaultDirectory=>Path.Combine(Environment.GetEnvironmentVariable("CRATEBASE_DATA_DIR")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase"),"dj-learning","feedback");
    public string DirectoryPath=>directory;
    public async Task<TransitionFeedback[]> ReadAsync(CancellationToken ct=default){var file=Path.Combine(directory,"reports.json");return File.Exists(file)?JsonSerializer.Deserialize<TransitionFeedback[]>(await File.ReadAllTextAsync(file,ct))??[]:[];}
    public async Task SaveAsync(TransitionFeedback feedback,CancellationToken ct=default){
        if(feedback.Id==Guid.Empty||feedback.Transition.OccurrenceId==Guid.Empty||feedback.Transition.TrackA==feedback.Transition.TrackB||feedback.Note.Length>2000||feedback.Category.Length>100)throw new ArgumentException("Ungültiger Übergangsbericht.");
        await Gate.WaitAsync(ct);try{var all=(await ReadAsync(ct)).Where(r=>r.Id!=feedback.Id).Append(feedback).ToArray();Directory.CreateDirectory(directory);var path=Path.Combine(directory,"reports.json");var temp=path+"."+Guid.NewGuid().ToString("N")+".partial";try{await File.WriteAllTextAsync(temp,JsonSerializer.Serialize(all),ct);File.Move(temp,path,true);}finally{if(File.Exists(temp))File.Delete(temp);}}finally{Gate.Release();}
    }
    public async Task<bool> IsRejectedAsync(string signature,CancellationToken ct=default)=>signature.Length>0&&(await ReadAsync(ct)).Where(r=>r.Signature==signature).MaxBy(r=>r.ReportedUtc)?.Good==false;
    public static string Signature(RoomMixInfo plan,string fileA,string fileB){
        string Stamp(string path){var f=new FileInfo(path);return f.Exists?$"{Path.GetFullPath(path)}|{f.Length}|{f.LastWriteTimeUtc.Ticks}":Path.GetFullPath(path);}
        double Q(double value)=>Math.Round(value);
        var m=plan.Markers;var recipe=JsonSerializer.Serialize(new{A=Stamp(fileA),B=Stamp(fileB),Start=Q(m.StartMs),Entry=Q(m.IncomingMs),Trade=Q(m.TradeMs),End=Q(m.EndMs),Tempo=Math.Round(plan.Tempo,6),plan.Style,plan.TempoProcessor,plan.OutgoingReleaseMs,plan.VocalsA,plan.VocalsB,plan.ContinuityFallback,Anchors=plan.TimingAnchors?.Select(a=>new[]{Q(a.SourceMs),Q(a.TargetMs)}),Bridges=plan.BassBridges?.Select(b=>new[]{Q(b.StartMs),Q(b.EndMs)})});
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(recipe)));
    }
    public async Task<string[]> SaveClipsAsync(TransitionFeedback feedback,string ffmpeg,CancellationToken ct=default){
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct);budget.CancelAfter(TimeSpan.FromSeconds(75));ct=budget.Token;
        var observation=feedback.Transition;if(observation.Plan is not {} plan||observation.MixFile is not {} input||!File.Exists(input))return [];
        await Gate.WaitAsync(ct);try{
            // Bound generated audio only; feedback records are never discarded.
            if(System.IO.Directory.Exists(directory)&&new DirectoryInfo(directory).EnumerateFiles("*.flac",SearchOption.AllDirectories).Sum(f=>f.Length)>=500L*1024*1024)return [];
            var clips=new List<string>();var folder=Path.Combine(directory,feedback.Id.ToString("N"));Directory.CreateDirectory(folder);
            foreach(var (name,from,to) in new[]{("Einstieg",Math.Max(0,plan.Markers.StartMs-3000),Math.Min(plan.Markers.EndMs,plan.Markers.StartMs+12000)),("Basswechsel",Math.Max(plan.Markers.StartMs,plan.Markers.TradeMs-8000),Math.Min(plan.Markers.EndMs,plan.Markers.TradeMs+8000)),("Ausstieg",Math.Max(plan.Markers.StartMs,plan.Markers.EndMs-8000),plan.Markers.EndMs+2000)}){
                if(to<=from)continue;var output=Path.Combine(folder,name+".flac");await Cratebase.Analysis.TransitionRenderer.RunAsync(ffmpeg,["-nostdin","-v","error","-y","-threads","1","-i",input,"-af",Cratebase.Analysis.AudioSampleClock.Slice(from,to),"-threads","1","-c:a","flac",output],ct);clips.Add(output);
            }
            return clips.ToArray();
        }finally{Gate.Release();}
    }
}
