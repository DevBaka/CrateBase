using Cratebase.Analysis;
using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private static readonly SemaphoreSlim advisorGate=new(1,1);
    private void StartLiveAdvisor(Room room,Track current,IReadOnlyList<Track> candidates)
    {
        if(!room.DjSettings.UseLocalAi||candidates.Count==0||room.Source==null)return;
        if(room.AdvisorTrack==current.Id&&ReferenceEquals(room.AdvisorSource,room.Source)&&room.AdvisorTask!=null)return;
        room.AdvisorCancel?.Cancel();room.AdvisorCancel?.Dispose();room.AdvisorCancel=new(TimeSpan.FromMinutes(3));
        var ct=room.AdvisorCancel.Token;var config=room.DjSettings;
        var priority=candidates.Min(t=>RadioSelectionPolicy.GenrePriority(current,t));
        var pool=candidates.Where(t=>RadioSelectionPolicy.GenrePriority(current,t)==priority).Take(80).ToArray();
        room.AdvisorTrack=current.Id;room.AdvisorSource=room.Source;
        room.AdvisorTask=Task.Run(async()=>
        {
            await advisorGate.WaitAsync(ct);try
            {
                using var local=new LocalPlaylistAi(Path.Combine(Environment.GetEnvironmentVariable("CRATEBASE_DATA_DIR")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase"),"ai"));
                if(!local.Installed)throw new IOException("Lokale KI nicht eingerichtet; Metadaten-Auswahl bleibt aktiv.");
                var suggestion=await local.SuggestAsync(pool,$"{config.Brief}. Choose the best next club track after {current.DisplayArtist} - {current.DisplayTitle}. Energy flow {config.EnergyFlow}. Return up to 3 candidate IDs; metadata cannot prove vocals or beat alignment.",[],ct);
                return suggestion.Ids.Count>0?(long?)suggestion.Ids[0]:null;
            }finally{advisorGate.Release();}
        },ct);
        // Faults are observed even if the user changes source before the next poll.
        _=room.AdvisorTask.ContinueWith(t=>{_=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
    }
    private async Task ApplyLiveAdvisorAsync(Room room,Track a,CollabGrant target,CancellationToken ct)
    {
        if(!room.DjSettings.UseLocalAi||room.AdvisorTrack!=a.Id||!ReferenceEquals(room.AdvisorSource,room.Source)||room.AdvisorTask?.IsCompletedSuccessfully!=true||room.AdvisorTask.Result is not {} id||room.Index+1>=room.Queue.Count||!room.Queue[room.Index+1].Automatic||room.Queue[room.Index+1].TrackId==id)return;
        // Never invalidate a ready mix shortly before its start just because the LLM was slow.
        if(room.MixJob?.IsCompletedSuccessfully==true&&room.Position(DateTime.UtcNow)>room.MixJob.Result.Info.Markers.StartMs-30000)return;
        var from=RoomGrant(await ReadAsync(ct),room.Source!.Grant);if(from==null)return;
        try
        {
            var b=await SharedTrack(id,from,await AccessScopeAsync(from,ct),ct);if(!double.IsFinite(DjCost(a,b))||RecentlyAudible(room,b,room.Source))return;
            var intended=await tracks.GetByIdAsync(room.Queue[room.Index+1].TrackId,ct);
            if(intended!=null&&RadioSelectionPolicy.GenrePriority(a,b)>RadioSelectionPolicy.GenrePriority(a,intended))return;
            await PrepareWebRoomTrackAsync(from,target,id,ct);
            room.Queue[room.Index+1]=new(Guid.NewGuid(),b.Id,"Lokale KI",b.DisplayTitle,b.DisplayArtist,Automatic:true);room.Source.Played.Add(id);room.Revision++;room.MixKey=null;
        }catch(Exception ex) when(ex is KeyNotFoundException or UnauthorizedAccessException or IOException){/* A stale/unreachable suggestion cannot interrupt the program. */}
    }
}
