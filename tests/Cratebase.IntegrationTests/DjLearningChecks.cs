using Cratebase.Analysis;
using Cratebase.App.Desktop.Services;
using Cratebase.Core.Models;
using System.Diagnostics;
internal static class DjLearningChecks
{
    public static async Task RunAsync(){
        var dir=Path.Combine(Path.GetTempPath(),"Cratebase-dj-learning-"+Guid.NewGuid().ToString("N"));var recorder=new DjTelemetryRecorder(dir,"synthetic MIDI output");
        recorder.Bind(0,new(){Id=1,Title="A",Bpm=120,DurationMs=300000,GenreRaw="Techno"});recorder.Bind(1,new(){Id=2,Title="B",Bpm=120,DurationMs=300000,GenreRaw="Techno"});
        var origin=Stopwatch.GetTimestamp();void Send(int channel,int number,int value,int second)=>recorder.Receive(new(origin+second*Stopwatch.Frequency,176+channel,number,value,second*1000));
        void Position(int deck,double ms,int second){var position=(int)Math.Round(ms/300000*16383);Send(deck,30,position/128,second);Send(deck,62,position%128,second);}
        Send(0,20,127,0);Send(1,21,0,0);
        for(var second=0;second<=20;second++){Position(0,100000+second*1000,second);Position(1,second*1000,second);if(second==2)Send(1,20,127,second);if(second==12){Send(0,21,0,second);Send(1,21,127,second);}if(second==20)Send(0,20,0,second);}
        var example=recorder.LastDemonstration??throw new Exception("Mapped deck telemetry did not produce a demonstration");if(Math.Abs(example.StartA-102000)>30||Math.Abs(example.TradeA-112000)>30||Math.Abs(example.EndA-120000)>30)throw new Exception("Telemetry lost marker timing");
        await recorder.DisposeAsync();if(recorder.Dropped!=0||!File.ReadAllText(recorder.FilePath).Contains("demonstration"))throw new Exception("Telemetry log incomplete");
        var store=new DjLearningStore(dir);for(var i=0;i<3;i++)await store.SaveAsync(example with{Id=Guid.NewGuid(),Good=false});if(await store.PreferredBarsAsync("Techno","Techno",120)!=null)throw new Exception("Negative examples trained a positive preference");
        for(var i=0;i<3;i++)await store.SaveAsync(example with{Id=Guid.NewGuid(),Good=true});var preference=await store.PreferredBarsAsync("Techno","Techno",120);if(preference==null||Math.Abs(preference.Value-example.OverlapBars)>.1)throw new Exception("Reviewed style examples were not learned");if(await store.PreferredBarsAsync("Hardstyle","Hardstyle",150)!=null)throw new Exception("Style leaked across genres");
        Console.WriteLine("PASS: 14-bit deck positions, full continuous MIDI values and bass/fader handoff produce local reviewed learning examples; negatives and unrelated genres do not authorize a style preference.");
    }
}
