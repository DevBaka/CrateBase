using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Cratebase.Core.Models;

namespace Cratebase.Server;

public sealed record OwnProfileTrack(Guid Host,long Track,string? Hash=null)
{
    public string Key=>Hash is {Length:64}?"sha:"+Hash.ToUpperInvariant():$"src:{Host:N}:{Track}";
}
public sealed record OwnProfileFlag(OwnProfileTrack Source,string Field,bool Value,long Revision=0)
{public string Key=>Source.Key+"|"+Field;}
public sealed record OwnProfileAlias(OwnProfileTrack Source,string? DisplayHash=null);
public sealed record OwnProfileLink(Guid Peer,string Key,long Cursor=0,string Status="Verbunden",int Conflicts=0);
public sealed record OwnProfilePair(string Code,Guid Device,string Name="Eigenes Gerät",Dictionary<string,string>? Labels=null);
public sealed record OwnProfileReceipt(Guid Host,string Key,string Name,Dictionary<string,string>? Labels=null);
public sealed record OwnProfilePost(long Cursor,OwnProfileFlag[] Changes);
public sealed record OwnProfilePage(long Cursor,bool More,OwnProfileFlag[] Flags,string[] Accepted,string[] Conflicts,Dictionary<string,string>? Labels=null);

public sealed partial class Collaboration
{
    private readonly SemaphoreSlim ownProfileGate=new(1,1);
    private readonly object ownCodeGate=new();private string? ownCode;private DateTime ownCodeExpires;
    private readonly Dictionary<Guid,(DateTime At,int Count)> ownPairAttempts=[];
    public string CreateOwnProfileCode()
    {
        lock(ownCodeGate){ownCode=Convert.ToHexString(RandomNumberGenerator.GetBytes(8));ownCodeExpires=DateTime.UtcNow.AddMinutes(5);return ownCode;}
    }
    private bool AcceptOwnProfileCode(Guid grant,string value)
    {
        lock(ownCodeGate)
        {
            var attempt=ownPairAttempts.GetValueOrDefault(grant);if(DateTime.UtcNow-attempt.At>TimeSpan.FromMinutes(5))attempt=(DateTime.UtcNow,0);
            ownPairAttempts[grant]=(attempt.At,attempt.Count+1);if(attempt.Count>=5)return false;
            if(ownCode==null||DateTime.UtcNow>ownCodeExpires||value.Length!=ownCode.Length||!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(value.ToUpperInvariant()),Encoding.ASCII.GetBytes(ownCode)))return false;
            ownCode=null;return true;
        }
    }
    internal async Task HandleOwnProfileAsync(HttpContext context,CollabGrant grant,Action changed)
    {
        var ct=context.RequestAborted;var current=await ReadAsync(ct);
        if(!HttpMethods.IsPost(context.Request.Method))throw new UnauthorizedAccessException();
        if(context.Request.Path.Value!.EndsWith("/pair",StringComparison.Ordinal))
        {
            var input=await context.Request.ReadFromJsonAsync<OwnProfilePair>(ct)??throw new ArgumentException("Code fehlt.");
            if(!grant.Rights.Stream||input.Device==Guid.Empty||current.OwnProfiles.Count>0)throw new UnauthorizedAccessException();
            if(!ValidOwnLabels(input.Labels))throw new ArgumentException("Ungültige eigene Tag-Namen.");
            if(input.Labels?.Any(p=>current.CustomTagNames.TryGetValue(p.Key,out var old)&&!string.Equals(old,p.Value,StringComparison.OrdinalIgnoreCase))==true)throw new ArgumentException("Eigene Tag-Felder heißen auf beiden PCs unterschiedlich. Ihre Namen vor dem Koppeln angleichen, damit keine verschiedenen Tags vermischt werden.");
            if(!AcceptOwnProfileCode(grant.Id,input.Code?.Trim()??""))throw new UnauthorizedAccessException("Gerätecode ungültig oder abgelaufen.");
            ValidateName(input.Name);var key=await InviteAsync(0,"Eigenes Gerät · "+input.Name,new(false),DateTime.UtcNow.AddDays(365),true,ct,true);
            await ChangeAsync(s=>{var issued=s.Grants.Single(g=>g.KeyHash==Hash(key));s.OwnProfileGrants[issued.Id]=input.Device;foreach(var label in input.Labels??[])s.CustomTagNames.TryAdd(label.Key,label.Value);},ct);
            await context.Response.WriteAsJsonAsync(new OwnProfileReceipt(current.HostId,key,ParticipantName,(await ReadAsync(ct)).CustomTagNames),ct);return;
        }
        if(!current.OwnProfileGrants.ContainsKey(grant.Id))throw new UnauthorizedAccessException();
        if(context.Request.Path.Value!.EndsWith("/resolve",StringComparison.Ordinal))
        {
            var input=await context.Request.ReadFromJsonAsync<OwnProfileTrack>(ct)??throw new ArgumentException("Track fehlt.");
            if(input.Host==Guid.Empty||input.Track<=0)throw new ArgumentException("Ungültiger Track.");
            var resolved=input.Host==current.HostId?await OwnTrackReference(input.Track,current,ct):null;
            await context.Response.WriteAsJsonAsync(resolved??input,ct);return;
        }
        if(context.Request.Path.Value!.EndsWith("/disconnect",StringComparison.Ordinal))
        {await RevokeAsync(grant.Id,ct);await ChangeAsync(s=>s.OwnProfileGrants.Remove(grant.Id),ct);await context.Response.WriteAsJsonAsync(new{ok=true},ct);return;}
        if(context.Request.Path.Value!.EndsWith("/labels",StringComparison.Ordinal))
        {
            var labels=await context.Request.ReadFromJsonAsync<Dictionary<string,string>>(ct)??throw new ArgumentException("Tagname fehlt.");
            if(labels.Count!=1||!ValidOwnLabels(labels))throw new ArgumentException("Ungültiger eigener Tagname.");
            var label=labels.Single();await SetCustomTagNameAsync(label.Key,label.Value,ct);changed();await context.Response.WriteAsJsonAsync((await ReadAsync(ct)).CustomTagNames,ct);return;
        }
        var post=await context.Request.ReadFromJsonAsync<OwnProfilePost>(ct)??throw new ArgumentException("Tagdaten fehlen.");
        if(post.Cursor<0||post.Changes.Length>100||post.Changes.Any(f=>!ValidOwnFlag(f))||post.Changes.DistinctBy(f=>f.Key).Count()!=post.Changes.Length)throw new ArgumentException("Ungültige Tagdaten.");
        await ownProfileGate.WaitAsync(ct);
        try
        {
            await CollectOwnChangesCore(ct);var accepted=new List<string>();var conflicts=new List<string>();var updates=new List<OwnProfileFlag>();current=await ReadAsync(ct);
            foreach(var input in post.Changes)
            {
                var previous=current.OwnProfileFlags.GetValueOrDefault(input.Key);
                if(previous!=null&&previous.Value!=input.Value&&input.Revision<previous.Revision){conflicts.Add(input.Key);continue;}
                if(previous?.Value!=input.Value)
                {
                    await ApplyOwnFlag(input,ct);updates.Add(input);
                }
                accepted.Add(input.Key);
            }
            if(updates.Count>0)await ChangeAsync(s=>{foreach(var update in updates)s.OwnProfileFlags[update.Key]=update with{Revision=++s.OwnProfileRevision};},ct);
            current=await ReadAsync(ct);var page=current.OwnProfileFlags.Values.Where(f=>f.Revision>post.Cursor).OrderBy(f=>f.Revision).Take(200).ToArray();
            var cursor=page.LastOrDefault()?.Revision??post.Cursor;
            var returned=page.Concat(conflicts.Select(key=>current.OwnProfileFlags[key])).DistinctBy(f=>f.Key).ToArray();
            await context.Response.WriteAsJsonAsync(new OwnProfilePage(cursor,current.OwnProfileFlags.Values.Any(f=>f.Revision>cursor),returned,accepted.ToArray(),conflicts.ToArray(),current.CustomTagNames),ct);
            if(post.Changes.Length>0)changed();
        }
        finally{ownProfileGate.Release();}
    }
    private static bool ValidOwnFlag(OwnProfileFlag f)=>f.Source.Host!=Guid.Empty&&f.Source.Track>0&&f.Revision>=0&&(f.Source.Hash==null||f.Source.Hash.Length==64&&f.Source.Hash.All(Uri.IsHexDigit))&&taggedFields.Any(t=>t.Key==f.Field);
    internal static bool ValidOwnLabels(Dictionary<string,string>? labels)=>labels==null||labels.Count<=6&&labels.All(p=>p.Key.Length==7&&p.Key.StartsWith("custom",StringComparison.Ordinal)&&p.Key[6] is >= '1' and <= '6'&&!string.IsNullOrWhiteSpace(p.Value)&&p.Value.Length<=32);
    private async Task CollectOwnChangesCore(CancellationToken ct)
    {
        for(var batch=0;batch<10;batch++)
        {
            var saved=await ReadAsync(ct);var rows=await query.PersonalTagChangesAsync(saved.OwnProfileJournal,1000,ct);if(rows.Count==0)return;
            var changes=new List<OwnProfileFlag>();var resolved=new Dictionary<long,OwnProfileTrack?>();
            foreach(var row in rows)
            {
                if(!resolved.TryGetValue(row.TrackId,out var source))resolved[row.TrackId]=source=await OwnTrackReference(row.TrackId,saved,ct);
                if(source!=null)changes.Add(new(source,row.Field,row.Value));
            }
            await ChangeAsync(s=>
            {
                foreach(var flag in changes)
                {
                    var old=s.OwnProfileFlags.GetValueOrDefault(flag.Key);if(old?.Value==flag.Value)continue;
                    var next=flag with{Revision=s.OwnProfiles.Count==0?++s.OwnProfileRevision:old?.Revision??0};s.OwnProfileFlags[flag.Key]=next;
                    if(s.OwnProfiles.Count>0)s.OwnProfilePending[flag.Key]=next;
                }
                s.OwnProfileJournal=rows[^1].Sequence;
            },ct);
        }
    }
    private async Task<OwnProfileTrack?> OwnTrackReference(long id,CollabState saved,CancellationToken ct)
    {
        if(saved.OwnProfileTracks.TryGetValue(id,out var remote))
        {
            if(remote.Hash==null&&saved.OwnProfiles.Count>0)
            {
                var link=saved.OwnProfiles.Values.Single();var peer=saved.Connections.Single(p=>p.Id==link.Peer) with{Key=link.Key,SessionSourceId=null};
                using var client=new CollaborationClient(this,tracks,roots,playlists);var resolved=await client.ResolveOwnProfileTrack(peer,remote,ct);
                if(resolved.Host==Guid.Empty||resolved.Track<=0||resolved.Hash is { } h&&(h.Length!=64||!h.All(Uri.IsHexDigit)))throw new IOException("Ungültige Quellidentität.");
                if(resolved.Key!=remote.Key){await ChangeAsync(s=>{s.OwnProfileTracks[id]=resolved;s.OwnProfileAliases[TrackIdentity(remote.Host,remote.Track)]=new(resolved,remote.Hash);},ct);return resolved;}
            }
            return remote;
        }
        var track=await tracks.GetByIdAsync(id,ct);if(track==null)return null;
        var hash=saved.FileHashes.GetValueOrDefault(id)??track.ContentHash;
        if(hash!=null&&track.ContentHash==null)await tracks.SetContentHashAsync([id],hash,ct);
        if(hash==null)
        {
            var root=(await roots.GetAllAsync(ct)).FirstOrDefault(r=>r.Id==track.LibraryRootId);
            if(root!=null)
            {
                var path=LibraryServer.ContainedPath(root.Path,track.RelativePath);
                if(File.Exists(path)){await using var file=File.OpenRead(path);hash=Convert.ToHexString(await SHA256.HashDataAsync(file,ct));await tracks.SetContentHashAsync([id],hash,ct);await ChangeAsync(s=>s.FileHashes[id]=hash,ct);}
            }
        }
        return new(saved.HostId,id,hash);
    }
    private async Task ApplyOwnFlag(OwnProfileFlag flag,CancellationToken ct)
    {
        var saved=await ReadAsync(ct);var ids=new HashSet<long>();
        if(flag.Source.Hash is {} hash){ids.UnionWith(await query.ContentTrackIdsAsync(hash,ct));ids.UnionWith(saved.FileHashes.Where(p=>string.Equals(p.Value,hash,StringComparison.OrdinalIgnoreCase)).Select(p=>p.Key));}
        if(flag.Source.Host==saved.HostId&&await tracks.GetByIdAsync(flag.Source.Track,ct)!=null)ids.Add(flag.Source.Track);
        if(saved.ImportedTracks.TryGetValue(flag.Source.Host+":"+flag.Source.Track,out var imported))ids.Add(imported);
        ids.UnionWith(saved.OwnProfileTracks.Where(p=>p.Value.Key==flag.Source.Key).Select(p=>p.Key));
        if(ids.Count==0)return;
        await query.RecordPersonalFlagAsync(ids.ToArray(),flag.Field,flag.Value,ct);
        await query.SetFlagAsync(ids.ToArray(),flag.Field,flag.Value,ct);
        if(!flag.Value)
        {
            var property=taggedFields.Single(f=>f.Key==flag.Field).Property;
            var tagProperty=typeof(CollabPersonalTags).GetProperty(flag.Field=="club"?"Club":property.Name)!;
            var peers=saved.SharedReviews.Where(r=>ids.Contains(r.TrackId)&&r.AuthorId!=saved.HostId&&!saved.OwnProfileGrants.ContainsKey(r.AuthorId)&&tagProperty.GetValue(r.Tags) is true).Select(r=>r.TrackId).Distinct().ToArray();
            if(peers.Length>0)await query.SetFlagAsync(peers,flag.Field,true,ct);
        }
        if(flag.Value)
            foreach(var id in ids)
            {
                var known=await ReadAsync(ct);var target=known.Collections.FirstOrDefault(c=>c.Id==known.TaggedCollectionId);
                if(target!=null&&known.FileHashes.TryGetValue(id,out var content)&&known.SharedFiles.ContainsKey(target.Id.ToString("N")+":"+content))continue;
                try{await EnsureTaggedMembershipAsync(id,flag.Field,flag.Value,ct);}catch(IOException){/* Personal ownership is durable even if an original is temporarily unavailable. */}
            }
    }
    public static CollabPersonalTags OwnRemoteTags(CollabState state,Guid host,CollabTrack track)
    {
        var result=state.PersonalTags.GetValueOrDefault(TrackIdentity(host,track.Id))??new();var hash=track.ContentHash??state.OwnProfileTracks.Values.FirstOrDefault(t=>t.Host==host&&t.Track==track.Id&&t.Hash!=null)?.Hash;var source=new OwnProfileTrack(host,track.Id,hash);
        if(state.OwnProfileAliases.TryGetValue(TrackIdentity(host,track.Id),out var alias)&&(track.ContentHash==null||alias.DisplayHash==null||string.Equals(track.ContentHash,alias.DisplayHash,StringComparison.OrdinalIgnoreCase)))source=alias.Source;
        var fallback=new OwnProfileTrack(host,track.Id).Key;
        foreach(var field in taggedFields)
        {
            var flag=state.OwnProfileFlags.GetValueOrDefault(source.Key+"|"+field.Key)??state.OwnProfileFlags.GetValueOrDefault(fallback+"|"+field.Key);
            if(flag!=null)result=WithFlag(result,field.Key,flag.Value);
        }
        return result;
    }
    internal async Task ApplyKnownOwnProfileFlagsAsync(long id,string hash,CancellationToken ct)
    {
        var saved=await ReadAsync(ct);var key="sha:"+hash.ToUpperInvariant();
        foreach(var field in taggedFields)if(saved.OwnProfileFlags.TryGetValue(key+"|"+field.Key,out var flag))
        {await query.RecordPersonalFlagAsync([id],flag.Field,flag.Value,ct);await query.SetFlagAsync([id],flag.Field,flag.Value,ct);}
    }
}
