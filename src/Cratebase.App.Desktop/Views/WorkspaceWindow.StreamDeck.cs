using System.Text.Json;
using Avalonia.Threading;
using Cratebase.App.Desktop.Services;
using Cratebase.Core.Models;
namespace Cratebase.App.Desktop.Views;
public sealed partial class WorkspaceWindow
{
    private StreamDeckBridge? _streamDeckBridge;
    private readonly HashSet<(long Track,string Field)> pendingRemoteDeckTags=[];
    private void StartStreamDeckBridge(){if(_server!=null)_server.DesktopIntegrationControl=async(request,ct)=>await Dispatcher.UIThread.InvokeAsync(()=>HandleStreamDeckAsync(request,ct));if(OperatingSystem.IsWindows())_streamDeckBridge??=new(async(request,ct)=>await Dispatcher.UIThread.InvokeAsync(()=>HandleStreamDeckAsync(request,ct)));}
    private async Task<object> HandleStreamDeckAsync(JsonElement input,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        if(_closing)throw new InvalidOperationException("Cratebase wird beendet.");
        string Text(string name,string fallback="")=>input.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()??fallback:fallback;
        var action=Text("action");
        var definitions=TrackMetadata.Fields.Where(f=>f.Kind==MetadataKind.Boolean).ToArray();
        if(action=="catalog"){
            var names=_server?.Collaboration==null?new Dictionary<string,string>(): (await _server.Collaboration.ReadAsync(ct)).CustomTagNames;
            var nodes=await _playlists.GetAllNodesAsync(ct);
            string Path(PlaylistNode node){var parts=new List<string>{node.Name};var parent=node.ParentId;var visited=new HashSet<long>{node.Id};while(parent.HasValue&&visited.Add(parent.Value)&&nodes.FirstOrDefault(n=>n.Id==parent.Value) is {} p){parts.Insert(0,p.Name);parent=p.ParentId;}return string.Join(" / ",parts);}
            return new{tags=definitions.Select(f=>new{key=f.Key,label=names.GetValueOrDefault(f.Key)??f.Label}).ToArray(),playlists=nodes.Where(n=>n.NodeType==PlaylistNodeType.Playlist).Select(n=>new{id=n.Id,name=Path(n)}).OrderBy(n=>n.name).ToArray()};
        }
        if(action=="remote_load"){
            var peerId=input.GetProperty("peerId").GetGuid();var node=input.GetProperty("node").GetInt64();var index=_active;
            var peer=_server?.Collaboration?.AvailableSessionPeers.FirstOrDefault(p=>p.Id==peerId)??throw new InvalidOperationException("Remote-Quelle nicht mehr verfügbar.");
            await OpenRemoteBrowser(RemoteEntry(peer,node,peer.Cached!.Name,true),index);
            if(_remotePanes[index] is not {} pane||pane.PeerId!=peerId||pane.NodeId!=node)throw new InvalidOperationException("Quelle inzwischen gewechselt.");
            await pane.PlayFromIntegrationAsync(input.GetProperty("trackId").GetInt64(),input.GetProperty("offset").GetInt32(),Text("search"),ct);
        }else if(action=="load"){
            var request=input.GetProperty("query").Deserialize<TrackQuery>(new JsonSerializerOptions(JsonSerializerDefaults.Web))??throw new ArgumentException("Quelle fehlt.");
            var id=input.GetProperty("trackId").GetInt64();var selected=await _tracks.GetByIdAsync(id,ct)??throw new KeyNotFoundException("Song fehlt.");
            if(!await _query.ContainsAsync(request.Source,id,ct))throw new ArgumentException("Song gehört nicht zur Quelle.");
            var queue=(await _query.QueryAsync(request with{Limit=200},ct)).ToList();if(queue.All(t=>t.Id!=id))queue.Add(selected);
            await StartLibraryPlaybackWithQueryAsync(selected,queue,request.Source,request);
        }else if(action is "play" or "pause"){
            if(RemoteTagPane is {} remote){if(remote.Playing!=(action=="play"))remote.ToggleRemotePlayback();}
            else if(action=="play")_player.PlayCommand.Execute(null);else _player.PauseCommand.Execute(null);
        }else if(action=="volume_set"){
            var value=input.GetProperty("value").GetDouble();if(!double.IsFinite(value)||value<0||value>100)throw new ArgumentException("Lautstärke: 0 bis 100.");_player.Volume=value;
        }else if(action=="seek"){
            var seconds=input.GetProperty("position").GetDouble();if(!double.IsFinite(seconds)||seconds<0||RemoteTagPane!=null)throw new ArgumentException("Ungültiger Suchsprung.");_player.SeekCommand.Execute(Math.Clamp(seconds/Math.Max(.001,_player.Duration),0,1));
        }else if(action is "tag" or "playlist"){
            var remote=RemoteTagPane;
            var loaded=CurrentTaggingTrack??throw new InvalidOperationException("Kein Song im Player.");
            if(!input.TryGetProperty("trackId",out var id)||!id.TryGetInt64(out var expected)||expected!=loaded.Id)throw new InvalidOperationException("Song inzwischen gewechselt. Taste erneut drücken.");
            if(action=="tag"){
                if(_syncActive)throw new InvalidOperationException("Bibliothek wird gerade abgeglichen.");
                var field=Text("field");if(!definitions.Any(f=>f.Key==field))throw new ArgumentException("Unbekannter Tag.");
                if(remote!=null){
                    var target=(loaded.Id,field);
                    if(pendingRemoteDeckTags.Add(target))_=Safe(async()=>{try{await remote.SetRemoteFlagAsync(field);await ReloadBrowsers();await RefreshLists();await RefreshClub();RefreshPlayerFlags();}finally{pendingRemoteDeckTags.Remove(target);}});
                }else await TogglePlayerFlag(field,ct);
                var love=new[]{"sadlove","happylove"};var remix=new[]{"remixrap","remixmetal","remixpop","remixothers","remixschlager"};
                var variants=love.Contains(field)||field=="love"?love:remix.Contains(field)||field=="remixbootleg"?remix:[];
                if(remote==null&&variants.Length>0){var own=loaded.OwnTagFlags.Contains(field);var parent=love.Contains(field)?"love":remix.Contains(field)?"remixbootleg":field;if(variants.Contains(field)&&own){await SetFlag([loaded.Id],parent,true);foreach(var other in variants.Where(v=>v!=field))await SetFlag([loaded.Id],other,false);}else if(field==parent&&!own)foreach(var other in variants)await SetFlag([loaded.Id],other,false);}
            }else{
                if(_syncActive)throw new InvalidOperationException("Bibliothek wird gerade abgeglichen.");
                if(!input.TryGetProperty("playlistId",out var value)||!value.TryGetInt64(out var playlistId))throw new ArgumentException("Playlist auswählen.");
                var playlist=(await _playlists.GetAllNodesAsync(ct)).SingleOrDefault(n=>n.Id==playlistId&&n.NodeType==PlaylistNodeType.Playlist)??throw new ArgumentException("Ziel-Playlist nicht mehr vorhanden.");
                var localId=remote==null?loaded.Id:remote.LocalCopyId??throw new InvalidOperationException("Diesen Remote-Song zuerst taggen, damit die eigene Kopie vorliegt.");await _playlists.AddTracksAsync(playlist.Id,[localId],ct);await ReloadBrowsers();Status(loaded.DisplayTitle+" → "+playlist.Name);
            }
        }else if(action=="volume"){
            if(!input.TryGetProperty("delta",out var change)||!change.TryGetDouble(out var delta)||!double.IsFinite(delta)||Math.Abs(delta)>100||Math.Abs(delta)<.1)throw new ArgumentException("Lautstärkeschritt: 0,1 bis 100 Prozentpunkte.");
            _player.Volume=Math.Clamp(_player.Volume+delta,0,100);
        }else if(action=="next"){if(RemoteTagPane is {} nextRemote)await nextRemote.StepRemotePlaybackAsync(1);else await _player.NextCommand.ExecuteAsync(null);}
        else if(action=="previous"){if(RemoteTagPane is {} previousRemote)await previousRemote.StepRemotePlaybackAsync(-1);else await _player.PreviousCommand.ExecuteAsync(null);}
        else if(action=="toggle"){if(RemoteTagPane is {} toggleRemote)toggleRemote.ToggleRemotePlayback();else _player.ToggleCommand.Execute(null);}
        else if(action!="state")throw new ArgumentException("Unbekannte Stream-Deck-Aktion.");
        ct.ThrowIfCancellationRequested();
        var track=CurrentTaggingTrack;
        return new{trackId=track?.Id,title=RemoteTagPane?.TaggingTrack?.DisplayTitle??_player.Title,artist=RemoteTagPane?.TaggingTrack?.DisplayArtist??_player.Artist,volume=_player.Volume,playing=RemoteTagPane?.Playing??(_player.PlaybackStatus==Cratebase.Core.Abstractions.PlaybackState.Playing),shared=_player.FollowingRoom,positionMs=RemoteTagPane?.PositionMs??_player.VisualPositionMs,durationMs=RemoteTagPane?.TaggingTrack?.DurationMs??(long)(_player.Duration*1000),pending=pendingRemoteDeckTags.Count>0,
            tags=definitions.Select(f=>{var active=track!=null&&typeof(Track).GetProperty(f.Binding)?.GetValue(track) is true;var peer=track?.PeerTagAuthors.ContainsKey(f.Key)==true;var own=track?.OwnTagFlags.Contains(f.Key)==true||active&&!peer;return new{key=f.Key,label=_playerFlags.FirstOrDefault(p=>p.Key==f.Key).Value?.Content?.ToString()??f.Label,own,peer};}).ToArray()};
    }
}
