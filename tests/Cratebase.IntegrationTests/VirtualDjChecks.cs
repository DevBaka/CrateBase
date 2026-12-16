using System.Text.Json;
using System.Xml.Linq;
using Cratebase.Core.Models;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Import;

internal static class VirtualDjChecks
{
    public static async Task RunAsync()
    {
        var dir=Path.Combine(Path.GetTempPath(),"Cratebase-vdj-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        var home=Path.Combine(dir,"VirtualDJ");Directory.CreateDirectory(home);var music=Path.Combine(dir,"Music");Directory.CreateDirectory(music);
        var a=Path.Combine(music,"A & B.flac");var b=Path.Combine(music,"Missing.mp3");var c=Path.Combine(music,"Only in playlist.wav");await File.WriteAllBytesAsync(a,[1,2,3]);
        var database=Path.Combine(home,"database.xml");
        new XDocument(new XElement("VirtualDJ_Database",new XAttribute("Version","8.1"),Song(a,"Alpha",.5),Song(b,"Beta",.4))).Save(database);
        var folder=Path.Combine(home,"MyLists","Techno");Directory.CreateDirectory(folder);
        var listPath=Path.Combine(folder,"Order.vdjfolder");List(b,a).Save(listPath);
        await File.WriteAllTextAsync(Path.Combine(folder,"Broken.vdjfolder"),"<VirtualFolder><song");
        var history=Path.Combine(home,"History");Directory.CreateDirectory(history);await File.WriteAllLinesAsync(Path.Combine(history,"Session.m3u"),["#EXTM3U",a,c]);
        var parsed=VirtualDjReader.ReadDatabase(database).ToArray();
        Check(parsed.Length==2&&parsed[0].Metadata.Bpm==120&&parsed[1].Metadata.Bpm==150,"Every database Song is read and seconds-per-beat converts correctly to BPM");
        Check(parsed[0].Cues.Single(x=>x.Type=="hot_cue").PositionMs==1250&&parsed[0].Cues.Single(x=>x.Type=="grid_marker").PositionMs==250,"Cue and grid times use seconds, cue numbering maps to zero-based slots");
        var factory=new SqliteConnectionFactory(Path.Combine(dir,"library.db"));DatabaseInitializer.EnsureCreated(factory);
        var tracks=new TrackRepository(factory);var roots=new LibraryRootRepository(factory);var playlists=new PlaylistRepository(factory);var cues=new CuePointRepository(factory);var state=new WorkspaceStateStore(factory);var query=new LibraryQuery(factory);
        var root=await roots.AddOrGetAsync(music,"Music");var known=new Track{LibraryRootId=root.Id,RelativePath=Path.GetFileName(a),Title="My title",ClubReady=true,Trash=true,Rating=5};known.Id=await tracks.UpsertAsync(known);await tracks.UpdateMetadataAsync(known,["rating"]);await query.SetFlagAsync([known.Id],"club",true);await query.SetFlagAsync([known.Id],"trash",true);
        await cues.ReplaceForTrackAsync(known.Id,"imported:traktor",[new(){TrackId=known.Id,PositionMs=777,Source="imported:traktor"}]);
        var adapter=new VirtualDjLibrary(tracks,roots,playlists,cues,state);var result=await adapter.ImportAsync(database);
        Check(result.Warnings.Any(w=>w.Contains("Broken.vdjfolder"))&&result.Lists==2,"A malformed VirtualDJ list is reported while the database and other lists still import");
        Check(result.Tracks==3&&result.Missing==2,"Import works without a file scan and retains missing and playlist-only songs");
        var existing=(await tracks.GetByIdAsync(known.Id))!;
        Check(existing.Title=="My title"&&existing.ClubReady&&existing.Trash&&existing.Rating==5&&existing.Bpm==120,"Import fills metadata gaps without overwriting local title, ratings or flags");
        Check((await cues.GetForTrackAsync(known.Id)).Count==3,"VirtualDJ cues coexist with Traktor cues");
        var nodes=await playlists.GetAllNodesAsync();var order=nodes.Single(n=>n.Name=="Order");var ordered=await query.QueryAsync(new(new(LibraryTargetKind.Playlist,"",order.Id)));
        Check(ordered.Select(t=>t.DisplayTitle).SequenceEqual(new[]{"Beta","My title"}),"VirtualDJ hierarchy and explicit list order survive import");
        var count=nodes.Count;result=await adapter.ImportAsync(database);
        Check((await playlists.GetAllNodesAsync()).Count==count&&(await tracks.CountAsync(null,null,true))==3&&(await cues.GetForTrackAsync(known.Id)).Count==3,"Repeated import creates neither duplicate tracks, playlists nor cues");
        List(a,b).Save(listPath);await adapter.ImportAsync(database);ordered=await query.QueryAsync(new(new(LibraryTargetKind.Playlist,"",order.Id)));
        Check(ordered[0].Id==known.Id,"Unmodified imported playlist follows changes in VirtualDJ order");
        await playlists.RemoveTrackAsync(order.Id,ordered[1].Id);List(b,a).Save(listPath);result=await adapter.ImportAsync(database);
        Check(result.Warnings.Any(w=>w.Contains("lokal geändert"))&&(await query.TotalsAsync(new(new(LibraryTargetKind.Playlist,"",order.Id)))).Count==1,"Conflicting local playlist edits are preserved and reported");
        var changes=XDocument.Load(database);changes.Root!.Elements("Song").First().Element("Scan")!.SetAttributeValue("Bpm","0.48");changes.Save(database);
        await adapter.ImportAsync(database);Check((await tracks.GetByIdAsync(known.Id))!.Bpm==125,"Unmodified imported metadata follows later changes from VirtualDJ");
        var edited=(await tracks.GetByIdAsync(known.Id))!;edited.Bpm=135;await tracks.UpdateMetadataAsync(edited,["bpm"]);
        changes.Root.Elements("Song").First().Element("Scan")!.SetAttributeValue("Bpm","0.4");changes.Save(database);result=await adapter.ImportAsync(database);
        Check((await tracks.GetByIdAsync(known.Id))!.Bpm==135&&result.Warnings.Any(w=>w.Contains("Metadaten")),"Conflicting local metadata survives subsequent external changes with a warning");
        var output=Path.Combine(dir,"Export.vdjfolder");var hash=System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(database));
        await VirtualDjListWriter.WriteAsync(output,parsed.Select((s,i)=>new Track{Id=i+1,LibraryRootId=root.Id,RelativePath=Path.GetRelativePath(music,s.Path),Title=s.Metadata.Title,Artist=s.Metadata.Artist,Bpm=s.Metadata.Bpm,DurationMs=123000}).ToArray(),await roots.GetAllAsync());
        var exported=XDocument.Load(output);Check(exported.Root!.Elements("song").Count()==2&&(string?)exported.Root.Element("song")!.Attribute("path")==a,"Export writes native ordered VirtualDJ list XML with escaped paths");
        var after=await File.ReadAllBytesAsync(database);Check(hash.SequenceEqual(System.Security.Cryptography.SHA256.HashData(after)),"Source VirtualDJ database is never modified");
        Check(JsonSerializer.Deserialize<string>((await state.ReadAsync(VirtualDjLibrary.LastSourceKey))!)==database,"Last database selection is persisted");
        using var canceled=new CancellationTokenSource();canceled.Cancel();try{await VirtualDjListWriter.WriteAsync(output,[known],await roots.GetAllAsync(),canceled.Token);throw new Exception("Cancellation ignored");}catch(OperationCanceledException){}
        Check(XDocument.Load(output).Root!.Elements("song").Count()==2&&!Directory.GetFiles(dir,"*.partial").Any(),"Canceled export preserves the completed list and cleans partial output");
        Console.WriteLine("VirtualDJ checks passed. Fixture: "+dir);
        XElement Song(string path,string title,double beat)=>new("Song",new XAttribute("FilePath",path),new XAttribute("FileSize",42),new XElement("Tags",new XAttribute("Title",title),new XAttribute("Author","Artist"),new XAttribute("Stars",3)),new XElement("Scan",new XAttribute("Bpm",beat),new XAttribute("Key","Am")),new XElement("Infos",new XAttribute("SongLength","123.5"),new XAttribute("Bitrate",320)),new XElement("Poi",new XAttribute("Type","cue"),new XAttribute("Num",1),new XAttribute("Pos","1.25")),new XElement("Poi",new XAttribute("Type","beatgrid"),new XAttribute("Pos","0.25")));
        XDocument List(params string[] paths)=>new(new XElement("VirtualFolder",new XAttribute("ordered","yes"),paths.Select((p,i)=>new XElement("song",new XAttribute("path",p),new XAttribute("idx",i)))));
    }
    private static void Check(bool condition,string message){if(!condition)throw new Exception(message);Console.WriteLine("PASS: "+message);}
}
