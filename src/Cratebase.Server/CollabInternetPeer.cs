using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using SIPSorcery.Net;
namespace Cratebase.Server;

/// <summary>PeerJS public signalling plus ICE/WebRTC data channels. Only sealed Collab packets cross the channel.</summary>
public sealed class CollabInternetPeer:IAsyncDisposable
{
    private readonly string id;private readonly Func<CollabRelayRequest,Stream,Action<CollabRelayResponse>,CancellationToken,Task>? serve;
    private readonly CancellationTokenSource stop=new();private readonly SemaphoreSlim socketWrites=new(1,1);
    private readonly ConcurrentDictionary<string,Session> peers=new();private readonly ConcurrentDictionary<string,List<RTCIceCandidateInit>> early=new();
    private ClientWebSocket? socket;private Task? loop;private TaskCompletionSource<bool> connected=new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly bool relayOnly;
    private readonly IReadOnlyList<CollabIceServer> iceServers;
    public string Status{get;private set;}="Ausgeschaltet";
    public string Address=>"cratebase+peer://"+id+"/";
    private sealed class Session(string remote,string connection,RTCPeerConnection pc)
    {
        public string Remote=remote,Connection=connection;public RTCPeerConnection Pc=pc;public RTCDataChannel? Channel;public CollabPeerPipe? Pipe;
        public TaskCompletionSource<CollabPeerPipe> Ready=new(TaskCreationOptions.RunContinuationsAsynchronously);public SemaphoreSlim Writes=new(1,1);public DateTime Used=DateTime.UtcNow;public bool RemoteReady;public List<RTCIceCandidateInit> Candidates=[];
    }
    public CollabInternetPeer(Guid host,Func<CollabRelayRequest,Stream,Action<CollabRelayResponse>,CancellationToken,Task>? serve=null,bool relayOnly=false,IReadOnlyList<CollabIceServer>? iceServers=null)
    {id="cb-"+host.ToString("N");this.serve=serve;this.relayOnly=relayOnly;this.iceServers=iceServers??[];}
    public void Start(){loop??=Task.Run(SignallingLoop);}
    private static bool ValidPeer(string value)=>System.Text.RegularExpressions.Regex.IsMatch(value,"^cb-[a-f0-9]{32}$");
    private async Task Signal(object message,CancellationToken ct)
    {
        await socketWrites.WaitAsync(ct);try{var ws=socket;if(ws?.State!=WebSocketState.Open)throw new IOException("Internet-Vermittlung nicht verbunden.");await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message),WebSocketMessageType.Text,true,ct);}finally{socketWrites.Release();}
    }
    private async Task SignallingLoop()
    {
        while(!stop.IsCancellationRequested)
        {
            using var ws=new ClientWebSocket();using var run=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);Task? heartbeat=null;
            try
            {
                Status="Verbinde öffentliche Vermittlung …";using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
                {timeout.CancelAfter(TimeSpan.FromSeconds(15));await ws.ConnectAsync(new Uri($"wss://0.peerjs.com/peerjs?key=peerjs&id={id}&token={Guid.NewGuid():N}&version=1.5.5"),timeout.Token);}
                socket=ws;
                heartbeat=Task.Run(async()=>{try{while(!run.IsCancellationRequested){await Task.Delay(TimeSpan.FromSeconds(5),run.Token);await Signal(new{type="HEARTBEAT"},run.Token);}}catch(Exception){try{ws.Abort();}catch(ObjectDisposedException){}}});
                var buffer=new byte[16384];
                while(ws.State==WebSocketState.Open&&!stop.IsCancellationRequested)
                {
                    using var message=new MemoryStream();WebSocketReceiveResult result;
                    do{result=await ws.ReceiveAsync(new ArraySegment<byte>(buffer),run.Token);if(result.MessageType==WebSocketMessageType.Close)throw new IOException("Vermittlung getrennt.");if(message.Length+result.Count>262144)throw new IOException("Signalisierung zu groß.");message.Write(buffer,0,result.Count);}while(!result.EndOfMessage);
                    using var json=JsonDocument.Parse(message.ToArray());var root=json.RootElement;var type=root.GetProperty("type").GetString();
                    if(type=="OPEN"){Status="Internet-Vermittlung bereit";connected.TrySetResult(true);continue;}
                    if(type is "ERROR" or "ID-TAKEN" or "INVALID-KEY")throw new IOException("Öffentliche Vermittlung hat die Anmeldung abgewiesen.");
                    if(root.TryGetProperty("src",out var src)&&src.GetString() is {} remote&&ValidPeer(remote)&&root.TryGetProperty("payload",out var payload))await Signalled(type??"",remote,payload);
                    foreach(var pair in peers.Where(p=>p.Value.Used<DateTime.UtcNow.AddMinutes(-10)).ToArray())if(peers.TryRemove(pair.Key,out var old))Close(old);
                }
            }
            catch(Exception) when(!stop.IsCancellationRequested){Status="Internet-Vermittlung nicht erreichbar · neuer Versuch folgt";}
            catch(Exception) when(stop.IsCancellationRequested){}
            finally{run.Cancel();if(ReferenceEquals(socket,ws))socket=null;if(heartbeat!=null)try{await heartbeat;}catch(Exception){}connected.TrySetException(new IOException("Vermittlung getrennt."));connected=new(TaskCreationOptions.RunContinuationsAsynchronously);}
            if(!stop.IsCancellationRequested)try{await Task.Delay(TimeSpan.FromSeconds(3),stop.Token);}catch(OperationCanceledException){}
        }
    }
    private Session NewSession(string remote,string connection)
    {
        if(peers.Count>=24)throw new IOException("Zu viele P2P-Verbindungen.");
        var servers=new List<RTCIceServer>{new(){urls="stun:stun.l.google.com:19302"},new(){urls="stun:stun.cloudflare.com:3478"}};
        servers.AddRange(iceServers.Select(s=>new RTCIceServer{urls=s.Url,username=s.Username,credential=s.Credential}));
        if(relayOnly&&!iceServers.Any(s=>s.Url.StartsWith("turn",StringComparison.Ordinal)))throw new IOException("Für den Relay-Modus bitte einen gültigen TURN-Zugang eintragen.");
        var config=new RTCConfiguration{iceServers=servers,iceTransportPolicy=relayOnly?RTCIceTransportPolicy.relay:RTCIceTransportPolicy.all};
        var session=new Session(remote,connection,new RTCPeerConnection(config));
        session.Pc.onicecandidate+=candidate=>
        {if(candidate==null||string.IsNullOrEmpty(candidate.candidate))return;_=Signal(new{type="CANDIDATE",dst=remote,payload=new{type="data",connectionId=connection,candidate=new{candidate=candidate.candidate,sdpMid=candidate.sdpMid,sdpMLineIndex=candidate.sdpMLineIndex}}},stop.Token).ContinueWith(_=>{},TaskScheduler.Default);};
        session.Pc.ondatachannel+=channel=>Attach(session,channel);
        session.Pc.onconnectionstatechange+=state=>{if(state is RTCPeerConnectionState.failed or RTCPeerConnectionState.closed){session.Pipe?.Dispose();session.Ready.TrySetException(new IOException("P2P-Verbindung fehlgeschlagen. Netzwerk oder öffentliche Vermittlung prüfen."));}};
        return session;
    }
    private void Attach(Session session,RTCDataChannel channel)
    {
        if(channel.label!="cratebase-collab-v1"){Close(session);return;}session.Channel=channel;
        async Task Send(byte[] data,CancellationToken ct)
        {
            await session.Writes.WaitAsync(ct);try
            {
                while(channel.bufferedAmount>262144){ct.ThrowIfCancellationRequested();if(channel.readyState!=RTCDataChannelState.open)throw new IOException("P2P-Datenkanal getrennt.");await Task.Delay(10,ct);}
                session.Used=DateTime.UtcNow;channel.send(data);
            }
            finally{session.Writes.Release();}
        }
        var pipe=session.Pipe=new CollabPeerPipe(Send,serve);
        channel.onmessage+=(_,_,data)=>{session.Used=DateTime.UtcNow;pipe.Receive(data);};channel.onclose+=()=>{pipe.Dispose();session.Ready.TrySetException(new IOException("P2P-Datenkanal geschlossen."));};
        channel.onopen+=()=>session.Ready.TrySetResult(pipe);if(channel.readyState==RTCDataChannelState.open)session.Ready.TrySetResult(pipe);
    }
    private async Task Signalled(string type,string remote,JsonElement payload)
    {
        if(!payload.TryGetProperty("connectionId",out var connectionValue)||connectionValue.GetString() is not {} connection||connection.Length>100)return;
        if(type=="OFFER")
        {
            if(!payload.TryGetProperty("metadata",out var metadata)||!metadata.TryGetProperty("protocol",out var protocol)||protocol.GetString()!="cratebase-collab-v1")return;
            if(peers.TryGetValue(remote,out var existing))
            {if(existing.Ready.Task.IsCompletedSuccessfully||string.CompareOrdinal(id,remote)<0&&!existing.Ready.Task.IsCompleted)return;peers.TryRemove(remote,out _);Close(existing);}
            var session=NewSession(remote,connection);peers[remote]=session;
            var description=payload.GetProperty("sdp");if(session.Pc.setRemoteDescription(new(){type=RTCSdpType.offer,sdp=description.GetProperty("sdp").GetString()})!=SetDescriptionResultEnum.OK){Close(session);return;}
            session.RemoteReady=true;Drain(session);var answer=session.Pc.createAnswer(null);await session.Pc.setLocalDescription(answer);
            await Signal(new{type="ANSWER",dst=remote,payload=new{type="data",connectionId=connection,sdp=new{type="answer",sdp=answer.sdp}}},stop.Token);
        }
        else if(type=="ANSWER"&&peers.TryGetValue(remote,out var session)&&session.Connection==connection)
        {if(session.Pc.setRemoteDescription(new(){type=RTCSdpType.answer,sdp=payload.GetProperty("sdp").GetProperty("sdp").GetString()})!=SetDescriptionResultEnum.OK){Close(session);return;}session.RemoteReady=true;Drain(session);}
        else if(type=="CANDIDATE")
        {
            var value=payload.GetProperty("candidate");var candidate=new RTCIceCandidateInit{candidate=value.GetProperty("candidate").GetString(),sdpMid=value.TryGetProperty("sdpMid",out var mid)?mid.GetString():"0",sdpMLineIndex=0};
            if(candidate.candidate==null||candidate.candidate.Length>4096||candidate.sdpMid?.Length>100)return;
            if(peers.TryGetValue(remote,out session)&&session.Connection==connection){if(session.RemoteReady)session.Pc.addIceCandidate(candidate);else lock(session.Candidates){if(session.Candidates.Count<100)session.Candidates.Add(candidate);}}
            else{if(early.Count>=48)return;var queue=early.GetOrAdd(remote+":"+connection,_=>[]);lock(queue){if(queue.Count<100)queue.Add(candidate);}}
        }
    }
    private void Drain(Session session)
    {
        if(early.TryRemove(session.Remote+":"+session.Connection,out var earlyList))lock(earlyList)foreach(var c in earlyList)session.Pc.addIceCandidate(c);
        lock(session.Candidates){foreach(var c in session.Candidates)session.Pc.addIceCandidate(c);session.Candidates.Clear();}
    }
    private static void Close(Session session){session.Pipe?.Dispose();session.Ready.TrySetException(new IOException("P2P-Verbindung ersetzt oder beendet."));session.Pc.Close("Cratebase connection closed");}
    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        var remote=request.RequestUri!.Host;if(!ValidPeer(remote)||remote==id)throw new HttpRequestException("Ungültiges P2P-Ziel.");Start();await connected.Task.WaitAsync(ct);
        for(var retry=0;retry<2;retry++)
        {
            Session session;
            if(!peers.TryGetValue(remote,out session!))
            {
                var candidate=NewSession(remote,"dc_"+Guid.NewGuid().ToString("N"));session=peers.GetOrAdd(remote,candidate);
                if(ReferenceEquals(session,candidate))
                {
                    var channel=await session.Pc.createDataChannel("cratebase-collab-v1",null);Attach(session,channel);
                    var offer=session.Pc.createOffer(null);await session.Pc.setLocalDescription(offer);
                    await Signal(new{type="OFFER",dst=remote,payload=new{type="data",connectionId=session.Connection,label="cratebase-collab-v1",reliable=true,serialization="raw",metadata=new{protocol="cratebase-collab-v1"},sdp=new{type="offer",sdp=offer.sdp}}},ct);
                }
                else Close(candidate);
            }
            try{var pipe=await session.Ready.Task.WaitAsync(ct);session.Used=DateTime.UtcNow;return await pipe.RequestAsync(request,ct);}
            catch(IOException) when(retry==0&&!ct.IsCancellationRequested){if(peers.TryGetValue(remote,out var current)&&ReferenceEquals(current,session))peers.TryRemove(remote,out _);Close(session);}
        }
        throw new HttpRequestException("P2P-Verbindung nicht verfügbar.");
    }
    public async ValueTask DisposeAsync()
    {stop.Cancel();socket?.Abort();foreach(var session in peers.Values)Close(session);peers.Clear();if(loop!=null)await loop;Status="Ausgeschaltet";}
}
