using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    public async Task<int> ApplyGrantReviewsAsync(Guid grantId,CancellationToken ct=default)
    {
        var state=await ReadAsync(ct);var grant=state.Grants.FirstOrDefault(g=>g.Id==grantId&&g.ExpiresUtc>DateTime.UtcNow)??throw new KeyNotFoundException("Einladung fehlt.");
        if(!grant.Rights.ApplyLibraryTags)throw new UnauthorizedAccessException("Übernahme in die Hauptbibliothek ist nicht freigegeben.");
        var count=0;foreach(var review in state.SharedReviews.Where(r=>r.AuthorId==grantId).OrderBy(r=>r.UpdatedUtc))
        {try{await ApplyReviewToLibraryAsync(grant,review.TrackId,review.Tags,ct,true);count++;}catch(KeyNotFoundException){}}
        return count;
    }
    private async Task ApplyReviewToLibraryAsync(CollabGrant original,long id,CollabPersonalTags patch,CancellationToken ct,bool historical=false)
    {
        var state=await ReadAsync(ct);var grant=state.Grants.FirstOrDefault(g=>g.Id==original.Id&&g.ExpiresUtc>DateTime.UtcNow&&g.Rights.ApplyLibraryTags)??throw new UnauthorizedAccessException();
        if(historical){if(await tracks.GetByIdAsync(id,ct)==null)throw new KeyNotFoundException();}else await ListeningTrack(id,grant,await AccessScopeAsync(grant,ct),ct);
        // Only verified content identities connect collection copies with their library originals.
        var ids=new HashSet<long>{id};if(state.FileHashes.TryGetValue(id,out var hash))foreach(var pair in state.FileHashes.Where(p=>p.Value==hash))ids.Add(pair.Key);
        foreach(var (field,value) in new (string,bool?)[]{("club",patch.Club),("extended",patch.Extended),("intro",patch.Intro),("trash",patch.Trash),("banger",patch.Banger),("chill",patch.Chill),("ok",patch.Ok),("melodic",patch.Melodic),("abriss",patch.Abriss),("kinky",patch.Kinky),("goodvibes",patch.GoodVibes),("depressed",patch.Depressed),("remixbootleg",patch.RemixBootleg),("party",patch.Party),("classic",patch.Classic),("dark",patch.Dark),("uplifting",patch.Uplifting),("oldschool",patch.Oldschool),("love",patch.Love),("sadlove",patch.Sadlove),("funny",patch.Funny),("custom1",patch.Custom1),("custom2",patch.Custom2),("custom3",patch.Custom3),("custom4",patch.Custom4),("custom5",patch.Custom5),("custom6",patch.Custom6),("happylove",patch.Happylove),("remixrap",patch.Remixrap),("remixmetal",patch.Remixmetal),("remixpop",patch.Remixpop),("remixothers",patch.Remixothers),("remixschlager",patch.Remixschlager)})
            if(value is {} flag)await query.SetFlagAsync(ids.ToArray(),field,flag,ct);
        foreach(var target in ids)
        {
            var track=await tracks.GetByIdAsync(target,ct);if(track==null)continue;var fields=new List<string>();
            if(patch.Bpm is {} bpm){track.Bpm=bpm;fields.Add("bpm");}
            if(patch.Comment2 is {} comment2){track.Comment2=comment2;fields.Add("comment2");}
            if(patch.Rating is {} rating){track.Rating=rating;fields.Add("rating");}
            if(patch.Genre is {} genre){track.GenreRaw=genre;fields.Add("genre");}
            if(patch.SubGenre is {} subgenre){track.SubGenre=subgenre;fields.Add("subgenre");}
            if(patch.Comment is {} comment){track.Comment=comment;fields.Add("comment");}
            if(fields.Count>0)await tracks.UpdateMetadataAsync(track,fields,ct);
        }
        await EnsureTaggedMembershipAsync(id,ct:ct);
        await ChangeAsync(s=>{s.Audit.Add(new(DateTime.UtcNow,grant.Label,"Tags in Hauptbibliothek übernommen: Track "+id,null));if(s.Audit.Count>1000)s.Audit.RemoveRange(0,s.Audit.Count-1000);},ct);
    }
}
