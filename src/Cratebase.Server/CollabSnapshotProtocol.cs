using System.Buffers.Binary;
using System.Text.Json;
namespace Cratebase.Server;
public static class CollabSnapshotProtocol
{
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    public static async Task WriteAsync(Stream stream,CollabSnapshotPacket packet,CancellationToken ct)
    {var bytes=JsonSerializer.SerializeToUtf8Bytes(packet,Json);if(bytes.Length>16*1024*1024)throw new IOException("Snapshot-Block zu groß.");var header=new byte[4];BinaryPrimitives.WriteInt32LittleEndian(header,bytes.Length);await stream.WriteAsync(header,ct);await stream.WriteAsync(bytes,ct);}
    public static async Task<CollabSnapshotPacket> ReadAsync(Stream stream,CancellationToken ct)
    {
        using var idle=CancellationTokenSource.CreateLinkedTokenSource(ct);idle.CancelAfter(TimeSpan.FromSeconds(45));
        var header=new byte[4];await stream.ReadExactlyAsync(header,idle.Token);var size=BinaryPrimitives.ReadInt32LittleEndian(header);
        if(size is <1 or >16*1024*1024)throw new IOException("Ungültige Snapshot-Blockgröße.");
        var bytes=new byte[size];await stream.ReadExactlyAsync(bytes,idle.Token);return JsonSerializer.Deserialize<CollabSnapshotPacket>(bytes,Json)??throw new IOException("Snapshot-Block fehlt.");
    }
}
