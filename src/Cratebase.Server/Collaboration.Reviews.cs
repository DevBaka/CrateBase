using Microsoft.AspNetCore.Http;
using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    public static string TrackIdentity(Guid host,long track)=>$"{host:N}:{track}";
    public static CollabTrack ApplyTags(CollabTrack source,CollabPersonalTags? tags,bool inherit)
    {
        var t=inherit?source:source with{Club=false,Extended=false,Intro=false,Trash=false,Banger=false,Chill=false,Ok=false,Melodic=false,Abriss=false,Kinky=false,GoodVibes=false,Depressed=false,RemixBootleg=false,Party=false,Classic=false,Dark=false,Uplifting=false,Oldschool=false,Love=false,Sadlove=false,Funny=false,Custom1=false,Custom2=false,Custom3=false,Custom4=false,Custom5=false,Custom6=false,Happylove=false,Remixrap=false,Remixmetal=false,Remixpop=false,Remixothers=false,Remixschlager=false,Genre=null,SubGenre=null,Comment=null,Comment2=null,Color=null,Rating=0};
        return tags==null?t:t with{Club=tags.Club??t.Club,Extended=tags.Extended??t.Extended,Intro=tags.Intro??t.Intro,Trash=tags.Trash??t.Trash,Banger=tags.Banger??t.Banger,Chill=tags.Chill??t.Chill,Ok=tags.Ok??t.Ok,Melodic=tags.Melodic??t.Melodic,Abriss=tags.Abriss??t.Abriss,Kinky=tags.Kinky??t.Kinky,GoodVibes=tags.GoodVibes??t.GoodVibes,Depressed=tags.Depressed??t.Depressed,RemixBootleg=tags.RemixBootleg??t.RemixBootleg,Party=tags.Party??t.Party,Classic=tags.Classic??t.Classic,Dark=tags.Dark??t.Dark,Uplifting=tags.Uplifting??t.Uplifting,Oldschool=tags.Oldschool??t.Oldschool,Love=tags.Love??t.Love,Sadlove=tags.Sadlove??t.Sadlove,Funny=tags.Funny??t.Funny,Custom1=tags.Custom1??t.Custom1,Custom2=tags.Custom2??t.Custom2,Custom3=tags.Custom3??t.Custom3,Custom4=tags.Custom4??t.Custom4,Custom5=tags.Custom5??t.Custom5,Custom6=tags.Custom6??t.Custom6,Happylove=tags.Happylove??t.Happylove,Remixrap=tags.Remixrap??t.Remixrap,Remixmetal=tags.Remixmetal??t.Remixmetal,Remixpop=tags.Remixpop??t.Remixpop,Remixothers=tags.Remixothers??t.Remixothers,Remixschlager=tags.Remixschlager??t.Remixschlager,Genre=tags.Genre??t.Genre,SubGenre=tags.SubGenre??t.SubGenre,Comment=tags.Comment??t.Comment,Rating=tags.Rating??t.Rating,Bpm=tags.Bpm??t.Bpm,Comment2=tags.Comment2??t.Comment2};
    }
    public Task SavePersonalAsync(Guid host,long track,CollabPersonalTags tags,CancellationToken ct=default)
    {ValidateTags(tags);return ChangeAsync(s=>s.PersonalTags[TrackIdentity(host,track)]=tags,ct);}
    private static void ValidateTags(CollabPersonalTags tags)
    {if(tags.Bpm.HasValue&&(!double.IsFinite(tags.Bpm.Value)||tags.Bpm.Value is <20 or >400)||tags.Comment2?.Length>4000||tags.Rating is <0 or >5||tags.Genre?.Length>500||tags.SubGenre?.Length>500||tags.Comment?.Length>4000||tags.Review?.Length>8000||tags.Lists?.Length>100||tags.Lists?.Any(l=>string.IsNullOrWhiteSpace(l)||l.Length>200)==true)throw new ArgumentException("Bewertung oder Text zu lang/ungültig.");}
    private async Task HandleReviewsAsync(HttpContext context,CollabGrant grant,PlaylistNode[] scope,Action changed)
    {
        var ct=context.RequestAborted;var feed=context.Request.Path.Value!.EndsWith("/feed",StringComparison.Ordinal);
        if(context.Request.Query["labels"]=="1"){
            if(HttpMethods.IsGet(context.Request.Method)){await context.Response.WriteAsJsonAsync((await ReadAsync(ct)).CustomTagNames,ct);return;}
            if(!HttpMethods.IsPost(context.Request.Method)||!grant.Rights.EditPlaylists&&!context.Items.ContainsKey("owner-tags"))throw new UnauthorizedAccessException();
            var input=await context.Request.ReadFromJsonAsync<Dictionary<string,string>>(ct)??throw new ArgumentException("Tagname fehlt.");
            await SetCustomTagNameAsync(input.GetValueOrDefault("key")??"",input.GetValueOrDefault("name")??"",ct);changed();await context.Response.WriteAsJsonAsync(new{ok=true},ct);return;
        }
        if(HttpMethods.IsGet(context.Request.Method))
        {
            var current=await ReadAsync(ct);
            if(feed)
            {
                var result=new List<CollabActivity>();
                foreach(var item in current.Activities.Where(a=>a.RootId==grant.RootId).OrderByDescending(a=>a.AtUtc).Take(200))
                {try{await ListeningTrack(item.TrackId,grant,scope,ct);result.Add(item);}catch(KeyNotFoundException){}}
                await context.Response.WriteAsJsonAsync(result,ct);return;
            }
            if(!long.TryParse(context.Request.Query["track"],out var id))throw new ArgumentException("Track fehlt.");await ListeningTrack(id,grant,scope,ct);
            if(context.Request.Query["attribution"]=="1"){var attributionTrack=await ListeningTrack(id,grant,scope,ct);await context.Response.WriteAsJsonAsync(await TagAttributionAsync(current,grant,attributionTrack,context.Items.ContainsKey("owner-tags"),ct),ct);return;}
            await context.Response.WriteAsJsonAsync(current.SharedReviews.Where(r=>r.RootId==grant.RootId&&r.TrackId==id).ToArray(),ct);return;
        }
        if(!HttpMethods.IsPost(context.Request.Method)){context.Response.StatusCode=405;return;}
        CollabActivityPost? activity=null;CollabPersonalTags? tags=null;long track;
        if(feed){activity=await context.Request.ReadFromJsonAsync<CollabActivityPost>(ct)??throw new ArgumentException("Aktivität fehlt.");track=activity.TrackId;if(activity.Kind!="collection"||string.IsNullOrWhiteSpace(activity.Text)||activity.Text.Length>200)throw new ArgumentException("Ungültige Collection-Aktivität.");}
        else{if(!long.TryParse(context.Request.Query["track"],out track))throw new ArgumentException("Track fehlt.");tags=await context.Request.ReadFromJsonAsync<CollabPersonalTags>(ct)??throw new ArgumentException("Review fehlt.");ValidateTags(tags);tags=tags with{Lists=null};}
        var sync=context.Request.Query["library"]=="true";var patch=tags;
        if(sync&&!grant.Rights.ApplyLibraryTags)throw new UnauthorizedAccessException("Übernahme in die Hauptbibliothek ist nicht freigegeben.");
        var sourceTrack=await ListeningTrack(track,grant,scope,ct);
        await ChangeAsync(s=>
        {
            if(!s.Grants.Any(g=>g.Id==grant.Id&&g.ExpiresUtc>DateTime.UtcNow))throw new UnauthorizedAccessException();
            var now=DateTime.UtcNow;
            if(tags!=null)
            {
                var previous=s.SharedReviews.FirstOrDefault(r=>r.RootId==grant.RootId&&r.AuthorId==grant.Id&&r.TrackId==track);
                if(previous!=null)tags=tags with{Review=tags.Review??previous.Tags.Review,Club=tags.Club??previous.Tags.Club,Extended=tags.Extended??previous.Tags.Extended,Intro=tags.Intro??previous.Tags.Intro,Trash=tags.Trash??previous.Tags.Trash,Banger=tags.Banger??previous.Tags.Banger,Chill=tags.Chill??previous.Tags.Chill,Ok=tags.Ok??previous.Tags.Ok,Melodic=tags.Melodic??previous.Tags.Melodic,Abriss=tags.Abriss??previous.Tags.Abriss,Kinky=tags.Kinky??previous.Tags.Kinky,GoodVibes=tags.GoodVibes??previous.Tags.GoodVibes,Depressed=tags.Depressed??previous.Tags.Depressed,RemixBootleg=tags.RemixBootleg??previous.Tags.RemixBootleg,Party=tags.Party??previous.Tags.Party,Classic=tags.Classic??previous.Tags.Classic,Dark=tags.Dark??previous.Tags.Dark,Uplifting=tags.Uplifting??previous.Tags.Uplifting,Oldschool=tags.Oldschool??previous.Tags.Oldschool,Love=tags.Love??previous.Tags.Love,Sadlove=tags.Sadlove??previous.Tags.Sadlove,Funny=tags.Funny??previous.Tags.Funny,Custom1=tags.Custom1??previous.Tags.Custom1,Custom2=tags.Custom2??previous.Tags.Custom2,Custom3=tags.Custom3??previous.Tags.Custom3,Custom4=tags.Custom4??previous.Tags.Custom4,Custom5=tags.Custom5??previous.Tags.Custom5,Custom6=tags.Custom6??previous.Tags.Custom6,Happylove=tags.Happylove??previous.Tags.Happylove,Remixrap=tags.Remixrap??previous.Tags.Remixrap,Remixmetal=tags.Remixmetal??previous.Tags.Remixmetal,Remixpop=tags.Remixpop??previous.Tags.Remixpop,Remixothers=tags.Remixothers??previous.Tags.Remixothers,Remixschlager=tags.Remixschlager??previous.Tags.Remixschlager,Rating=tags.Rating??previous.Tags.Rating,Genre=tags.Genre??previous.Tags.Genre,SubGenre=tags.SubGenre??previous.Tags.SubGenre,Comment=tags.Comment??previous.Tags.Comment,Bpm=tags.Bpm??previous.Tags.Bpm,Comment2=tags.Comment2??previous.Tags.Comment2};
                s.SharedReviews.RemoveAll(r=>r.RootId==grant.RootId&&r.AuthorId==grant.Id&&r.TrackId==track);
                if(s.SharedReviews.Count>=100_000)throw new InvalidOperationException("Review-Speicher voll.");
                s.SharedReviews.Add(new(grant.RootId,grant.Id,grant.Label,track,tags,now));
            }
            s.Activities.Add(new(Guid.NewGuid(),grant.RootId,grant.Id,grant.Label,track,tags==null?"collection":"review",tags?.Review??tags?.Comment??activity?.Text??"Bewertung/Tags aktualisiert",now,sourceTrack.DisplayTitle,sourceTrack.DisplayArtist,tags?.Rating));
            if(s.Activities.Count>1000)s.Activities.RemoveRange(0,s.Activities.Count-1000);
        },ct);
        if(patch!=null&&context.Items.ContainsKey("owner-tags"))await RecordPersonalSelectionAsync(track,patch,ct);
        if(patch!=null&&grant.Rights.EditPlaylists)
        {
            var reviewState=await ReadAsync(ct);var shared=reviewState.Collections.FirstOrDefault(c=>c.Shared&&c.RootId==grant.RootId);
            var marked=taggedFields.Any(f=>typeof(CollabPersonalTags).GetProperty(f.Property.Name)?.GetValue(patch) is true);
            var existingCopy=shared!=null&&reviewState.FileHashes.TryGetValue(track,out var reviewHash)&&reviewState.SharedFiles.ContainsKey(shared.Id.ToString("N")+":"+reviewHash);
            if(shared!=null&&(marked||existingCopy))
            {
                var copy=await AddToSharedAsync(shared.Id,sourceTrack,ct);
                foreach(var field in taggedFields)if(typeof(CollabPersonalTags).GetProperty(field.Property.Name)?.GetValue(patch) is bool value)await query.SetFlagAsync([copy.Id],field.Key,value,ct);
                if(copy.Id!=track)await ChangeAsync(s=>{s.SharedReviews.RemoveAll(r=>r.RootId==grant.RootId&&r.AuthorId==grant.Id&&r.TrackId==copy.Id);s.SharedReviews.Add(new(grant.RootId,grant.Id,grant.Label,copy.Id,tags!,DateTime.UtcNow));},ct);
            }
        }
        if(sync&&patch!=null)await ApplyReviewToLibraryAsync(grant,track,patch,ct);changed();await context.Response.WriteAsJsonAsync(new{ok=true,libraryApplied=sync&&patch!=null},ct);
    }
}
