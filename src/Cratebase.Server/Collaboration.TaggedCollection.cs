using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private readonly SemaphoreSlim taggedTargetGate=new(1,1);
    private int taggedOffset;
    private static readonly (string Key,System.Reflection.PropertyInfo Property)[] taggedFields=TrackMetadata.Fields.Where(f=>f.Kind==MetadataKind.Boolean).Select(f=>(f.Key,typeof(Track).GetProperty(f.Binding)!)).ToArray();
    public static bool HasPlayerTags(Track track)=>taggedFields.Any(f=>(bool)f.Property.GetValue(track)!);
    public async Task<CollabCollection?> EnsureTaggedCollectionAsync(bool create=false,CancellationToken ct=default)
    {
        await taggedTargetGate.WaitAsync(ct);
        try
        {
            var current=await ReadAsync(ct);
            var target=current.Collections.FirstOrDefault(c=>c.Id==current.TaggedCollectionId&&c.Shared)
                ??current.Collections.FirstOrDefault(c=>c.Shared&&(c.Name.Equals("Hetzers",StringComparison.OrdinalIgnoreCase)||c.Name.Equals("Shared Collection",StringComparison.OrdinalIgnoreCase)));
            if(target==null&&create){var created=await CreateAsync("Shared Collection",ct);target=await EnableSharedAsync(created.RootId,ct:ct);}
            if(target==null)return null;
            if(target.Name.Equals("Hetzers",StringComparison.OrdinalIgnoreCase))
            {
                await playlists.RenameAsync(target.RootId,"Shared Collection",ct);
                target=target with{Name="Shared Collection"};
            }
            var chosen=target;
            defaultPresenceRoot=chosen.RootId;
            if(current.TaggedCollectionId!=chosen.Id||current.Collections.Any(c=>c.Id==chosen.Id&&c.Name!=chosen.Name))
                await ChangeAsync(s=>{s.TaggedCollectionId=chosen.Id;var index=s.Collections.FindIndex(c=>c.Id==chosen.Id);if(index>=0)s.Collections[index]=chosen;},ct);
            return chosen;
        }
        finally{taggedTargetGate.Release();}
    }
    public async Task EnsureTaggedMembershipAsync(long id,string? changedField=null,bool? changedValue=null,CancellationToken ct=default)
    {
        var target=await EnsureTaggedCollectionAsync(ct:ct);if(target==null)return;
        var current=await ReadAsync(ct);
        if(changedField!=null&&changedValue.HasValue&&current.FileHashes.TryGetValue(id,out var hash))
        {
            var related=current.FileHashes.Where(p=>p.Value==hash).Select(p=>p.Key).ToArray();
            await query.SetFlagAsync(related,changedField,changedValue.Value,ct);
        }
        var track=await tracks.GetByIdAsync(id,ct);if(track==null||!HasPlayerTags(track))return;
        var copy=await AddToSharedAsync(target.Id,track,ct);
        // Preserve existing marks on a previously shared copy, and merge positive source marks.
        foreach(var field in taggedFields)
            if((bool)field.Property.GetValue(track)!)await query.SetFlagAsync([copy.Id],field.Key,true,ct);
    }
    public async Task RecordPersonalSelectionAsync(long id,CollabPersonalTags tags,CancellationToken ct=default)
    {
        foreach(var field in taggedFields)if(typeof(CollabPersonalTags).GetProperty(field.Property.Name)?.GetValue(tags) is bool value)await query.RecordPersonalFlagAsync([id],field.Key,value,ct);
    }
    public async Task ReconcileTaggedCollectionAsync(CancellationToken ct=default)
    {
        var target=await EnsureTaggedCollectionAsync(ct:ct);if(target==null)return;
        var request=new TrackQuery(new(LibraryTargetKind.Collection,"Persönliche Bibliothek"),Limit:100,Offset:taggedOffset,
            SmartRules:taggedFields.Select(f=>new MetadataFilter(f.Key,MetadataOperator.Equals,"true")).ToArray(),SmartMatchAny:true);
        var page=await query.QueryAsync(request,ct);var current=await ReadAsync(ct);var localRoots=(await roots.GetAllAsync(ct)).ToDictionary(r=>r.Id);
        foreach(var track in page)
        {
            if(current.FileHashes.TryGetValue(track.Id,out var hash)&&current.SharedFiles.TryGetValue(target.Id.ToString("N")+":"+hash,out var sharedId))
            {
                var shared=await tracks.GetByIdAsync(sharedId,ct);
                if(shared!=null&&localRoots.TryGetValue(shared.LibraryRootId,out var sharedRoot)&&File.Exists(LibraryServer.ContainedPath(sharedRoot.Path,shared.RelativePath)))
                {
                    await tracks.SetContentHashAsync([track.Id,sharedId],hash,ct);
                    foreach(var field in taggedFields)if((bool)field.Property.GetValue(track)!&&!(bool)field.Property.GetValue(shared)!)await query.SetFlagAsync([sharedId],field.Key,true,ct);
                    await playlists.AddTracksAsync(await SharedInboxAsync(target.RootId,ct),[sharedId],ct);continue;
                }
            }
            try{await EnsureTaggedMembershipAsync(track.Id,ct:ct);}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
            {await ChangeAsync(s=>s.MirrorErrors[Guid.Empty]="Shared Collection: Kopie ausstehend · "+track.DisplayTitle+" · "+ex.Message,ct);}
        }
        taggedOffset=page.Count<100?0:taggedOffset+page.Count;
    }
}
