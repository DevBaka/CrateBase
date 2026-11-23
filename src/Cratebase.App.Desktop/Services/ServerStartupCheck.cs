using System.Net;
using System.Net.Sockets;
using System.Net.Http.Json;
using System.Text.Json;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Scanning;
using Cratebase.Server;
using Cratebase.Tagging;

namespace Cratebase.App.Desktop.Services;

/// <summary>Exercises the actual published executable and its bundled ASP.NET dependencies, using isolated data.</summary>
internal static class ServerStartupCheck
{
    public static async Task<int> RunAsync(string resultFile)
    {
        try
        {
            var dir=Path.Combine(Path.GetTempPath(),"Cratebase-published-server-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
            var factory=new SqliteConnectionFactory(Path.Combine(dir,"test.db"));DatabaseInitializer.EnsureCreated(factory);
            var tracks=new TrackRepository(factory);var roots=new LibraryRootRepository(factory);var lists=new PlaylistRepository(factory);var query=new LibraryQuery(factory);
            var actions=new TargetActions(tracks,roots,lists,new TagLibTagReader(),query);var favorites=new JsonFavoriteProfileStore(Path.Combine(dir,"favorites.json"));
            var socket=new TcpListener(IPAddress.Loopback,0);socket.Start();var port=((IPEndPoint)socket.LocalEndpoint).Port;socket.Stop();
            await using var server=new LibraryServer(tracks,roots,lists,query,actions,favorites,Path.Combine(dir,"streams"),collaborationState:new WorkspaceStateStore(factory));
            await server.StartAsync(new(){Port=port,WebEnabled=true,WebAllowHttp=true});
            using var http=new HttpClient{Timeout=TimeSpan.FromSeconds(5)};var response=await http.GetAsync($"http://127.0.0.1:{port}/web/");var html=await response.Content.ReadAsStringAsync();
            if(!response.IsSuccessStatusCode||!html.Contains("CRATEBASE",StringComparison.Ordinal))throw new IOException("WebUI antwortet nicht aus dem veröffentlichten Programm.");
            var key=await server.Collaboration!.InviteAsync(0,"Startup test",new(),DateTime.UtcNow.AddMinutes(5),true);
            var address=$"http://127.0.0.1:{port}";using var login=new HttpRequestMessage(HttpMethod.Post,address+"/web/login"){Content=JsonContent.Create(new{invitation=CollabPairing.Encode(new(address,key))})};login.Headers.Add("Origin",address);login.Headers.Add("X-Cratebase-Web","1");
            (await http.SendAsync(login)).EnsureSuccessStatusCode();await server.StopAsync();await server.StartAsync(new(){Port=port,WebEnabled=true,WebAllowHttp=true});
            (await http.GetAsync(address+"/web/session")).EnsureSuccessStatusCode();
            await File.WriteAllTextAsync(resultFile,JsonSerializer.Serialize(new{success=true,status=(int)response.StatusCode,directory=dir}));return 0;
        }
        catch(Exception ex){await File.WriteAllTextAsync(resultFile,JsonSerializer.Serialize(new{success=false,error=ex.ToString()}));return 1;}
    }
}
