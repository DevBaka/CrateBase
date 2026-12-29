using System.IO.Pipes;
using System.Text;
using System.Text.Json;
namespace Cratebase.App.Desktop.Services;

/// <summary>Same-user local IPC; no HTTP port, shared-listening grant or library key.</summary>
public sealed class StreamDeckBridge : IAsyncDisposable
{
    private readonly CancellationTokenSource stop=new();
    private readonly Func<JsonElement,CancellationToken,Task<object>> handle;
    private readonly Task loop;
    public static string DefaultPipeName=>"Cratebase.StreamDeck."+System.Text.RegularExpressions.Regex.Replace(Environment.UserName,"[^a-zA-Z0-9._-]","_");
    public StreamDeckBridge(Func<JsonElement,CancellationToken,Task<object>> handle,string? pipeName=null){this.handle=handle;loop=Task.Run(()=>RunAsync(pipeName??DefaultPipeName));}
    private async Task RunAsync(string pipeName){
        while(!stop.IsCancellationRequested){
            try{
                await using var pipe=new NamedPipeServerStream(pipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop.Token);
                using var budget=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);budget.CancelAfter(TimeSpan.FromSeconds(8));
                object response;
                try{
                    using var bytes=new MemoryStream();var buffer=new byte[1024];var ended=false;
                    while(!ended){var count=await pipe.ReadAsync(buffer,budget.Token);if(count==0)throw new IOException("Unvollständige Anfrage.");var newline=Array.IndexOf(buffer,(byte)'\n',0,count);var used=newline<0?count:newline;if(bytes.Length+used>8192)throw new ArgumentException("Anfrage zu groß.");bytes.Write(buffer,0,used);ended=newline>=0;}
                    using var json=JsonDocument.Parse(bytes.ToArray());var data=await handle(json.RootElement.Clone(),budget.Token);response=new{ok=true,data};
                }catch(Exception ex) when(ex is not OperationCanceledException){response=new{ok=false,error=ex.Message};}
                var output=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(response,new JsonSerializerOptions(JsonSerializerDefaults.Web))+"\n");await pipe.WriteAsync(output,budget.Token);await pipe.FlushAsync(budget.Token);
            }catch(OperationCanceledException) when(stop.IsCancellationRequested){break;}
            catch(Exception ex) when(ex is IOException or OperationCanceledException or UnauthorizedAccessException){try{await Task.Delay(150,stop.Token);}catch(OperationCanceledException){break;}}
        }
    }
    public async ValueTask DisposeAsync(){stop.Cancel();try{await loop;}catch(OperationCanceledException){}stop.Dispose();}
}
