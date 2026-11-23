using System.Net;
using System.Text.Json;
namespace Cratebase.Server;
public sealed partial class CollaborationClient
{
    private async Task<HttpResponseMessage> SendEncryptedAsync(CollabConnection peer,string address,string route,CancellationToken ct,HttpMethod? method,object? body,string? revision,Guid? operation,string? range)
    {
        var id=Guid.NewGuid();var key=CollabEncryption.Key(peer.Key);
        var plain=JsonSerializer.SerializeToUtf8Bytes(new CollabSealedRequest(id,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),peer.Key,(method??HttpMethod.Get).Method,route,body==null?[]:JsonSerializer.SerializeToUtf8Bytes(body,CollabEncryption.Json),revision,operation?.ToString("N"),range),CollabEncryption.Json);
        if(plain.Length>65508)throw new ArgumentException("Aktion zu groß; weniger Tracks auf einmal übernehmen.");
        using var request=new HttpRequestMessage(HttpMethod.Post,new Uri(new Uri(address),"api/collab/v1/sealed/"+CollabEncryption.Selector(peer.Key)));
        request.Headers.Add("X-Cratebase-Request",id.ToString("N"));request.Content=new ByteArrayContent(CollabEncryption.Seal(key,plain,id,-1));
        var outer=request.RequestUri!.Scheme=="cratebase+peer"?await (await store.GetInternetAsync(ct)).SendAsync(request,ct):await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
        try
        {
            Check(outer);var input=await outer.Content.ReadAsStreamAsync(ct);
            var header=await CollabEncryption.ReadFrame(input,key,id,0,ct);
            var metadata=JsonSerializer.Deserialize<CollabSealedResponse>(header,CollabEncryption.Json)??throw new IOException("Verschlüsselte Antwort fehlt.");
            var response=new HttpResponseMessage((HttpStatusCode)metadata.Status){Content=new SealedContent(new CollabEncryption.Reader(input,key,id,1),outer)};
            foreach(var (name,value) in metadata.Headers)if(!response.Headers.TryAddWithoutValidation(name,value))response.Content.Headers.TryAddWithoutValidation(name,value);
            return response;
        }
        catch{outer.Dispose();throw;}
    }
    private sealed class SealedContent(Stream stream,HttpResponseMessage outer):StreamContent(stream)
    {protected override void Dispose(bool disposing){base.Dispose(disposing);if(disposing)outer.Dispose();}}
}
