using System.Text.Json;
using Avalonia.Threading;
using Cratebase.App.Desktop.Services;
using Cratebase.Core.Models;
namespace Cratebase.App.Desktop.Views;
public sealed partial class WorkspaceWindow
{
    private StreamDeckBridge? _streamDeckBridge;
    private void StartStreamDeckBridge(){if(OperatingSystem.IsWindows())_streamDeckBridge??=new(async(request,ct)=>await Dispatcher.UIThread.InvokeAsync(()=>HandleStreamDeckAsync(request,ct)));}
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
        if(action is "tag" or "playlist"){
            if(_remotePanes.Any(p=>p?.Playing==true))throw new InvalidOperationException("Separates Freigabe-Vorhören aktiv; zuerst im lokalen Player einen Track wählen.");
            var loaded=_player.CurrentTrack??throw new InvalidOperationException("Kein Song im Player.");
            if(!input.TryGetProperty("trackId",out var id)||!id.TryGetInt64(out var expected)||expected!=loaded.Id)throw new InvalidOperationException("Song inzwischen gewechselt. Taste erneut drücken.");
            if(action=="tag"){
                if(_syncActive)throw new InvalidOperationException("Bibliothek wird gerade abgeglichen.");
                var field=Text("field");if(!definitions.Any(f=>f.Key==field))throw new ArgumentException("Unbekannter Tag.");
                await TogglePlayerFlag(field,ct);
                var love=new[]{"sadlove","happylove"};var remix=new[]{"remixrap","remixmetal","remixpop","remixothers","remixschlager"};
                var variants=love.Contains(field)||field=="love"?love:remix.Contains(field)||field=="remixbootleg"?remix:[];
                if(variants.Length>0){var own=loaded.OwnTagFlags.Contains(field);var parent=love.Contains(field)?"love":remix.Contains(field)?"remixbootleg":field;if(variants.Contains(field)&&own){await SetFlag([loaded.Id],parent,true);foreach(var other in variants.Where(v=>v!=field))await SetFlag([loaded.Id],other,false);}else if(field==parent&&!own)foreach(var other in variants)await SetFlag([loaded.Id],other,false);}
            }else{
                if(_syncActive)throw new InvalidOperationException("Bibliothek wird gerade abgeglichen.");
                if(!input.TryGetProperty("playlistId",out var value)||!value.TryGetInt64(out var playlistId))throw new ArgumentException("Playlist auswählen.");
                var playlist=(await _playlists.GetAllNodesAsync(ct)).SingleOrDefault(n=>n.Id==playlistId&&n.NodeType==PlaylistNodeType.Playlist)??throw new ArgumentException("Ziel-Playlist nicht mehr vorhanden.");
                await _playlists.AddTracksAsync(playlist.Id,[loaded.Id],ct);await ReloadBrowsers();Status(loaded.DisplayTitle+" → "+playlist.Name);
            }
        }else if(action=="volume"){
            if(!input.TryGetProperty("delta",out var change)||!change.TryGetDouble(out var delta)||!double.IsFinite(delta)||Math.Abs(delta)>100||Math.Abs(delta)<.1)throw new ArgumentException("Lautstärkeschritt: 0,1 bis 100 Prozentpunkte.");
            _player.Volume=Math.Clamp(_player.Volume+delta,0,100);
        }else if(action=="next")await _player.NextCommand.ExecuteAsync(null);
        else if(action=="previous")await _player.PreviousCommand.ExecuteAsync(null);
        else if(action=="toggle")_player.ToggleCommand.Execute(null);
        else if(action!="state")throw new ArgumentException("Unbekannte Stream-Deck-Aktion.");
        ct.ThrowIfCancellationRequested();
        var track=_player.CurrentTrack;
        return new{trackId=track?.Id,title=_player.Title,artist=_player.Artist,volume=_player.Volume,playing=_player.PlaybackStatus==Cratebase.Core.Abstractions.PlaybackState.Playing,shared=_player.FollowingRoom,
            tags=definitions.Select(f=>{var active=track!=null&&typeof(Track).GetProperty(f.Binding)?.GetValue(track) is true;var peer=track?.PeerTagAuthors.ContainsKey(f.Key)==true;var own=track?.OwnTagFlags.Contains(f.Key)==true||active&&!peer;return new{key=f.Key,label=_playerFlags.FirstOrDefault(p=>p.Key==f.Key).Value?.Content?.ToString()??f.Label,own,peer};}).ToArray()};
    }
}
