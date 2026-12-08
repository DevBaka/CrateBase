using System.Buffers.Binary;
using System.Diagnostics;

/// <summary>Measures delivery, not just a gapless concatenation after decoding.
/// Frame durations are read independently from the received MPEG-1 Layer-III headers.</summary>
internal sealed class LiveMp3Receipt
{
    private readonly MemoryStream pending=new();private long firstAt;private double audioMs;
    public double MaxDeficitMs{get;private set;}public int Frames{get;private set;}
    public async Task CopyAsync(Stream source,Stream destination,CancellationToken ct)
    {
        var bytes=new byte[4096];int count;
        while((count=await source.ReadAsync(bytes,ct))>0){Observe(bytes.AsSpan(0,count));await destination.WriteAsync(bytes.AsMemory(0,count),ct);}
    }
    private void Observe(ReadOnlySpan<byte> bytes)
    {
        var now=Stopwatch.GetTimestamp();if(firstAt!=0)MaxDeficitMs=Math.Max(MaxDeficitMs,Stopwatch.GetElapsedTime(firstAt,now).TotalMilliseconds-audioMs);
        pending.Position=pending.Length;pending.Write(bytes);var data=pending.GetBuffer();var index=0;var size=(int)pending.Length;
        int[] bitrates=[0,32,40,48,56,64,80,96,112,128,160,192,224,256,320,0];int[] rates=[44100,48000,32000];
        while(index+4<=size)
        {
            var header=BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(index,4));var rate=(int)((header>>10)&3);var bitrate=bitrates[(header>>12)&15];
            if((header&0xffe00000)!=0xffe00000||((header>>19)&3)!=3||((header>>17)&3)!=1||rate>=3||bitrate==0){index++;continue;}
            var length=144000*bitrate/rates[rate]+(int)((header>>9)&1);if(index+length>size)break;
            Frames++;audioMs+=1152*1000d/rates[rate];index+=length;if(firstAt==0)firstAt=now;
        }
        if(index>0){data.AsSpan(index,size-index).CopyTo(data);pending.SetLength(size-index);}
    }
}
