using System.Diagnostics;
using System.Text.Json;
using System.Threading.Channels;
using Cratebase.Analysis;
using Cratebase.Core.Models;
namespace Cratebase.App.Desktop.Services;
/// <summary>Explicit local recording of Traktor MIDI OUT. Does not hook or control Traktor.</summary>
public sealed class DjTelemetryRecorder:IAsyncDisposable
{
    private readonly Channel<string> packets=Channel.CreateBounded<string>(new BoundedChannelOptions(8192){SingleReader=true,FullMode=BoundedChannelFullMode.Wait});
    private readonly StreamWriter writer;private readonly Task writing;private readonly long origin=Stopwatch.GetTimestamp();private readonly object gate=new();private long dropped;private bool stopped;
    private sealed class Deck{public Track? Track;public double Volume,Low=1,Position,Tempo=1;public long PositionAt;public bool Known,Playing=true;public int Msb,Lsb;}
    private readonly Deck[] decks=[new(),new()];private (double A,double B,double Trade,long Started)? mix;
    public DjDemonstration? LastDemonstration{get;private set;}public long Dropped=>Interlocked.Read(ref dropped);public string FilePath{get;}
    public DjTelemetryRecorder(string directory,string device){Directory.CreateDirectory(directory);FilePath=Path.Combine(directory,DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")+".jsonl");writer=new(FilePath);writer.WriteLine(JsonSerializer.Serialize(new{kind="header",version=1,startedUtc=DateTime.UtcNow,frequency=Stopwatch.Frequency,origin,device,mapping="channels 1/2: CC20 volume, CC21 bass, CC22 tempo +-8%, CC23 play, CC30/62 position MSB/LSB"}));writing=Task.Run(async()=>{await foreach(var line in packets.Reader.ReadAllAsync())await writer.WriteLineAsync(line);await writer.FlushAsync();});}
    private void Append(object value){if(!packets.Writer.TryWrite(JsonSerializer.Serialize(value)))Interlocked.Increment(ref dropped);}
    public void Bind(int deck,Track track){if(deck is <0 or >1)throw new ArgumentOutOfRangeException(nameof(deck));lock(gate){if(stopped)return;decks[deck].Track=track;decks[deck].Known=false;mix=null;Append(new{kind="track",ticks=Stopwatch.GetTimestamp()-origin,deck,track.Id,track.Title,track.Artist,track.Bpm,track.DurationMs,track.GenreRaw});}}
    private static double Position(Deck d,long now)=>d.Position+(d.Playing?(now-d.PositionAt)*1000d/Stopwatch.Frequency*d.Tempo:0);
    public void Receive(MidiPacket packet){lock(gate){if(stopped)return;Append(new{kind="midi",ticks=packet.TimestampTicks-origin,packet.Status,packet.Number,packet.Value,packet.DeviceMilliseconds});var channel=packet.Status&15;if(channel>1||(packet.Status&240)!=176)return;var d=decks[channel];var now=packet.TimestampTicks;var value=packet.Value/127d;
        switch(packet.Number){case 20:d.Volume=value;break;case 21:d.Low=value;break;case 22:d.Tempo=1+(value-.5)*.16;break;case 23:d.Position=Position(d,now);d.PositionAt=now;d.Playing=packet.Value>=64;break;case 30:d.Msb=packet.Value;return;case 62:d.Lsb=packet.Value;if(d.Track==null)return;d.Position=(d.Msb*128+d.Lsb)/16383d*d.Track.DurationMs;d.PositionAt=now;d.Known=true;break;}
        var a=decks[0];var b=decks[1];if(a.Track?.Bpm is not >40||b.Track?.Bpm is not >40||!a.Known||!b.Known||now-a.PositionAt>Stopwatch.Frequency*3||now-b.PositionAt>Stopwatch.Frequency*3)return;
        if(mix==null&&a.Volume>.1&&b.Volume>.1)mix=(Position(a,now),Position(b,now),double.NaN,now);
        if(mix is {} current){if(double.IsNaN(current.Trade)&&b.Low>=.75&&a.Low<=.25){current.Trade=Position(a,now);mix=current;}if(a.Volume<.05&&b.Volume>.1){if(!double.IsNaN(current.Trade)&&Position(a,now)>current.Trade){LastDemonstration=new(Guid.NewGuid(),DateTime.UtcNow,"traktor-midi-out",a.Track.GenreRaw??"",b.Track.GenreRaw??"",a.Track.Bpm.Value,b.Track.Bpm.Value,current.A,current.B,current.Trade,Position(a,now));Append(new{kind="demonstration",example=LastDemonstration});}mix=null;}}
    }}
    public async ValueTask DisposeAsync(){lock(gate){if(stopped)return;stopped=true;packets.Writer.TryComplete();}try{await writing;}finally{await writer.WriteLineAsync(JsonSerializer.Serialize(new{kind="end",dropped=Dropped,complete=Dropped==0}));await writer.DisposeAsync();}}
}
