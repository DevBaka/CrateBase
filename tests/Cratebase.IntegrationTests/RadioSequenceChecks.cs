using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Cratebase.Data.Repositories;
using Cratebase.Server;

internal static class RadioSequenceChecks
{
    public static async Task RunAsync(HttpClient client,TrackRepository tracks,PlaylistRepository lists,long root,long playlist,long first,string directory,ServerSettings settings)
    {
        settings.ContinuousRoomAudioEnabled=true;const int rate=44100;var ids=new List<long>{first};
        for(var part=0;part<5;part++)
        {
            var name=part==0?"public.wav":$"sequence-{part}.wav";var path=Path.Combine(directory,name);
            using(var w=new BinaryWriter(File.Create(path)))
            {
                var frames=rate*60;w.Write("RIFF"u8);w.Write(36+frames*2);w.Write("WAVEfmt "u8);w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(rate);w.Write(rate*2);w.Write((short)2);w.Write((short)16);w.Write("data"u8);w.Write(frames*2);
                for(var i=0;i<frames;i++)w.Write((short)(6500*Math.Sin(2*Math.PI*(45+part*20)*i/rate)+2500*Math.Sin(2*Math.PI*(1000+part*1000)*i/rate)));
            }
            if(part==0){var track=(await tracks.GetByIdAsync(first))!;track.DurationMs=60000;track.Bpm=120;await tracks.UpdateBatchAsync([track]);}
            else ids.Add(await tracks.UpsertAsync(new(){LibraryRootId=root,RelativePath=name,Title="Sequence "+part,Artist="Fixture",DurationMs=60000,Bpm=120,Format="wav"}));
        }
        await lists.AddTracksAsync(playlist,ids.Skip(1).ToArray());
        async Task<CollabRoomState> State()=>await client.GetFromJsonAsync<CollabRoomState>("/web/api/room")??throw new Exception("Missing room");
        async Task Command(string action,long? id=null,long? next=null)
        {
            var room=await State();using var request=new HttpRequestMessage(HttpMethod.Post,"/web/api/room"){Content=JsonContent.Create(new CollabRoomCommand(action,room.Revision,Guid.NewGuid(),id,MixStyle:"short",Markers:action=="markers"?new(40000,48000,56000,0):null,ExpectedNextTrackId:next))};
            request.Headers.Add("X-Cratebase-Web","1");request.Headers.Add("Origin",client.BaseAddress!.GetLeftPart(UriPartial.Authority));using var response=await client.SendAsync(request);response.EnsureSuccessStatusCode();
        }
        await Command("play",first);foreach(var id in ids.Skip(1))await Command("enqueue",id);await Command("automix");await Command("markers",first,ids[1]);
        var initial=await State();var key=initial.ContinuousAudioKey??throw new Exception("No live stream");
        var clockId=Guid.NewGuid();var previousAudio=initial.AudioPositionMs??throw new Exception("No continuous audio clock");
        using var lifetime=new CancellationTokenSource(TimeSpan.FromMinutes(6));using var response=await client.GetAsync($"/web/api/room-radio/{key}?bitrate=320&clock={clockId}",HttpCompletionOption.ResponseHeadersRead,lifetime.Token);response.EnsureSuccessStatusCode();
        using var encoded=new MemoryStream();await using var body=await response.Content.ReadAsStreamAsync(lifetime.Token);var receipt=new LiveMp3Receipt();var copy=receipt.CopyAsync(body,encoded,lifetime.Token);
        using(var anchor=await client.GetFromJsonAsync<JsonDocument>($"/web/api/room-radio-clock?clock={clockId}")){if(anchor!.RootElement.GetProperty("session").GetString()!=key||anchor.RootElement.GetProperty("positionMs").GetDouble()<initial.AudioPositionMs)throw new Exception("Stream clock was not anchored to its actual opening");}
        var partIndex=0;var seenMix=false;var changes=new List<double>();var origin=DateTime.UtcNow;var deadline=origin.AddMinutes(5);
        while(partIndex<4&&DateTime.UtcNow<deadline)
        {
            await Task.Delay(250,lifetime.Token);var room=await State();if(room.ContinuousAudioKey!=key)throw new Exception("Automatic sequence replaced its stream identity");
            if(room.AudioPositionMs is not {} audioClock||audioClock<previousAudio-1)throw new Exception("Continuous audio clock moved backwards at handoff");previousAudio=audioClock;
            if(room.Mix!=null)seenMix=true;
            if(room.Track?.Id!=ids[partIndex])
            {
                if(!seenMix||room.Track?.Id!=ids[partIndex+1]||room.PositionMs<15500||room.PositionMs>18000)throw new Exception($"Incorrect automatic handoff {partIndex}: {room.Track?.Id}, {room.PositionMs}, mix={seenMix}");
                changes.Add((DateTime.UtcNow-origin).TotalSeconds);partIndex++;seenMix=false;Console.WriteLine($"HANDOFF {partIndex}/4 at {changes[^1]:0.00}s; incoming clock {room.PositionMs:0}ms; same HTTP stream");
                if(partIndex<4)await Command("markers",ids[partIndex],ids[partIndex+1]);
            }
        }
        if(partIndex!=4)throw new Exception("Automatic sequence did not finish four mixes");
        await Task.Delay(2000);lifetime.Cancel();try{await copy;}catch(OperationCanceledException){}
        if(receipt.Frames<1000||receipt.MaxDeficitMs>200)throw new Exception($"Live HTTP delivery starved by {receipt.MaxDeficitMs:0}ms / {receipt.Frames} MPEG frames");
        Console.WriteLine($"PASS: Actual live HTTP delivery retains audio ahead of wall time; maximum deficit {receipt.MaxDeficitMs:0}ms / {receipt.Frames} MPEG frames");
        var mp3=Path.Combine(directory,"sequence.mp3");await File.WriteAllBytesAsync(mp3,encoded.ToArray());var raw=Path.Combine(directory,"sequence.f32");
        var start=new ProcessStartInfo(settings.FfmpegPath){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};foreach(var arg in new[]{"-nostdin","-v","error","-y","-i",mp3,"-ac","1","-ar",rate.ToString(),"-f","f32le",raw})start.ArgumentList.Add(arg);
        using var decoder=Process.Start(start)!;var errors=decoder.StandardError.ReadToEndAsync();await decoder.WaitForExitAsync();if(decoder.ExitCode!=0)throw new Exception(await errors);var bytes=await File.ReadAllBytesAsync(raw);
        // Audio starts at the room position when the single HTTP request opens.
        // Every automatic handoff must retain signal across the rendered bridge.
        for(var part=0;part<4;part++)
        {
            var at=56+part*40-initial.PositionMs/1000;double minimum=double.MaxValue;
            for(var frame=(int)((at-.5)*rate);frame<(at+1)*rate;frame+=rate/100)
            {double power=0;for(var n=0;n<rate/100;n++){var value=BitConverter.ToSingle(bytes,(frame+n)*4);if(!float.IsFinite(value))throw new Exception("Non-finite streamed PCM");power+=value*value;}minimum=Math.Min(minimum,Math.Sqrt(power/(rate/100)));}
            if(minimum<.02)throw new Exception($"Silent window at handoff {part+1}: {minimum}");
        }
        Console.WriteLine("PASS: Five tracks / four automatically executed bass-trade transitions retain incoming position and one uninterrupted HTTP response");
        Console.WriteLine("PASS: Decoded audio has no 10-ms silent window at any handoff. Fixture: "+directory);
    }
}
