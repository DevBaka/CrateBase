using System.Text.Json;
using Cratebase.Core.Abstractions;
using Cratebase.Core.Models;
namespace Cratebase.Core.Services;
public sealed class ListeningSessionStore(IWorkspaceStateStore state,IPlaylistRepository playlists,ITrackRepository tracks)
{
    private static readonly SemaphoreSlim Gate=new(1,1);private const string Index="listening-sessions-v1";
    private static string Key(Guid id)=>"listening-session-v1:"+id.ToString("N");
    public async Task<IReadOnlyList<ListeningSession>> ListAsync(CancellationToken ct=default)=>JsonSerializer.Deserialize<List<ListeningSession>>(await state.ReadAsync(Index,ct)??"[]")??[];
    public async Task<ListeningSessionData?> ReadAsync(Guid id,CancellationToken ct=default){var json=await state.ReadAsync(Key(id),ct);return json==null?null:JsonSerializer.Deserialize<ListeningSessionData>(json);}
    public async Task<ListeningSession> CreateAsync(string name,string source,long? roomRoot=null,CancellationToken ct=default)
    {
        var session=new ListeningSession(Guid.NewGuid(),name.Length>160?name[..160]:name,source.Length>500?source[..500]:source,roomRoot,DateTime.UtcNow);await Gate.WaitAsync(ct);try{var index=(await ListAsync(ct)).ToList();index.Add(session);await state.WriteAsync(Key(session.Id),JsonSerializer.Serialize(new ListeningSessionData(session,[])),ct);await state.WriteAsync(Index,JsonSerializer.Serialize(index),ct);}finally{Gate.Release();}return session;
    }
    public async Task AppendAsync(Guid id,Guid occurrence,Track track,CancellationToken ct=default,DateTime? heardAtUtc=null)
    {
        await Gate.WaitAsync(ct);try{var data=await ReadAsync(id,ct)??throw new KeyNotFoundException("Session nicht gefunden.");if(data.Entries.Any(e=>e.OccurrenceId==occurrence))return;data.Entries.Add(new(occurrence,track.Id,track.DisplayArtist,track.DisplayTitle,heardAtUtc??DateTime.UtcNow));data=data with{Session=data.Session with{Count=data.Entries.Count}};await state.WriteAsync(Key(id),JsonSerializer.Serialize(data),ct);var index=(await ListAsync(ct)).Select(s=>s.Id==id?data.Session:s);await state.WriteAsync(Index,JsonSerializer.Serialize(index),ct);}finally{Gate.Release();}
    }
    public async Task<long> SavePlaylistAsync(Guid id,long? parent=null,IReadOnlyCollection<long>? allowed=null,CancellationToken ct=default)
    {
        var data=await ReadAsync(id,ct)??throw new KeyNotFoundException("Session nicht gefunden.");var ids=data.Entries.Select(e=>e.TrackId).Distinct().Where(i=>allowed==null||allowed.Contains(i)).ToArray();var existing=(await tracks.GetByIdsAsync(ids,ct)).Select(t=>t.Id).ToHashSet();ids=ids.Where(existing.Contains).ToArray();if(ids.Length==0)throw new ArgumentException("Keine verfügbaren Tracks zum Speichern.");
        if(parent==null){var nodes=await playlists.GetAllNodesAsync(ct);parent=nodes.FirstOrDefault(n=>n.ParentId==null&&n.NodeType==PlaylistNodeType.Folder&&n.Name=="Cratebase Sessions")?.Id;if(parent==null)parent=(await playlists.CreateAsync("Cratebase Sessions",PlaylistNodeType.Folder,null,ct)).Id;}
        var node=await playlists.CreateAsync(data.Session.Name+" · "+data.Session.StartedUtc.ToLocalTime().ToString("yyyy-MM-dd HH-mm"),PlaylistNodeType.Playlist,parent,ct);try{await playlists.AddTracksAsync(node.Id,ids,ct);}catch{await playlists.DeleteAsync(node.Id,CancellationToken.None);throw;}return node.Id;
    }
}
