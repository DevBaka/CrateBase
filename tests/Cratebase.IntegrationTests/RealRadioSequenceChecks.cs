using System.Net.Http.Json;
using System.Text.Json;
using Cratebase.Data.Repositories;
using Cratebase.Server;

internal static class RealRadioSequenceChecks
{
    public static async Task RunAsync(HttpClient client,Collaboration collaboration,TrackRepository tracks,LibraryRootRepository roots,PlaylistRepository lists,long collection,long playlist,string directory,ServerSettings settings,string manifest,string group,bool prepareOnly=false)
    {
        settings.AutoStemBeatSync=true;settings.ContinuousRoomAudioEnabled=true;
        using var document=JsonDocument.Parse(await File.ReadAllTextAsync(manifest));
        var rows=document.RootElement.EnumerateArray().Where(r=>r.GetProperty("group").GetString()==group).Take(3).ToArray();
        if(rows.Length!=3)throw new Exception("Three sources required for "+group);
        var ids=new List<long>();
        foreach(var row in rows)
        {
            var file=row.GetProperty("file").GetString()!;var root=await roots.AddOrGetAsync(Path.GetDirectoryName(file)!,"Read-only real audio fixture");
            ids.Add(await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath=Path.GetFileName(file),Title=row.GetProperty("title").GetString(),Artist=row.GetProperty("artist").GetString(),GenreRaw=row.GetProperty("genre").GetString(),Bpm=row.GetProperty("bpm").GetDouble(),DurationMs=row.GetProperty("durationMs").GetInt32(),Format=Path.GetExtension(file).TrimStart('.')}));
        }
        await lists.AddTracksAsync(playlist,ids);
        async Task<CollabRoomState> State()=>await client.GetFromJsonAsync<CollabRoomState>("/web/api/room")??throw new Exception("Missing room");
        async Task Command(string action,long? id=null,double? position=null)
        {
            var state=await State();using var request=new HttpRequestMessage(HttpMethod.Post,"/web/api/room"){Content=JsonContent.Create(new CollabRoomCommand(action,state.Revision,Guid.NewGuid(),id,PositionMs:position,MixStyle:"genre",OutputDevice:action=="output"?"desktop":null))};
            request.Headers.Add("X-Cratebase-Web","1");request.Headers.Add("Origin",client.BaseAddress!.GetLeftPart(UriPartial.Authority));using var response=await client.SendAsync(request);response.EnsureSuccessStatusCode();
        }
        var preparing=System.Diagnostics.Stopwatch.StartNew();
        await Command("play",ids[0]);foreach(var id in ids.Skip(1))await Command("enqueue",id);await Command("automix");
        async Task<RoomMixInfo> Ready(long expectedA,long expectedB)
        {
            for(var attempt=0;attempt<240;attempt++)
            {
                var state=await State();var transition=await collaboration.ReadLiveTransitionAsync(collection);
                if(transition.Plan is {} plan&&plan.TrackId==expectedA&&plan.NextTrackId==expectedB)
                {
                    if(plan.RequiresReview||!plan.BeatSyncVerified)throw new Exception("Real automatic plan rejected: "+string.Join(";",plan.Warnings??[]));
                    if(state.Mix?.Key==plan.Key){Console.WriteLine($"REAL PLAN {expectedA}->{expectedB}: {plan.OverlapBars} bars, {(plan.Markers.EndMs-plan.Markers.StartMs)/1000:0.0}s, drift {plan.PairDriftMs:0.0}ms");return plan;}
                }
                await Task.Delay(500);
            }
            throw new Exception("Real automatic plan not ready in two minutes");
        }
        var first=await Ready(ids[0],ids[1]);
        if(prepareOnly)
        {
            if(preparing.Elapsed>TimeSpan.FromSeconds(60))throw new Exception("Real room preparation exceeded its one-minute test budget");
            settings.AllowHostRoomPlayback=true;await Command("output");
            var host=await collaboration.ReadHostRoom(new StreamCache(Path.Combine(directory,"streams")),settings,CancellationToken.None);
            var original=Path.GetFullPath(rows[0].GetProperty("file").GetString()!);
            if(host==null||!string.Equals(Path.GetFullPath(host.Value.Path!),original,StringComparison.OrdinalIgnoreCase)||host.Value.Continuation is not {} scheduled||Math.Abs(scheduled.AtPositionMs-first.Markers.StartMs)>1||scheduled.Path==host.Value.Path)throw new Exception("Ready analysis replaced the playing source before mix start instead of scheduling it");
            Console.WriteLine($"PASS: Real automatic room mix ready in {preparing.Elapsed.TotalSeconds:0.0}s; original audio retained until the scheduled mix-start boundary");return;
        }
        await Command("seek",position:Math.Max(0,first.Markers.StartMs-5000));
        var initial=await State();var identity=initial.ContinuousAudioKey??throw new Exception("No live identity");
        using var lifetime=new CancellationTokenSource(TimeSpan.FromMinutes(12));using var response=await client.GetAsync($"/web/api/room-radio/{identity}?bitrate=320",HttpCompletionOption.ResponseHeadersRead,lifetime.Token);response.EnsureSuccessStatusCode();
        await using var stream=await response.Content.ReadAsStreamAsync(lifetime.Token);await using var recording=File.Create(Path.Combine(directory,"real-sequence.mp3"));
        var receipt=new LiveMp3Receipt();var copying=receipt.CopyAsync(stream,recording,lifetime.Token);var part=0;var planInUse=first;
        try
        {
            while(part<2)
            {
                await Task.Delay(250,lifetime.Token);var state=await State();
                if(state.ContinuousAudioKey!=identity)throw new Exception("Real automatic handoff replaced HTTP identity");
                if(state.Track?.Id==ids[part])continue;
                var expected=planInUse.Markers.IncomingMs+(planInUse.Markers.EndMs-planInUse.Markers.StartMs)*planInUse.Tempo;
                if(state.Track?.Id!=ids[part+1]||Math.Abs(state.PositionMs-expected)>1500)throw new Exception($"Wrong real handoff: {state.Track?.Id} at {state.PositionMs}; expected {expected}");
                part++;Console.WriteLine($"REAL HANDOFF {part}/2 at incoming {state.PositionMs:0}ms; one HTTP stream");
                if(part<2)planInUse=await Ready(ids[part],ids[part+1]);
            }
            await Task.Delay(2000,lifetime.Token);
        }
        finally{lifetime.Cancel();try{await copying;}catch(OperationCanceledException){} }
        if(receipt.MaxDeficitMs>200||receipt.Frames<1000)throw new Exception($"Real HTTP audio starvation {receipt.MaxDeficitMs}ms");
        Console.WriteLine($"PASS: Three real {group} tracks, two automatically analysed and executed transitions, same HTTP response; delivery deficit {receipt.MaxDeficitMs:0}ms. Fixture: {directory}");
    }
}
