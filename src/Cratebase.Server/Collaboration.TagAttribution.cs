using Cratebase.Core.Models;
namespace Cratebase.Server;
public sealed partial class Collaboration {
 public static CollabPersonalTags WithFlag(CollabPersonalTags tags,string field,bool value){
  var metadata=TrackMetadata.Get(field);if(metadata.Kind!=MetadataKind.Boolean)throw new ArgumentException("Keine Markierung.");var copy=tags with{};typeof(CollabPersonalTags).GetProperty(field=="club"?"Club":metadata.Binding)!.SetValue(copy,value);return copy;
 }
 public async Task SetCustomTagNameAsync(string key,string name,CancellationToken ct=default){
  if(!System.Text.RegularExpressions.Regex.IsMatch(key,"^custom[1-6]$")||string.IsNullOrWhiteSpace(name)||name.Trim().Length>32)throw new ArgumentException("Tagname muss 1–32 Zeichen enthalten.");
  var profile=await ReadAsync(ct);if(profile.OwnProfiles.Count>0){var link=profile.OwnProfiles.Values.Single();var peer=profile.Connections.Single(p=>p.Id==link.Peer) with{Key=link.Key,SessionSourceId=null};using var client=new CollaborationClient(this,tracks,roots,playlists);var labels=await client.RenameOwnProfileTag(peer,key,name.Trim(),ct);await ChangeAsync(s=>s.CustomTagNames=new(labels),ct);return;}
  await ChangeAsync(s=>s.CustomTagNames[key]=name.Trim(),ct);
 }
 private async Task<object> TagAttributionAsync(CollabState state,CollabGrant grant,Track track,bool owner,CancellationToken ct){
  var equivalents=new HashSet<long>{track.Id};if(state.FileHashes.TryGetValue(track.Id,out var hash)){foreach(var copy in state.SharedFiles.Where(p=>p.Key.EndsWith(":"+hash,StringComparison.Ordinal)))equivalents.Add(copy.Value);foreach(var copy in state.FileHashes.Where(p=>p.Value==hash))equivalents.Add(copy.Key);}
  var rows=state.SharedReviews.Where(r=>r.RootId==grant.RootId&&equivalents.Contains(r.TrackId)).OrderByDescending(r=>r.UpdatedUtc).ToArray();
  var personal=(await query.PersonalFlagsAsync([track.Id],ct)).GetValueOrDefault(track.Id)??new HashSet<string>();
  var own=new Dictionary<string,bool>();var others=new Dictionary<string,string>();
  foreach(var field in taggedFields){
   var property=typeof(CollabPersonalTags).GetProperty(field.Key=="club"?"Club":field.Property.Name)!;
   var mine=rows.FirstOrDefault(r=>r.AuthorId==grant.Id)?.Tags;var peers=rows.Where(r=>r.AuthorId!=grant.Id&&(!owner||r.AuthorId!=state.HostId)&&property.GetValue(r.Tags) is true).Select(r=>r.Author).Distinct().ToArray();
   var stored=(bool)field.Property.GetValue(track)!;
   own[field.Key]=owner?personal.Contains(field.Key)||stored&&peers.Length==0:property.GetValue(mine??new CollabPersonalTags()) is true;
   if(peers.Length>0)others[field.Key]=string.Join(", ",peers);else if(!owner&&stored)others[field.Key]="Bibliothek des Besitzers";
  }return new{own,others,labels=state.CustomTagNames};
 }
}
