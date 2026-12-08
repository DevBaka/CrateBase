using System.Text.Json;
using System.Xml.Linq;
using Cratebase.Core.Models;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Import;
internal static class TaggedTraktorChecks
{
    public static async Task RunAsync()
    {
        var dir=Path.Combine(Path.GetTempPath(),"Cratebase-traktor-tags-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        var factory=new SqliteConnectionFactory(Path.Combine(dir,"test.db"));DatabaseInitializer.EnsureCreated(factory);
        var roots=new LibraryRootRepository(factory);var tracks=new TrackRepository(factory);var query=new LibraryQuery(factory);var state=new WorkspaceStateStore(factory);var root=await roots.AddOrGetAsync(dir,"Music");
        async Task<long> Track(string file,string genre){await File.WriteAllTextAsync(Path.Combine(dir,file),"audio fixture");return await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath=file,Title=file,GenreRaw=genre});}
        var mine=await Track("mine.flac","Hard Techno");var friend=await Track("friend.flac","Hardstyle");var plain=await Track("plain.flac","House");
        var house=await Track("deep-house.flac","Deep House");await query.SetFlagAsync([house],"chill",true);await query.RecordPersonalFlagAsync([house],"chill",true);
        await query.SetFlagAsync([mine],"club",true);await query.SetFlagAsync([mine],"dark",true);await query.RecordPersonalFlagAsync([mine],"dark",true);await query.SetFlagAsync([friend],"banger",true);
        var generator=new TaggedTraktorPlaylists(query,roots,state);var doc=await generator.BuildAsync();
        var managed=doc.Descendants("NODE").Single(n=>(string?)n.Attribute("NAME")==TaggedTraktorPlaylists.FolderName);
        XElement Collection(string name)=>managed.Element("SUBNODES")!.Elements("NODE").Single(n=>(string?)n.Attribute("NAME")==name);
        int All(string name)=>int.Parse(Collection(name).Element("SUBNODES")!.Elements("NODE").Single(n=>(string?)n.Attribute("NAME")=="Alle Tracks").Element("PLAYLIST")!.Attribute("ENTRIES")!.Value);
        Check(All("Persönliche Collection")==2&&All("Club Collection")==1&&All("Shared Collection")==3,"Personal authorship, Club-only membership and all tagged shared tracks are separated");
        XElement Child(XElement parent,string name)=>parent.Element("SUBNODES")!.Elements("NODE").Single(n=>(string?)n.Attribute("NAME")==name);
        var personalGenres=Child(Collection("Persönliche Collection"),"Nach Genre");var techno=Child(personalGenres,"Techno");var hard=Child(techno,"Hard Techno");var houseFolder=Child(personalGenres,"House");var deep=Child(houseFolder,"Deep House");
        Check(new[]{techno,hard,houseFolder,deep}.All(n=>(string?)n.Attribute("TYPE")=="FOLDER"),"Genres and subgenres are folders, including former leaf playlists");
        Check(new[]{techno,hard}.All(n=>Child(n,"Dark").Descendants("PRIMARYKEY").Single().Attribute("KEY")!.Value.Contains("mine.flac")),"Tag playlists exist directly below both the parent genre and its subgenre");
        Check(new[]{houseFolder,deep}.All(n=>Child(n,"Chill").Descendants("PRIMARYKEY").Single().Attribute("KEY")!.Value.Contains("deep-house.flac"))&&!deep.Elements("SUBNODES").Elements("NODE").Any(n=>(string?)n.Attribute("NAME")=="Dark"),"Subgenre tag playlists contain only matching tagged songs from that genre");
        Check(Child(Child(Collection("Persönliche Collection"),"Nach Tags"),"Chill").Descendants("PRIMARYKEY").Any(),"The additional global tag playlists remain available");
        Check(Collection("Club Collection").Descendants("NODE").Any(n=>(string?)n.Attribute("NAME")=="Hard Techno")&&Collection("Shared Collection").Descendants("NODE").Any(n=>(string?)n.Attribute("NAME")=="Hardstyle"),"Genre aliases generate Techno/Hard Techno and Hardstyle hierarchies");
        Check(!doc.Descendants("PRIMARYKEY").Any(n=>n.Attribute("KEY")!.Value.Contains("plain.flac")),"Untagged music is not exported into growing collections");
        var original=new XDocument(doc);var entry=original.Root!.Element("COLLECTION")!.Elements("ENTRY").First();entry.Add(new XElement("CUE_V2",new XAttribute("NAME","Keep my cue")));
        var user=new XElement("NODE",new XAttribute("TYPE","PLAYLIST"),new XAttribute("NAME","User playlist"),new XElement("PLAYLIST",new XAttribute("UUID","keep-me")));original.Descendants("NODE").First().Element("SUBNODES")!.Add(user);
        TaggedTraktorPlaylists.Merge(original,doc);var once=original.ToString();TaggedTraktorPlaylists.Merge(original,await generator.BuildAsync());
        Check(once==original.ToString()&&original.Descendants("CUE_V2").Count()==1&&original.Descendants("PLAYLIST").Any(n=>(string?)n.Attribute("UUID")=="keep-me"),"Repeated refresh preserves existing cues and unrelated playlists without duplicates");
        await query.SetFlagAsync([friend],"banger",false);var revised=await generator.BuildAsync();TaggedTraktorPlaylists.Merge(original,revised);
        Check(!original.Descendants("NODE").Where(n=>(string?)n.Attribute("NAME")=="Shared Collection").Descendants("PRIMARYKEY").Any(k=>k.Attribute("KEY")!.Value.Contains("friend.flac")),"Cleared tags remove generated membership without deleting collection entries");
        var target=Path.Combine(dir,"collection.nml");original.Save(target);await state.WriteAsync("traktor-nml-source",JsonSerializer.Serialize(target));
        var bytes=await File.ReadAllBytesAsync(target);await query.SetFlagAsync([friend],"banger",true);
        var busyResult=await Cratebase.App.Desktop.Services.TraktorTaggedSync.RefreshAsync(Path.Combine(dir,"test.db"),isRunning:()=>true);var afterBusy=await File.ReadAllBytesAsync(target);
        Check(busyResult==0&&bytes.SequenceEqual(afterBusy),"A running Traktor leaves its complete NML untouched while the import sidecar is prepared");
        Check(await Cratebase.App.Desktop.Services.TraktorTaggedSync.RefreshAsync(Path.Combine(dir,"test.db"),isRunning:()=>false)==1&&Directory.GetFiles(Path.Combine(dir,"traktor-export","backups"),"*.nml").Any(p=>bytes.SequenceEqual(File.ReadAllBytes(p))),"Closed-profile refresh backs up the exact previous NML before replacement");
        Check(await Cratebase.App.Desktop.Services.TraktorTaggedSync.RefreshAsync(Path.Combine(dir,"test.db"),isRunning:()=>false)==0,"An unchanged next refresh performs no NML rewrite");
        Console.WriteLine("Fixture: "+dir);
    }
    private static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);}
}
