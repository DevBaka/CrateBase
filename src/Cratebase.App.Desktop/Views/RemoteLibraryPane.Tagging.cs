using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Media;
using Cratebase.Core.Models;
using Cratebase.Server;
namespace Cratebase.App.Desktop.Views;

public sealed partial class RemoteLibraryPane
{
    private static long nextTagIdentity;
    private long tagIdentity;
    private CollabTrack? taggingSource;
    private CollabPersonalTags ownTags=new();
    public Track? TaggingTrack {get;private set;}
    public long? LocalCopyId {get;private set;}
    private int? integrationOffset;private string? integrationSearch;
    public async Task PlayFromIntegrationAsync(long id,int offset,string? filter,CancellationToken ct)
    {var serial=playSerial;var track=await client.TrackAsync(peer,id,ct);if(serial!=playSerial)throw new InvalidOperationException("Wiedergabe inzwischen geändert.");integrationOffset=offset;integrationSearch=filter;await PlaySourceAsync(track,true);}
    public double PositionMs=>UsesWorkspacePlayer?workspacePosition?.Invoke()??0:audio?.Position.TotalMilliseconds??0;
    public void ToggleRemotePlayback(){if(UsesWorkspacePlayer){workspaceToggle?.Invoke();return;}if(audio?.State==Cratebase.Core.Abstractions.PlaybackState.Playing)audio.Pause();else audio?.Play();}
    public async Task StepRemotePlaybackAsync(int delta)
    {
        if(integrationOffset is {} offset)
        {
            var nextOffset=offset+delta;if(nextOffset<0)throw new InvalidOperationException("Kein vorheriger Titel in dieser Quelle.");
            var page=await client.PageAsync(peer,node,nextOffset,integrationSearch,lifetime.Token);var selected=page.Tracks.FirstOrDefault()??throw new InvalidOperationException("Kein weiterer Titel in dieser Quelle.");
            integrationOffset=nextOffset;await PlaySourceAsync(selected);return;
        }
        var index=rows.ToList().FindIndex(t=>t.Id==taggingSource?.Id);if(index<0)throw new InvalidOperationException("Quelle inzwischen geändert. Gewünschten Remote-Song im Browser auswählen.");
        if(index+delta>=rows.Count&&rows.Count<total)await RefreshAsync(true);
        var next=index+delta;if(next<0||next>=rows.Count)throw new InvalidOperationException("Kein weiterer Titel in der geladenen Quelle.");
        table.SelectedItem=rows[next];await PlayAsync();
    }
    private async Task PrepareTagging(CollabTrack source)
    {
        taggingSource=source;tagIdentity=-Interlocked.Increment(ref nextTagIdentity);LocalCopyId=null;
        if(taggingStore!=null)ownTags=Collaboration.OwnRemoteTags(await taggingStore.ReadAsync(lifetime.Token),peer.Cached!.HostId,source);
        RefreshTagProjection();
    }
    private void RefreshTagProjection()
    {
        if(taggingSource==null){TaggingTrack=null;tagContextChanged();return;}
        var projected=taggingSource.ToLocal();projected.Id=tagIdentity;
        var own=new HashSet<string>();var authors=new Dictionary<string,string>();
        foreach(var field in TrackMetadata.Fields.Where(f=>f.Kind==MetadataKind.Boolean))
        {
            var property=typeof(Track).GetProperty(field.Binding)!;
            if(property.GetValue(projected) is true)authors[field.Key]=peer.Cached?.OwnerName??peer.Name;
            if(typeof(CollabPersonalTags).GetProperties().FirstOrDefault(p=>p.Name.Equals(field.Key,StringComparison.OrdinalIgnoreCase))?.GetValue(ownTags) is true){own.Add(field.Key);property.SetValue(projected,true);}
        }
        projected.OwnTagFlags=own;projected.PeerTagAuthors=authors;TaggingTrack=projected;tagContextChanged();
    }
    public void RefreshOwnProfileTags(CollabState state)
    {
        if(taggingSource==null||peer.Cached==null)return;
        var next=Collaboration.OwnRemoteTags(state,peer.Cached.HostId,taggingSource);
        if(next==ownTags)return;ownTags=next;RefreshTagProjection();
    }
    public async Task<RemoteTagResult> SetRemoteFlagAsync(string field,bool? value=null,CancellationToken ct=default)
    {
        using var request=CancellationTokenSource.CreateLinkedTokenSource(ct,lifetime.Token);ct=request.Token;
        var source=taggingSource??throw new InvalidOperationException("Kein Remote-Song ausgewählt.");var identity=tagIdentity;
        status.Text="Eigene Kopie und Markierung werden vorbereitet …";
        var result=await client.SetRemoteFlagAsync(peer,source,field,value,ct);
        if(taggingSource?.Id==source.Id&&tagIdentity==identity){ownTags=result.Tags;LocalCopyId=result.Local.Id;RefreshTagProjection();}
        status.Text="Eigene Kopie gespeichert · Tags und Collections aktualisiert"+(result.ReviewPending?" · gemeinsame Bewertung wird nachgesendet":"");return result;
    }
}
public sealed partial class WorkspaceWindow
{
    private readonly List<TextBlock> remoteTagLabels=[];
    private RemoteLibraryPane? RemoteTagPane=>_remotePanes.FirstOrDefault(p=>p?.TaggingTrack!=null);
    private Track? CurrentTaggingTrack=>RemoteTagPane?.TaggingTrack??_player.CurrentTrack;
    private void RefreshRemoteTagLabels()
    {
        var track=RemoteTagPane?.TaggingTrack;
        _playerCommunityTargets.IsVisible=track==null;
        foreach(var label in remoteTagLabels){label.IsVisible=track!=null;label.Text=track==null?"":"Tags für Remote · "+track.DisplayArtist+" – "+track.DisplayTitle;}
    }
}
