using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Cratebase.Core.Models;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Scanning;
using Cratebase.Server;
using Cratebase.Tagging;
internal static class CollabInternetChecks
{
    public static async Task RunAsync(bool relayOnly)
    {
        var work=Path.Combine(Path.GetTempPath(),"Cratebase-internet-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(work);
        var ownerFactory=new SqliteConnectionFactory(Path.Combine(work,"owner.db"));var friendFactory=new SqliteConnectionFactory(Path.Combine(work,"friend.db"));DatabaseInitializer.EnsureCreated(ownerFactory);DatabaseInitializer.EnsureCreated(friendFactory);
        var tracks=new TrackRepository(ownerFactory);var roots=new LibraryRootRepository(ownerFactory);var lists=new PlaylistRepository(ownerFactory);var query=new LibraryQuery(ownerFactory);var state=new WorkspaceStateStore(ownerFactory);
        var file=Path.Combine(work,"song.wav");using(var w=new BinaryWriter(File.Create(file))){const int samples=44100*8;w.Write("RIFF"u8);w.Write(36+samples*2);w.Write("WAVEfmt "u8);w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(44100);w.Write(88200);w.Write((short)2);w.Write((short)16);w.Write("data"u8);w.Write(samples*2);for(var i=0;i<samples;i++)w.Write((short)(Math.Sin(i*2*Math.PI*440/44100)*8000));}
        var root=await roots.AddOrGetAsync(work,"Private fixture");var id=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="song.wav",Title="Internet Techno",Artist="Test",Format="wav",GenreRaw="Hard Techno",DurationMs=8000,FileSizeBytes=new FileInfo(file).Length});
        var group=await lists.CreateAsync("Shared",PlaylistNodeType.Folder,null);var playlist=await lists.CreateAsync("Music",PlaylistNodeType.Playlist,group.Id);await lists.AddTracksAsync(playlist.Id,[id]);
        await using var server=new LibraryServer(tracks,roots,lists,query,new TargetActions(tracks,roots,lists,new TagLibTagReader(),query),new JsonFavoriteProfileStore(Path.Combine(work,"favorites.json")),Path.Combine(work,"streams"),new LibraryRevision(ownerFactory),collaborationState:state);
        var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();var port=((IPEndPoint)listener.LocalEndpoint).Port;listener.Stop();await server.Collaboration!.ChangeAsync(s=>{s.DirectSharingPort=port;s.InternetRelayOnly=relayOnly;});
        var host=await server.PrepareSharingAsync();var internetAddress=host.Addresses.Single(a=>a.StartsWith("cratebase+peer:"));
        var friendTracks=new TrackRepository(friendFactory);var friendRoots=new LibraryRootRepository(friendFactory);var friendLists=new PlaylistRepository(friendFactory);
        await using var friendServer=new LibraryServer(friendTracks,friendRoots,friendLists,new LibraryQuery(friendFactory),new TargetActions(friendTracks,friendRoots,friendLists,new TagLibTagReader(),new LibraryQuery(friendFactory)),new JsonFavoriteProfileStore(Path.Combine(work,"friend-favorites.json")),Path.Combine(work,"friend","streams"),new LibraryRevision(friendFactory),collaborationState:new WorkspaceStateStore(friendFactory));
        var friendStore=friendServer.Collaboration!;await friendStore.ChangeAsync(s=>{s.InternetRelayOnly=relayOnly;var testPort=new TcpListener(IPAddress.Loopback,0);testPort.Start();s.DirectSharingPort=((IPEndPoint)testPort.LocalEndpoint).Port;testPort.Stop();});
        using var client=new CollaborationClient(friendStore,friendTracks,friendRoots,friendLists);using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(75));
        try
        {
            var key=await server.Collaboration.InviteAsync(group.Id,"Internet friend",new(true,true,true,true),DateTime.UtcNow.AddDays(1),true,encrypted:true);
            var peer=await client.ConnectAsync("Owner over public signalling",new(internetAddress,key,Encrypted:true),false,timeout.Token);
            var page=await client.PageAsync(peer,group.Id,ct:timeout.Token);Check(page.Tracks.Single().Title=="Internet Techno","Public PeerJS signalling establishes an encrypted WebRTC connection without using the owner's HTTP address");
            await client.SynchronizeAsync(peer,ct:timeout.Token);Check(client.CachedPage(peer,group.Id).Total==1,"Offline snapshots work across the public-signalled data channel");
            var folder=Path.Combine(work,"download");Directory.CreateDirectory(folder);var copy=await client.ImportTrackAsync(peer,peer.Cached!,page.Tracks.Single(),folder,timeout.Token);var copiedFile=Path.Combine(folder,copy.RelativePath);
            var originalHash=SHA256.HashData(await File.ReadAllBytesAsync(file));var copiedHash=SHA256.HashData(await File.ReadAllBytesAsync(copiedFile));Check(originalHash.SequenceEqual(copiedHash),"A real audio download crosses multiple P2P credit windows and preserves its SHA-256");
            using(var stream=await client.StreamAsync(peer,id,160,timeout.Token))Check((await stream.Content.ReadAsByteArrayAsync(timeout.Token)).Length>1000,"Compressed audio streams over the encrypted P2P connection");
            using(var range=await CollabRangeStream.OpenAsync(client,peer,id,160,timeout.Token)){range.Seek(1000,SeekOrigin.Begin);Check(range.Read(new byte[100],0,100)>0,"Seeking opens a new authenticated P2P byte-range stream");}
            var shared=await server.Collaboration.EnableSharedAsync(group.Id,Path.Combine(work,"owner-shared"));await server.Collaboration.NormalizeSharedAsync(timeout.Token);
            var friendHost=await friendServer.PrepareSharingAsync(timeout.Token);friendHost=friendHost with{Addresses=friendHost.Addresses.Where(a=>a.StartsWith("cratebase+peer:")).ToArray()};
            var sharedInvite=new CollabInvitation(internetAddress,key,Encrypted:true,SharedId:shared.Id,SharedName:shared.Name,GranularAccess:true);
            await client.ConnectSharedAsync(peer,sharedInvite,friendHost,Path.Combine(work,"friend-shared"),timeout.Token);
            await client.ReconcileAsync(peer,ct:timeout.Token);await client.SyncMirrorsAsync(peer,timeout.Token);
            var reciprocal=(await server.Collaboration.ReadAsync()).Connections.Single();using var ownerClient=new CollaborationClient(server.Collaboration,tracks,roots,lists);
            await ownerClient.ReconcileAsync(reciprocal,ct:timeout.Token);await ownerClient.SyncMirrorsAsync(reciprocal,timeout.Token);
            Check(Directory.GetFiles(Path.Combine(work,"friend-shared"),"*.wav",SearchOption.AllDirectories).Length==1&&Directory.GetFiles(Path.Combine(work,"owner-shared"),"*.wav",SearchOption.AllDirectories).Length==1,"Shared-collection pairing and the reverse connection work entirely over public-signalled P2P without a copied whole library");
            Console.WriteLine("Internet checks passed. Relay-only policy: "+relayOnly+". Fixture: "+work);
        }
        finally{await friendStore.StopInternetAsync();}
    }
    private static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS: "+message);}
}
