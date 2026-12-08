using System.Net.Http.Json;
using System.Reflection;
using Cratebase.Core.Models;
using Cratebase.Data.Repositories;
using Cratebase.Server;
internal static class LateMixRoomChecks
{
    public static async Task RunAsync(HttpClient client,Collaboration collab,TrackRepository tracks,PlaylistRepository lists,long library,long room,long playlist,long id,string path,string directory,ServerSettings settings)
    {
        using(var w=new BinaryWriter(File.Create(path))){const int samples=8000*200;w.Write("RIFF"u8);w.Write(36+samples*2);w.Write("WAVEfmt "u8);w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(8000);w.Write(16000);w.Write((short)2);w.Write((short)16);w.Write("data"u8);w.Write(samples*2);w.Write(new byte[samples*2]);}
        await tracks.UpsertAsync(new(){LibraryRootId=library,RelativePath="public.wav",Title="Outgoing",DurationMs=200000,Bpm=120,Format="wav"});
        var next=await tracks.UpsertAsync(new(){LibraryRootId=library,RelativePath="incoming.wav",Title="Incoming",DurationMs=200000,Bpm=120,Format="wav"});File.Copy(path,Path.Combine(directory,"incoming.wav"));await lists.AddTracksAsync(playlist,[next]);
        async Task<CollabRoomState> State()=> (await client.GetFromJsonAsync<CollabRoomState>("/web/api/room"))!;
        async Task Command(string action,long? track=null,double? position=null){var s=await State();using var message=new HttpRequestMessage(HttpMethod.Post,"/web/api/room"){Content=JsonContent.Create(new CollabRoomCommand(action,s.Revision,Guid.NewGuid(),track,PositionMs:position,OutputDevice:action=="output"?"desktop":null))};message.Headers.Add("X-Cratebase-Web","1");message.Headers.Add("Origin",client.BaseAddress!.GetLeftPart(UriPartial.Authority));(await client.SendAsync(message)).EnsureSuccessStatusCode();}
        await Command("play",id);await Command("enqueue",next);await Command("seek",position:102000);await Command("pause");
        var dictionary=typeof(Collaboration).GetField("rooms",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(collab)!;
        var privateRoom=dictionary.GetType().GetProperty("Item")!.GetValue(dictionary,[room])!;
        void Set(string field,object value)=>privateRoom.GetType().GetField(field)!.SetValue(privateRoom,value);
        Set("MixStyle","genre");Set("MixNext",next);Set("MixKey","late-fixture");
        Cratebase.Analysis.StemSection[] rhythm=[new(0,200000,"Rhythmus",0,.8)];
        var original=new RoomMixInfo("late-fixture",next,new(100000,164000,196000,0),1,"genre","Verified",id,BpmA:120,BpmB:120,OverlapBars:48,BeatSyncVerified:true,SectionsA:rhythm,SectionsB:rhythm);
        var mixFile=Path.Combine(directory,"already-rendered.wav");File.Copy(path,mixFile);Set("MixJob",Task.FromResult(new RoomMixResult(original,mixFile,[],[],200000,200000)));
        var recovered=await State();if(recovered.Mix?.Markers.StartMs!=132000||recovered.Mix.OverlapBars!=32)throw new Exception("A completed late mix remains stranded in the real room");
        settings.AllowHostRoomPlayback=true;
        // Inspect the same selection used by native and radio output without enabling speakers.
        await collab.EnableSharedAsync(room,Path.Combine(directory,"shared"));var cache=new StreamCache(Path.Combine(directory,"streams"));
        if((await collab.NativeRoomAsync(cache,settings,null,default,room)).Mix?.Key!="late-fixture")throw new Exception("Native room lost the recovered mix");
        await Command("output");var pending=await collab.ReadHostRoom(cache,settings,default);
        if(pending?.Path!=path||pending.Value.Continuation?.AtPositionMs!=132000||pending.Value.Continuation.Path!=mixFile)throw new Exception("Native audio failed to schedule the actual rendered file at the later phrase");
        await Command("seek",position:140000);var active=await State();if(active.Mix?.Key!="late-fixture")throw new Exception("Recovered mix is not active at its rescheduled entry");
        if((await collab.ReadHostRoom(cache,settings,default))?.Path!=mixFile)throw new Exception("Native output retained the original instead of using the prepared mix");
        await Command("seek",position:195900);await Command("resume");await Task.Delay(250);var handoff=await State();
        if(handoff.Track?.Id!=next||handoff.PositionMs<95000||handoff.PositionMs>97000)throw new Exception("Recovered mix restarted incoming track at zero or corrupted the handoff clock");
        Console.WriteLine("PASS: Real web/native room activates a late verified mix, retains it during playback and hands off at the correct incoming source position instead of zero");
    }
}
