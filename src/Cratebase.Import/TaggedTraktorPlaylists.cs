using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Cratebase.Core.Abstractions;
using Cratebase.Core.Models;

namespace Cratebase.Import;

/// <summary>Rebuilds only the managed playlist subtree; existing collection entries retain cues and grids.</summary>
public sealed class TaggedTraktorPlaylists(ILibraryQuery query,ILibraryRootRepository roots,IWorkspaceStateStore state)
{
    public const string FolderName="Cratebase Collection";
    private static readonly MetadataField[] Flags=TrackMetadata.Fields.Where(f=>f.Kind==MetadataKind.Boolean).ToArray();
    private static bool Tagged(Track t)=>Flags.Any(f=>(bool)typeof(Track).GetProperty(f.Binding)!.GetValue(t)!);
    private static string Uuid(string path)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("cratebase-managed-v1/"+path)))[..32];
    public async Task<XDocument> BuildAsync(CancellationToken ct=default)
    {
        var localRoots=(await roots.GetAllAsync(ct)).ToDictionary(r=>r.Id);
        var labels=new Dictionary<string,string>();using(var names=JsonDocument.Parse(await state.ReadAsync("collaboration-v1",ct)??"{}"))if(names.RootElement.TryGetProperty("CustomTagNames",out var customNames))foreach(var name in customNames.EnumerateObject())if(name.Value.GetString() is {} label)labels[name.Name]=label;
        string Label(MetadataField flag)=>flag.Key=="club"?"Club":labels.GetValueOrDefault(flag.Key)??flag.Label;
        async Task<Track[]> Read(LibraryTarget source,bool onlyTagged=false)
        {var rows=new List<Track>();for(var offset=0;;offset+=1000){var page=await query.QueryAsync(new(source,Sort:"title",Limit:1000,Offset:offset,SmartRules:onlyTagged?Flags.Select(f=>new MetadataFilter(f.Key,MetadataOperator.Equals,"true")).ToArray():null,SmartMatchAny:onlyTagged),ct);rows.AddRange(page);if(page.Count<1000)break;}return rows.ToArray();}
        var personal=await Read(new(LibraryTargetKind.PersonalCollection,"Persönliche Collection"));
        var club=await Read(new(LibraryTargetKind.ClubCollection,"Club Collection"));
        var shared=new List<Track>();
        using(var doc=JsonDocument.Parse(await state.ReadAsync("collaboration-v1",ct)??"{}"))
            if(doc.RootElement.TryGetProperty("Collections",out var collections))foreach(var item in collections.EnumerateArray())
                if(item.TryGetProperty("Shared",out var enabled)&&enabled.GetBoolean()&&item.TryGetProperty("RootId",out var id))shared.AddRange(await Read(new(LibraryTargetKind.PlaylistFolder,"Shared Collection",id.GetInt64())));
        // Older marks already existed before a shared copy was prepared.
        shared.AddRange((await Read(new(LibraryTargetKind.Collection,"Bibliothek"),true)).Where(Tagged));
        var entries=new Dictionary<string,XElement>(StringComparer.OrdinalIgnoreCase);
        var physical=new Dictionary<long,string>();
        string? Key(Track track)
        {
            if(physical.TryGetValue(track.Id,out var known))return known;
            if(!localRoots.TryGetValue(track.LibraryRootId,out var root))return null;
            var full=Path.GetFullPath(Path.Combine(root.Path,track.RelativePath));
            if(!Path.IsPathFullyQualified(full)||!File.Exists(full))return null;
            var volume=Path.GetPathRoot(full)!;var parts=full[volume.Length..].Replace('\\','/').Split('/',StringSplitOptions.RemoveEmptyEntries);
            var location=new TraktorPath(volume.TrimEnd('\\','/'),parts[..^1],parts[^1]);var key=location.ToCombinedKey();physical[track.Id]=key;
            if(!entries.ContainsKey(key))
            {
                var info=new XElement("INFO",new XAttribute("GENRE",track.GenreRaw??""),new XAttribute("COMMENT",track.Comment??""),new XAttribute("RANKING",Math.Clamp(track.Rating,0,5)*51),new XAttribute("PLAYTIME",track.DurationMs/1000));
                var entry=new XElement("ENTRY",new XAttribute("TITLE",track.DisplayTitle),new XAttribute("ARTIST",track.DisplayArtist),new XElement("LOCATION",new XAttribute("VOLUME",location.Volume),new XAttribute("DIR",location.ToLocationDir()),new XAttribute("FILE",location.FileName)),info);
                if(track.Bpm is {} bpm)entry.Add(new XElement("TEMPO",new XAttribute("BPM",bpm.ToString(CultureInfo.InvariantCulture))));
                entries[key]=entry;
            }
            return key;
        }
        XElement Folder(string name)=>new("NODE",new XAttribute("TYPE","FOLDER"),new XAttribute("NAME",name),new XElement("SUBNODES",new XAttribute("COUNT",0)));
        void Add(XElement folder,XElement node){var children=folder.Element("SUBNODES")!;children.Add(node);children.SetAttributeValue("COUNT",children.Elements().Count());}
        XElement Playlist(string name,string path,IEnumerable<Track> tracks)=>new("NODE",new XAttribute("TYPE","PLAYLIST"),new XAttribute("NAME",name),List(path,tracks));
        XElement List(string path,IEnumerable<Track> tracks)
        {
            var keys=tracks.Select(Key).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
            return new("PLAYLIST",new XAttribute("UUID",Uuid(path)),new XAttribute("TYPE","LIST"),new XAttribute("ENTRIES",keys.Length),keys.Select(k=>new XElement("ENTRY",new XElement("PRIMARYKEY",new XAttribute("TYPE","TRACK"),new XAttribute("KEY",k)))));
        }
        var managed=Folder(FolderName);
        foreach(var (name,rows) in new[]{("Persönliche Collection",personal),("Club Collection",club),("Shared Collection",shared.ToArray())})
        {
            var available=rows.Where(t=>Key(t)!=null).GroupBy(t=>string.IsNullOrEmpty(t.ContentHash)?"path:"+Key(t):"hash:"+t.ContentHash,StringComparer.OrdinalIgnoreCase).Select(g=>
            {var chosen=g.First();foreach(var flag in Flags)if(g.Any(t=>(bool)typeof(Track).GetProperty(flag.Binding)!.GetValue(t)!))typeof(Track).GetProperty(flag.Binding)!.SetValue(chosen,true);return chosen;}).ToArray();
            var folder=Folder(name);Add(managed,folder);Add(folder,Playlist("Alle Tracks",name+"/all",available));
            var tags=Folder("Nach Tags");Add(folder,tags);
            foreach(var flag in Flags){var selected=available.Where(t=>(bool)typeof(Track).GetProperty(flag.Binding)!.GetValue(t)!).ToArray();Add(tags,Playlist(Label(flag),name+"/tags/"+flag.Key,selected));}
            var genres=Folder("Nach Genre");Add(folder,genres);
            var genreFolders=new Dictionary<string,(XElement Node,List<Track> Tracks)>(StringComparer.OrdinalIgnoreCase);
            foreach(var group in available.GroupBy(t=>ClubGenreLayout.Suggest(string.IsNullOrWhiteSpace(t.SubGenre)?t.GenreRaw:t.SubGenre,t.RelativePath).Folder).OrderBy(g=>g.Key,StringComparer.OrdinalIgnoreCase))
            {
                var segments=group.Key.Split('/');var parent=genres;var path="";
                foreach(var segment in segments)
                {
                    path=path.Length==0?segment:path+"/"+segment;
                    if(!genreFolders.TryGetValue(path,out var node)){node=(Folder(segment),new List<Track>());genreFolders.Add(path,node);Add(parent,node.Node);}
                    node.Tracks.AddRange(group);parent=node.Node;
                }
            }
            foreach(var (path,node) in genreFolders)
            {
                Add(node.Node,Playlist("Alle Tracks",name+"/genres/"+path,node.Tracks));
                foreach(var flag in Flags)
                {
                    var selected=node.Tracks.Where(t=>(bool)typeof(Track).GetProperty(flag.Binding)!.GetValue(t)!).ToArray();
                    if(selected.Length>0)Add(node.Node,Playlist(Label(flag),name+"/genres/"+path+"/tags/"+flag.Key,selected));
                }
            }
        }
        return new(new XElement("NML",new XAttribute("VERSION",19),new XElement("HEAD",new XAttribute("PROGRAM","Cratebase")),new XElement("COLLECTION",new XAttribute("ENTRIES",entries.Count),entries.Values),new XElement("PLAYLISTS",new XElement("NODE",new XAttribute("TYPE","FOLDER"),new XAttribute("NAME","$ROOT"),new XElement("SUBNODES",new XAttribute("COUNT",1),managed)))));
    }
    public static void Merge(XDocument target,XDocument generated)
    {
        var collection=target.Root!.Element("COLLECTION")??throw new InvalidDataException("NML ohne Collection");
        string? Key(XElement entry){var l=entry.Element("LOCATION");return l==null?null:TraktorPath.FromLocation((string?)l.Attribute("VOLUME")??"",(string?)l.Attribute("DIR")??"",(string?)l.Attribute("FILE")??"").ToCombinedKey();}
        var known=collection.Elements("ENTRY").Select(Key).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var entry in generated.Root!.Element("COLLECTION")!.Elements("ENTRY"))if(known.Add(Key(entry)!))collection.Add(new XElement(entry));
        collection.SetAttributeValue("ENTRIES",collection.Elements("ENTRY").Count());
        var playlists=target.Root.Element("PLAYLISTS");if(playlists==null){playlists=new("PLAYLISTS");target.Root.Add(playlists);}
        var root=playlists.Element("NODE");if(root==null){root=new("NODE",new XAttribute("TYPE","FOLDER"),new XAttribute("NAME","$ROOT"));playlists.Add(root);}
        var sub=root.Element("SUBNODES");if(sub==null){sub=new("SUBNODES");root.Add(sub);}
        foreach(var node in sub.Elements("NODE").Where(n=>(string?)n.Attribute("NAME")==FolderName).ToArray())node.Remove();
        sub.Add(new XElement(generated.Root.Element("PLAYLISTS")!.Element("NODE")!.Element("SUBNODES")!.Element("NODE")!));sub.SetAttributeValue("COUNT",sub.Elements("NODE").Count());
    }
}
