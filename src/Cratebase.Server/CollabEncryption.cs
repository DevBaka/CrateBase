using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace Cratebase.Server;

// Per-invitation keys; authenticated, ordered response frames and an authenticated EOF.
// The relay sees only the public selector, ciphertext lengths and timing, never the bearer key.
public static class CollabEncryption
{
    internal static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    public static byte[] Key(string secret)=>SHA256.HashData(Encoding.UTF8.GetBytes("Cratebase/Collab/E2E/v1/"+secret));
    public static string Selector(string secret)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
    private static byte[] Aad(Guid request,long sequence)=>Encoding.ASCII.GetBytes($"Cratebase/Collab/v1/{request:N}/{sequence}");
    public static byte[] Seal(byte[] key,ReadOnlySpan<byte> plain,Guid request,long sequence)
    {
        var result=new byte[28+plain.Length];RandomNumberGenerator.Fill(result.AsSpan(0,12));
        using var aes=new AesGcm(key,16);aes.Encrypt(result.AsSpan(0,12),plain,result.AsSpan(28),result.AsSpan(12,16),Aad(request,sequence));return result;
    }
    public static byte[] Open(byte[] key,ReadOnlySpan<byte> sealedBytes,Guid request,long sequence)
    {
        if(sealedBytes.Length<28)throw new IOException("Verschlüsselte Nachricht unvollständig.");
        var plain=new byte[sealedBytes.Length-28];using var aes=new AesGcm(key,16);
        try{aes.Decrypt(sealedBytes[..12],sealedBytes[28..],sealedBytes.Slice(12,16),plain,Aad(request,sequence));}
        catch(CryptographicException ex){throw new IOException("Verschlüsselte Nachricht konnte nicht authentifiziert werden.",ex);}return plain;
    }
    internal static async Task<byte[]> ReadFrame(Stream input,byte[] key,Guid request,long sequence,CancellationToken ct)
    {
        var header=new byte[4];await input.ReadExactlyAsync(header,ct);var size=BinaryPrimitives.ReadInt32LittleEndian(header);
        if(size is <28 or >65564)throw new IOException("Ungültiger verschlüsselter Block.");var buffer=new byte[size];await input.ReadExactlyAsync(buffer,ct);return Open(key,buffer,request,sequence);
    }
    public sealed class Writer(Stream inner,byte[] key,Guid request):Stream
    {
        private long sequence;private bool completed;
        public async Task FinishAsync(CancellationToken ct){if(completed)return;await Frame(ReadOnlyMemory<byte>.Empty,ct);completed=true;}
        private async ValueTask Frame(ReadOnlyMemory<byte> plain,CancellationToken ct)
        {
            var encrypted=Seal(key,plain.Span,request,sequence++);var header=new byte[4];BinaryPrimitives.WriteInt32LittleEndian(header,encrypted.Length);
            await inner.WriteAsync(header,ct);await inner.WriteAsync(encrypted,ct);
        }
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,CancellationToken ct=default)
        {if(completed)throw new IOException("Übertragung bereits abgeschlossen.");while(buffer.Length>0){var take=Math.Min(65536,buffer.Length);await Frame(buffer[..take],ct);buffer=buffer[take..];}}
        public override void Write(byte[] b,int o,int n)=>WriteAsync(b.AsMemory(o,n)).AsTask().GetAwaiter().GetResult();
        public override Task WriteAsync(byte[] b,int o,int n,CancellationToken ct)=>WriteAsync(b.AsMemory(o,n),ct).AsTask();
        public override bool CanRead=>false;public override bool CanWrite=>true;public override bool CanSeek=>false;
        public override long Length=>throw new NotSupportedException();public override long Position{get=>throw new NotSupportedException();set=>throw new NotSupportedException();}
        public override void Flush()=>inner.Flush();public override Task FlushAsync(CancellationToken ct)=>inner.FlushAsync(ct);
        public override int Read(byte[] b,int o,int n)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long v)=>throw new NotSupportedException();
    }
    public sealed class Reader(Stream inner,byte[] key,Guid request,long initialSequence=0):Stream
    {
        private long sequence=initialSequence;private byte[] buffer=[];private int offset;private bool eof;
        public override async ValueTask<int> ReadAsync(Memory<byte> target,CancellationToken ct=default)
        {
            if(target.Length==0||eof)return 0;
            if(offset==buffer.Length){buffer=await ReadFrame(inner,key,request,sequence++,ct);offset=0;if(buffer.Length==0){eof=true;return 0;}}
            var count=Math.Min(target.Length,buffer.Length-offset);buffer.AsMemory(offset,count).CopyTo(target);offset+=count;return count;
        }
        public override int Read(byte[] b,int o,int n)=>ReadAsync(b.AsMemory(o,n)).AsTask().GetAwaiter().GetResult();
        public override Task<int> ReadAsync(byte[] b,int o,int n,CancellationToken ct)=>ReadAsync(b.AsMemory(o,n),ct).AsTask();
        protected override void Dispose(bool disposing){if(disposing)inner.Dispose();base.Dispose(disposing);}
        public override bool CanRead=>true;public override bool CanWrite=>false;public override bool CanSeek=>false;
        public override long Length=>throw new NotSupportedException();public override long Position{get=>throw new NotSupportedException();set=>throw new NotSupportedException();}
        public override void Flush(){}public override void Write(byte[] b,int o,int n)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long v)=>throw new NotSupportedException();
    }
}
internal sealed record CollabSealedRequest(Guid Id,long UnixTime,string Key,string Method,string Route,byte[] Body,string? Revision,string? Operation,string? Range);
internal sealed record CollabSealedResponse(int Status,Dictionary<string,string> Headers);
