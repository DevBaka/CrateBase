using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Cratebase.Core.Models;
using Cratebase.Server;
using Track=Cratebase.Core.Models.Track;
namespace Cratebase.App.Desktop.Views;

public sealed partial class WorkspaceWindow
{
    private readonly WrapPanel _playerCommunityTargets=new(){Orientation=Orientation.Horizontal};
    private readonly WrapPanel[] _browserCommunityTargets=[new(){Orientation=Orientation.Horizontal},new(){Orientation=Orientation.Horizontal}];
    private readonly DispatcherTimer _communityTimer=new(){Interval=TimeSpan.FromMilliseconds(200)};
    private readonly DispatcherTimer _communityPoll=new(){Interval=TimeSpan.FromSeconds(5)};
    private bool _refreshingCommunity;
    private readonly Dictionary<Guid,DataGridColumn>[] _communityColumns=[[],[]];
    private void ScheduleCommunityRefresh(){if(_closing)return;_communityTimer.Stop();_communityTimer.Start();}
    private async Task RefreshCommunityTargetsAsync()
    {
        if(_refreshingCommunity||_closing||_server?.Collaboration is not {} store)return;_refreshingCommunity=true;
        try
        {
            var state=await store.ReadAsync();foreach(var pair in _playerFlags.Where(p=>p.Key.StartsWith("custom",StringComparison.Ordinal)))pair.Value.Content=state.CustomTagNames.GetValueOrDefault(pair.Key)??"Eigener Tag "+pair.Key[^1];foreach(var columns in _columns)foreach(var entry in columns.Where(c=>c.Key.StartsWith("custom",StringComparison.Ordinal)))if(entry.Value.Header is Button header)header.Content=state.CustomTagNames.GetValueOrDefault(entry.Key)??"Eigener Tag "+entry.Key[^1];var nodes=await _playlists.GetAllNodesAsync();
            var targets=state.Collections.Where(c=>nodes.Any(n=>n.Id==c.RootId)).ToArray();
            var all=_panes.SelectMany(p=>p.Tracks).Concat(_player.CurrentTrack==null?[]:new[]{_player.CurrentTrack}).ToArray();
            foreach(var pane in _remotePanes) pane?.RefreshOwnProfileTags(state);
            if(state.OwnProfiles.Count>0||state.OwnProfileGrants.Count>0)
            {
                var fresh=(await _tracks.GetByIdsAsync(all.Select(t=>t.Id).Distinct().ToArray())).ToDictionary(t=>t.Id);
                foreach(var loaded in all)if(fresh.TryGetValue(loaded.Id,out var saved))foreach(var field in TrackMetadata.Fields.Where(f=>f.Kind==MetadataKind.Boolean)){var property=typeof(Track).GetProperty(field.Binding)!;property.SetValue(loaded,property.GetValue(saved));}
            }
            var ids=all.Select(t=>t.Id).ToHashSet();
            var hashes=ids.Where(state.FileHashes.ContainsKey).Select(id=>state.FileHashes[id]).ToHashSet();
            foreach(var file in state.SharedFiles.Where(p=>hashes.Contains(p.Key[(p.Key.LastIndexOf(':')+1)..])))ids.Add(file.Value);
            var memberships=new Dictionary<Guid,HashSet<long>>();
            foreach(var collection in targets)memberships[collection.Id]=(await _query.ContainedIdsAsync(new(LibraryTargetKind.PlaylistFolder,collection.Name,collection.RootId),ids.ToArray())).ToHashSet();
            foreach(var track in all)
            {
                track.CollectionMarks=targets.ToDictionary(c=>c.Id,c=>
                {var id=track.Id;if(state.FileHashes.TryGetValue(id,out var hash)&&state.SharedFiles.TryGetValue(c.Id.ToString("N")+":"+hash,out var copy))id=copy;return memberships[c.Id].Contains(id);});
            }
            for(var pane=0;pane<2;pane++)
            {
                var columns=_communityColumns[pane];var table=_tables[pane];
                foreach(var removed in columns.Keys.Where(id=>!targets.Any(c=>c.Shared&&c.Id==id&&c.Id!=state.TaggedCollectionId)).ToArray()){table.Columns.Remove(columns[removed]);columns.Remove(removed);}
                foreach(var collection in targets.Where(c=>c.Shared&&c.Id!=state.TaggedCollectionId))
                {
                    if(columns.TryGetValue(collection.Id,out var existing)){existing.Header=collection.Name;continue;}
                    var captured=collection;var column=new DataGridTemplateColumn{Header=collection.Name,Width=new DataGridLength(95),CanUserSort=false,CellTemplate=new FuncDataTemplate<Track>((track,_)=>
                    {
                        var box=new CheckBox{HorizontalAlignment=HorizontalAlignment.Center};
                        box.Bind(CheckBox.IsCheckedProperty,new Binding(nameof(Track.CollectionMarks)){Source=track,Converter=new Avalonia.Data.Converters.FuncValueConverter<IReadOnlyDictionary<Guid,bool>,bool>(marks=>marks?.GetValueOrDefault(captured.Id)==true)});
                        box.Click+=async(_,_)=>await Safe(async()=>
                        {if(track==null)return;if(track.CollectionMarks.GetValueOrDefault(captured.Id)){box.IsChecked=true;Status("Bereits einsortiert. Gemeinsame Dateien werden hier nicht gelöscht.");return;}await store.AddToSharedAsync(captured.Id,track);await RefreshLists();});
                        ToolTip.SetTip(box,"In „"+captured.Name+"“ kopieren und automatisch mit den gekoppelten PCs teilen.");return box;
                    })};columns[collection.Id]=column;table.Columns.Insert(Math.Min(1,table.Columns.Count),column);
                }
            }
            var imported=state.ImportedTracks.Where(p=>ids.Contains(p.Value)).GroupBy(p=>p.Value).ToDictionary(g=>g.Key,g=>g.Select(p=>p.Key).ToArray());
            var ownFlags=await _query.PersonalFlagsAsync(ids);
            foreach(var track in all)
            {
                var trash=new HashSet<string>();var banger=new HashSet<string>();var peerFlags=new Dictionary<string,HashSet<string>>();
                void Include(object tags,string author){foreach(var field in TrackMetadata.Fields.Where(f=>f.Kind==MetadataKind.Boolean)){var prop=tags.GetType().GetProperty(field.Key=="club"?"Club":field.Binding);if(prop?.GetValue(tags) is true){if(!peerFlags.TryGetValue(field.Key,out var authors))peerFlags[field.Key]=authors=[];authors.Add(author);}}}
                var equivalents=new HashSet<long>{track.Id};
                if(state.FileHashes.TryGetValue(track.Id,out var hash))foreach(var copy in state.SharedFiles.Where(p=>p.Key.EndsWith(":"+hash,StringComparison.Ordinal)))equivalents.Add(copy.Value);
                foreach(var review in state.SharedReviews.Where(r=>equivalents.Contains(r.TrackId)&&r.AuthorId!=state.HostId&&!state.OwnProfileGrants.ContainsKey(r.AuthorId)))
                {Include(review.Tags,review.Author);if(review.Tags.Trash==true)trash.Add(review.Author);if(review.Tags.Banger==true)banger.Add(review.Author);}
                foreach(var identity in equivalents.SelectMany(id=>imported.GetValueOrDefault(id)??[]).Distinct())
                {
                    var split=identity.LastIndexOf(':');if(split<0||!Guid.TryParse(identity[..split],out var host)||!long.TryParse(identity[(split+1)..],out var remote))continue;
                    var peers=state.Connections.Where(p=>p.Cached?.HostId==host).ToArray();
                    foreach(var peer in peers)
                    {
                        var source=store.Offline.Track(peer.Id,remote);if(source!=null)Include(source,peer.Name+" (Besitzer)");if(source?.Trash==true)trash.Add(peer.Name+" (Besitzer)");if(source?.Banger==true)banger.Add(peer.Name+" (Besitzer)");
                    }
                    foreach(var review in state.CachedReviews.GetValueOrDefault(Collaboration.TrackIdentity(host,remote))??[])
                    {if(peers.Any(p=>p.Cached?.ViewerId==review.AuthorId))continue;Include(review.Tags,review.Author);if(review.Tags.Trash==true)trash.Add(review.Author);if(review.Tags.Banger==true)banger.Add(review.Author);}
                }
                track.OwnTagFlags=ownFlags.GetValueOrDefault(track.Id)??new HashSet<string>();
                track.PeerTagAuthors=peerFlags.ToDictionary(p=>p.Key,p=>string.Join(", ",p.Value));
                track.PeerTrashNote=trash.Count==0?"":"Trash markiert von: "+string.Join(", ",trash);
                track.PeerBangerNote=banger.Count==0?"":"Banger markiert von: "+string.Join(", ",banger);
            }
            async Task Fill(Panel panel,IReadOnlyList<Track> selected)
            {
                panel.Children.Clear();
                foreach(var collection in targets.Where(c=>c.Id!=state.TaggedCollectionId))
                {
                    var marked=selected.Count>0;
                    foreach(var track in selected)
                    {
                        marked&=track.CollectionMarks.GetValueOrDefault(collection.Id);
                    }
                    var button=new ToggleButton{Content=collection.Name,IsChecked=marked,IsEnabled=selected.Count>0,Margin=new Thickness(2),Padding=new Thickness(7,4),Background=marked?Accent:Surface,Foreground=marked?Brushes.Black:Brushes.White};
                    var captured=selected.ToArray();button.Click+=async(_,_)=>await Safe(async()=>
                    {
                        if(marked){button.IsChecked=true;Status("Bereits in „"+collection.Name+"“. Gemeinsame Kopien werden nicht durch diesen Schnellbutton gelöscht.");return;}
                        foreach(var track in captured)
                        {
                            if(collection.Shared)await store.AddToSharedAsync(collection.Id,track);
                            else await _playlists.AddTracksAsync(await store.SharedInboxAsync(collection.RootId),[track.Id]);
                        }
                        await RefreshLists();Status(collection.Shared?"In „"+collection.Name+"“ kopiert und einsortiert. Andere PCs übernehmen die Kopie automatisch bei Verbindung.":"In „"+collection.Name+"“ einsortiert. Zum Teilen einen gemeinsamen Einladungscode erstellen.");
                    });
                    ToolTip.SetTip(button,collection.Shared?"In gemeinsame Collection kopieren: "+collection.Directory+". Andere PCs synchronisieren diese Auswahl; keine automatische Dateilöschung.":"Track in diese Collection einsortieren.");panel.Children.Add(button);
                }
            }
            await Fill(_playerCommunityTargets,_player.CurrentTrack==null?[]:[_player.CurrentTrack]);
            for(var i=0;i<2;i++)await Fill(_browserCommunityTargets[i],_tables[i]?.SelectedItems.OfType<Track>().ToArray()??[]);
            RefreshPlayerFlags();
        }
        finally{_refreshingCommunity=false;}
    }
    private async Task PublishCommunityFlagAsync(Track track,string flag,bool value)
    {
        if(_server?.Collaboration is not {} store)return;
        var state=await store.ReadAsync();
        if(state.FileHashes.TryGetValue(track.Id,out var contentHash))
        {
            var copies=state.SharedFiles.Where(p=>p.Key.EndsWith(":"+contentHash,StringComparison.Ordinal)).ToArray();
            if(copies.Length>0)
            {
                var ids=copies.Select(p=>p.Value).ToHashSet();await _query.SetFlagAsync(ids.ToArray(),flag,value);
                var updating=_updatingClub;_updatingClub=true;
                try{foreach(var loaded in _panes.SelectMany(p=>p.Tracks).Concat(_player.CurrentTrack==null?[]:new[]{_player.CurrentTrack}).Where(t=>ids.Contains(t.Id)))typeof(Track).GetProperty(TrackMetadata.Get(flag).Binding)!.SetValue(loaded,value);}
                finally{_updatingClub=updating;}
            }
            await store.ChangeAsync(s=>
            {
                foreach(var copy in copies)
                {
                    if(!Guid.TryParse(copy.Key[..32],out var collectionId)||s.Collections.FirstOrDefault(c=>c.Id==collectionId) is not {} collection)continue;
                    var previous=s.SharedReviews.FirstOrDefault(r=>r.RootId==collection.RootId&&r.TrackId==copy.Value&&r.AuthorId==s.HostId);
                    var own=previous?.Tags??new();own=Collaboration.WithFlag(own,flag,value);
                    s.SharedReviews.RemoveAll(r=>r.RootId==collection.RootId&&r.TrackId==copy.Value&&r.AuthorId==s.HostId);
                    s.SharedReviews.Add(new(collection.RootId,s.HostId,Environment.MachineName,copy.Value,own,DateTime.UtcNow));
                    s.Activities.Add(new(Guid.NewGuid(),collection.RootId,s.HostId,Environment.MachineName,copy.Value,"review",flag+" = "+(value?"ja":"nein"),DateTime.UtcNow,track.DisplayTitle,track.DisplayArtist));
                }
            });
        }
        foreach(var item in state.ImportedTracks.Where(p=>p.Value==track.Id))
        {
            var split=item.Key.LastIndexOf(':');if(split<0||!Guid.TryParse(item.Key[..split],out var host)||!long.TryParse(item.Key[(split+1)..],out var remote))continue;
            var tags=state.PersonalTags.GetValueOrDefault(Collaboration.TrackIdentity(host,remote))??new();
            tags=Collaboration.WithFlag(tags,flag,value);
            await store.SavePersonalAsync(host,remote,tags);
            await store.ChangeAsync(s=>
            {
                foreach(var peer in s.Connections.Where(p=>p.Cached?.HostId==host&&s.Mirrors.Any(m=>m.PeerId==p.Id)))
                {
                    var key=peer.Id.ToString("N")+":"+remote;var pending=s.PendingReviews.GetValueOrDefault(key)??new();
                    s.PendingReviews[key]=Collaboration.WithFlag(pending,flag,value);
                }
            });
        }
        ScheduleCommunityRefresh();
    }
}
