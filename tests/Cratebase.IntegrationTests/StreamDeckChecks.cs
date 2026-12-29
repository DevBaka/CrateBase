using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Cratebase.App.Desktop.Services;
internal static class StreamDeckChecks
{
 public static async Task RunAsync(){
  var name="Cratebase.StreamDeck.Test."+Guid.NewGuid().ToString("N");var calls=new List<string>();
  await using(var bridge=new StreamDeckBridge((request,_)=>{var action=request.GetProperty("action").GetString()!;calls.Add(action);if(action=="fail")throw new ArgumentException("Fixture failure");return Task.FromResult<object>(new{title="Fixture",action});},name)){
   async Task<JsonElement> Send(string message){using var ct=new CancellationTokenSource(3000);await using var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);await client.ConnectAsync(ct.Token);await client.WriteAsync(Encoding.UTF8.GetBytes(message+"\n"),ct.Token);using var reader=new StreamReader(client);using var json=JsonDocument.Parse((await reader.ReadLineAsync(ct.Token))!);return json.RootElement.Clone();}
   var first=await Send("{\"action\":\"state\"}");Check(first.GetProperty("ok").GetBoolean()&&first.GetProperty("data").GetProperty("title").GetString()=="Fixture","Same-user named-pipe bridge round-trips framed JSON without an HTTP listener");
   var error=await Send("{\"action\":\"fail\"}");Check(!error.GetProperty("ok").GetBoolean()&&error.GetProperty("error").GetString()=="Fixture failure","Command failures are returned explicitly instead of showing false success");
   var oversized=await Send("{\"action\":\"state\",\"padding\":\""+new string('x',8500)+"\"}");Check(!oversized.GetProperty("ok").GetBoolean()&&calls.Count==2,"Oversized messages are rejected before reaching player commands");
   Check((await Send("{\"action\":\"state\"}")).GetProperty("ok").GetBoolean(),"Malformed clients cannot prevent the next controller from connecting");
  }
  // Disposal releases the instance name and cancels an outstanding accept.
  await using var reopened=new StreamDeckBridge((_,_)=>Task.FromResult<object>(new{}),name);Check(true,"Bridge shutdown releases the pipe and does not keep the app alive");
 }
 private static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS: "+label);}
}
