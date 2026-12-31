namespace Cratebase.Server;
public sealed partial class CollaborationClient
{
    public async Task RefreshSharedReviewsAsync(CollabConnection peer,CancellationToken ct=default)
    {
        var catalog=CachedCatalog(peer)??peer.Cached;if(catalog==null)return;
        var gathered=new List<CollabReview>();
        var known=(await store.ReadAsync(ct)).PeerReviewVersions.GetValueOrDefault(peer.Id);string? version=null;
        for(var offset=0;;offset+=200)
        {
            using var response=await Send(peer,"review-snapshot?offset="+offset+(offset==0&&known!=null?"&revision="+Uri.EscapeDataString(known):""),ct);var page=await Metadata<CollabReviewPage>(response,ct);
            if(page.Unchanged)return;version=page.Revision;
            if(page.Reviews.Length>200||page.Total>100_000)throw new IOException("Review-Katalog zu groß.");
            gathered.AddRange(page.Reviews);
            if(offset+200>=page.Total)break;
        }
        await store.ChangeAsync(s=>{foreach(var group in gathered.GroupBy(r=>r.TrackId))s.CachedReviews[Collaboration.TrackIdentity(catalog.HostId,group.Key)]=group.DistinctBy(r=>r.AuthorId).ToArray();if(version!=null)s.PeerReviewVersions[peer.Id]=version;},ct);
    }
    public async Task RefreshLocalTagsAsync(CollabState state,Guid host,IReadOnlyCollection<long> remoteIds,CancellationToken ct=default)
    {
        var mapping=remoteIds.Select(id=>(Remote:id,Local:state.ImportedTracks.GetValueOrDefault(host+":"+id))).Where(p=>p.Local>0).ToArray();
        if(mapping.Length==0)return;var local=(await tracks.GetByIdsAsync(mapping.Select(p=>p.Local).Distinct().ToArray(),ct)).ToDictionary(t=>t.Id);
        foreach(var pair in mapping)if(local.TryGetValue(pair.Local,out var t))
        {
            var identity=Collaboration.TrackIdentity(host,pair.Remote);var previous=state.PersonalTags.GetValueOrDefault(identity);
            state.PersonalTags[identity]=new(t.ClubReady,t.Extended,t.Intro,t.Trash,t.GenreRaw,t.SubGenre,t.Comment,t.Rating,previous?.Lists,previous?.Review,t.Banger,Chill:t.Chill,Ok:t.Ok,Melodic:t.Melodic,Abriss:t.Abriss,Kinky:t.Kinky,GoodVibes:t.GoodVibes,Depressed:t.Depressed,RemixBootleg:t.RemixBootleg,Party:t.Party,Classic:t.Classic,Dark:t.Dark,Uplifting:t.Uplifting,Oldschool:t.Oldschool,Love:t.Love,Sadlove:t.Sadlove,Funny:t.Funny,Custom1:t.Custom1,Custom2:t.Custom2,Custom3:t.Custom3,Custom4:t.Custom4,Custom5:t.Custom5,Custom6:t.Custom6,Happylove:t.Happylove,Remixrap:t.Remixrap,Remixmetal:t.Remixmetal,Remixpop:t.Remixpop,Remixothers:t.Remixothers,Remixschlager:t.Remixschlager);
        }
    }
    public async Task SavePersonalAsync(Guid host,CollabTrack source,CollabPersonalTags tags,CancellationToken ct=default,CollabConnection? sourcePeer=null)
    {
        var state=await store.ReadAsync(ct);
        // ImportedTracks predates the N-format keys used for reviews.
        var localId=state.ImportedTracks.GetValueOrDefault(host+":"+source.Id);var local=localId>0?await tracks.GetByIdAsync(localId,ct):null;
        if(local!=null){var localRoot=(await roots.GetAllAsync(ct)).FirstOrDefault(r=>r.Id==local.LibraryRootId);if(localRoot==null||!File.Exists(LibraryServer.ContainedPath(localRoot.Path,local.RelativePath)))local=null;}
        var marked=typeof(CollabPersonalTags).GetProperties().Any(p=>p.PropertyType==typeof(bool?)&&p.GetValue(tags) is true)||tags.Rating is >0||tags.Genre!=null||tags.SubGenre!=null||tags.Lists?.Length>0;
        if(local==null&&(marked||state.OwnProfiles.Count>0))
        {
            var peer=sourcePeer??store.AvailableSessionPeers.Concat(state.Connections).FirstOrDefault(p=>p.Cached?.HostId==host&&p.Cached.Rights.Download);
            if(peer?.Cached?.HostId!=host||peer.Cached.Rights.Download!=true)throw new IOException("Zum Taggen dieses fremden Songs wird Kopierrecht für die ausgewählte Quelle benötigt.");
            if(peer!=null)
            {
                var target=await store.EnsureTaggedCollectionAsync(create:true,ct:ct)??throw new IOException("Shared Collection fehlt.");
                var directory=target.Directory??Collaboration.DefaultCollectionDirectory(target.Name);Directory.CreateDirectory(directory);
                var selected=Collaboration.ApplyTags(source,tags,false) with{Genre=tags.Genre??source.Genre,SubGenre=tags.SubGenre??source.SubGenre};
                local=await ImportTrackAsync(peer,await CatalogAsync(peer,ct),selected,directory,ct,applySelectedTags:true,sharedCollection:target);localId=local.Id;
                await playlists.AddTracksAsync(await store.SharedInboxAsync(target.RootId,ct),[local.Id],ct);
            }
        }
        await store.SavePersonalAsync(host,source.Id,tags,ct);
        if(local==null)return;
        await store.RecordPersonalSelectionAsync(localId,tags,ct);
        var fields=new List<string>();
        if(tags.Genre!=null){local.GenreRaw=tags.Genre;fields.Add("genre");}if(tags.SubGenre!=null){local.SubGenre=tags.SubGenre;fields.Add("subgenre");}
        if(tags.Comment!=null){local.Comment=tags.Comment;fields.Add("comment");}if(tags.Rating is {} rating){local.Rating=rating;fields.Add("rating");}
        await tracks.UpdateMetadataAsync(local,fields,ct);
        foreach(var (field,value) in new[]{("club",tags.Club),("extended",tags.Extended),("intro",tags.Intro),("trash",tags.Trash),("banger",tags.Banger),("chill",tags.Chill),("ok",tags.Ok),("melodic",tags.Melodic),("abriss",tags.Abriss),("kinky",tags.Kinky),("goodvibes",tags.GoodVibes),("depressed",tags.Depressed),("remixbootleg",tags.RemixBootleg),("party",tags.Party),("classic",tags.Classic),("dark",tags.Dark),("uplifting",tags.Uplifting),("oldschool",tags.Oldschool),("love",tags.Love),("sadlove",tags.Sadlove),("funny",tags.Funny),("custom1",tags.Custom1),("custom2",tags.Custom2),("custom3",tags.Custom3),("custom4",tags.Custom4),("custom5",tags.Custom5),("custom6",tags.Custom6),("happylove",tags.Happylove),("remixrap",tags.Remixrap),("remixmetal",tags.Remixmetal),("remixpop",tags.Remixpop),("remixothers",tags.Remixothers),("remixschlager",tags.Remixschlager)})if(value is {} set)await store.QueryFlagAsync(localId,field,set,ct);
    }
    public async Task<CollabTrack> TrackAsync(CollabConnection peer,long track,CancellationToken ct=default)
    {using var response=await Send(peer,$"track/{track}",ct);return await Metadata<CollabTrack>(response,ct);}
    public async Task<CollabReview[]> ReviewsAsync(CollabConnection peer,Guid host,long track,CancellationToken ct=default)
    {
        using var response=await Send(peer,$"reviews?track={track}",ct);var reviews=await Metadata<CollabReview[]>(response,ct);
        if(reviews.Length>1000)throw new IOException("Zu viele Reviews.");
        await store.ChangeAsync(s=>s.CachedReviews[Collaboration.TrackIdentity(host,track)]=reviews,ct);return reviews;
    }
    public async Task PublishReviewAsync(CollabConnection peer,long track,CollabPersonalTags tags,CancellationToken ct=default)
    {using var response=await Send(peer,$"reviews?track={track}",ct,HttpMethod.Post,tags);}
    public async Task<CollabActivity[]> FeedAsync(CollabConnection peer,CancellationToken ct=default)
    {using var response=await Send(peer,"feed",ct);return await Metadata<CollabActivity[]>(response,ct);}
    public async Task PublishCollectionActivityAsync(CollabConnection peer,long track,string collection,CancellationToken ct=default)
    {using var response=await Send(peer,"feed",ct,HttpMethod.Post,new CollabActivityPost(track,"collection",collection));}
}
