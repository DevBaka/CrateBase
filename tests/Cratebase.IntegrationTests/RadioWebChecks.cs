using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Cratebase.Data.Repositories;
using Cratebase.Server;
internal static class RadioWebChecks
{
    public static async Task RunAsync(HttpClient client,HttpClient readOnly,Collaboration collab,TrackRepository tracks,PlaylistRepository lists,long root,long playlist,long a,string directory,ServerSettings settings,bool mixed=false)
    {
        settings.ContinuousRoomAudioEnabled=true;const int rate=44100;
        void Write(string path,int frequency){using var w=new BinaryWriter(File.Create(path));var n=rate*(mixed?40:8);w.Write("RIFF"u8);w.Write(36+n*2);w.Write("WAVEfmt "u8);w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(rate);w.Write(rate*2);w.Write((short)2);w.Write((short)16);w.Write("data"u8);w.Write(n*2);for(var i=0;i<n;i++)w.Write((short)(mixed?7000*Math.Sin(2*Math.PI*(frequency==440?45:90)*i/rate)+2500*Math.Sin(2*Math.PI*(frequency==440?1000:2000)*i/rate):9000*Math.Sin(2*Math.PI*frequency*i/rate)));}
        Write(Path.Combine(directory,"public.wav"),440);Write(Path.Combine(directory,"b.wav"),880);
        var first=(await tracks.GetByIdAsync(a))!;first.DurationMs=mixed?40000:9000;await tracks.UpdateBatchAsync([first]);
        var b=await tracks.UpsertAsync(new(){LibraryRootId=root,RelativePath="b.wav",Title="Second",Artist="Fixture",DurationMs=mixed?40000:0,Bpm=128,Format="wav"});await lists.AddTracksAsync(playlist,[b]);
        async Task Command(string action,long? id=null,string? style=null,RoomMixMarkers? markers=null)
        {var room=await client.GetFromJsonAsync<CollabRoomState>("/web/api/room");using var request=new HttpRequestMessage(HttpMethod.Post,"/web/api/room"){Content=JsonContent.Create(new CollabRoomCommand(action,room!.Revision,Guid.NewGuid(),id,MixStyle:style,Markers:markers,ExpectedNextTrackId:b))};request.Headers.Add("X-Cratebase-Web","1");request.Headers.Add("Origin",client.BaseAddress!.GetLeftPart(UriPartial.Authority));using var response=await client.SendAsync(request);response.EnsureSuccessStatusCode();}
        await Command("play",a);await Command("enqueue",b);await Command("automix",style:"short");
        if(mixed)
        {
            await Command("markers",a,markers:new(12000,20000,28000,1000));
            var until=DateTime.UtcNow.AddSeconds(8);CollabRoomState? ready=null;
            while(DateTime.UtcNow<until){ready=await client.GetFromJsonAsync<CollabRoomState>("/web/api/room");if(ready?.Mix!=null)break;await Task.Delay(100);}
            Check(ready?.Mix!=null,"A rendered bass-trade transition is published before its start");
        }
        var initial=(await client.GetFromJsonAsync<CollabRoomState>("/web/api/room"))!;var key=initial.ContinuousAudioKey??throw new Exception("No continuous session key");var endpoint=$"/web/api/room-radio/{key}?bitrate=320";
        if(!mixed)Check(initial.Track?.DurationMs==8000,"Actual file duration overrides incorrect nonzero library duration before the gapless handoff");
        using var denied=await readOnly.GetAsync(endpoint);Check(denied.StatusCode==HttpStatusCode.Forbidden,"Continuous radio requires both streaming and shared-listening rights");
        using(var browserOwner=await client.GetAsync($"/api/listening/radio/{key}?root={initial.RootId}"))Check(browserOwner.StatusCode==HttpStatusCode.Unauthorized,"A browser invitation cannot invoke the native-owner radio endpoint");
        await collab.EnableSharedAsync(initial.RootId!.Value,Path.Combine(directory,"native-shared"));
        using(var owner=new HttpClient{BaseAddress=client.BaseAddress})
        {
            owner.DefaultRequestHeaders.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",settings.AccessKey);
            using var nativeAudio=await owner.GetAsync($"/api/listening/radio/{key}?root={initial.RootId}",HttpCompletionOption.ResponseHeadersRead);
            nativeAudio.EnsureSuccessStatusCode();Check(nativeAudio.Content.Headers.ContentType?.MediaType=="audio/mpeg","Authenticated Android/native clients can open the same continuous room audio");
        }
        using var lifetime=new CancellationTokenSource(TimeSpan.FromSeconds(mixed?50:25));using var responseAudio=await client.GetAsync(endpoint,HttpCompletionOption.ResponseHeadersRead,lifetime.Token);responseAudio.EnsureSuccessStatusCode();
        Check(responseAudio.Content.Headers.ContentType?.MediaType=="audio/mpeg"&&responseAudio.Headers.CacheControl?.NoStore==true,"Live audio is streamed as uncached MP3 rather than a per-track download");
        using var encoded=new MemoryStream();await using var body=await responseAudio.Content.ReadAsStreamAsync(lifetime.Token);var receipt=new LiveMp3Receipt();var copy=receipt.CopyAsync(body,encoded,lifetime.Token);
        await Task.Delay(mixed?29500:9500,lifetime.Token);var next=(await client.GetFromJsonAsync<CollabRoomState>("/web/api/room",lifetime.Token))!;
        Check(next.Track?.Id==b&&next.ContinuousAudioKey==key,"Automatic track advance retains the same live stream identity");
        await Task.Delay(1500,lifetime.Token);var grant=(await collab.ReadAsync()).Grants.Single(g=>g.Label=="Web friend");await collab.RevokeAsync(grant.Id);
        await copy.WaitAsync(TimeSpan.FromSeconds(4));Check(encoded.Length>20000,"Revoking a listener terminates an already open live stream");
        Check(receipt.Frames>100&&receipt.MaxDeficitMs<200,$"Received MPEG frames stay ahead of actual wall-time playback (maximum deficit {receipt.MaxDeficitMs:0} ms)");
        var mp3=Path.Combine(directory,"radio.mp3");await File.WriteAllBytesAsync(mp3,encoded.ToArray());var raw=Path.Combine(directory,"radio.f32");
        var start=new ProcessStartInfo(settings.FfmpegPath){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};foreach(var arg in new[]{"-nostdin","-v","error","-y","-i",mp3,"-ac","1","-ar",rate.ToString(),"-f","f32le",raw})start.ArgumentList.Add(arg);
        using var decoder=Process.Start(start)!;var errors=decoder.StandardError.ReadToEndAsync();await decoder.WaitForExitAsync();if(decoder.ExitCode!=0)throw new Exception(await errors);var bytes=await File.ReadAllBytesAsync(raw);
        double Amplitude(double seconds,double frequency){double re=0,im=0;var offset=(int)(seconds*rate);var count=rate*2;for(var i=0;i<count;i++){var sample=BitConverter.ToSingle(bytes,(offset+i)*4);re+=sample*Math.Cos(2*Math.PI*frequency*i/rate);im+=sample*Math.Sin(2*Math.PI*frequency*i/rate);}return 2*Math.Sqrt(re*re+im*im)/count;}
        if(!mixed)Check(bytes.Length>rate*10*4&&Amplitude(2,440)>.2&&Amplitude(9,880)>.2,"One HTTP response contains actual decoded audio from both successive songs");
        else
        {
            Check(Amplitude(14-initial.PositionMs/1000,45)>.15&&Amplitude(14-initial.PositionMs/1000,90)<.001&&Amplitude(23-initial.PositionMs/1000,90)>.15&&Amplitude(23-initial.PositionMs/1000,45)<.001,"Actual HTTP audio contains the planned isolated bass handoff, not two sequential originals");
        }
        var handoff=(mixed?28d:8d)-initial.PositionMs/1000;var minimum=double.MaxValue;for(var offset=(int)((handoff-.5)*rate);offset<(handoff+1)*rate;offset+=rate/100){double power=0;for(var i=0;i<rate/100;i++){var v=BitConverter.ToSingle(bytes,(offset+i)*4);power+=v*v;}minimum=Math.Min(minimum,Math.Sqrt(power/(rate/100)));}
        Check(minimum>(mixed?.02:.1),"Decoded live output has no 10-ms silence window across the track handoff");
        Console.WriteLine("Radio fixture: "+directory);
    }
    private static void Check(bool result,string text){if(!result)throw new Exception(text);Console.WriteLine("PASS: "+text);}
}



