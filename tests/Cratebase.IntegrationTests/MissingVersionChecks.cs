using Cratebase.App.Desktop.Services;
using Cratebase.Core.Models;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using System.Security.Cryptography;

internal static class MissingVersionChecks
{
    public static async Task AuditAsync(long id,string path)
    {
        var factory=new SqliteConnectionFactory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase","cratebase.db"));
        var tracks=new TrackRepository(factory);var found=await new MissingTrackVersionResolver(new LibraryQuery(factory),new LibraryRootRepository(factory))
            .FindAsync(await tracks.GetByIdAsync(id)??throw new Exception("Unknown track"),new(new(LibraryTargetKind.Directory,"Gewählte Quelle",Path:path)),allowRelocated:true);
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new{selected=id,recovered=found.Track?.Id,title=found.Track?.DisplayTitle,found.Message}));
    }
    public static async Task RunAsync()
    {
        var dir=Path.Combine(Path.GetTempPath(),"Cratebase-missing-version-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        var factory=new SqliteConnectionFactory(Path.Combine(dir,"test.db"));DatabaseInitializer.EnsureCreated(factory);
        var tracks=new TrackRepository(factory);var roots=new LibraryRootRepository(factory);var query=new LibraryQuery(factory);var root=await roots.AddOrGetAsync(dir,"Music");
        async Task<Track> Add(string relative,string title="Machines (Original Mix)",string artist="GMS Avalon",double bpm=145,bool exists=false)
        {
            if(exists){var path=Path.Combine(dir,relative);Directory.CreateDirectory(Path.GetDirectoryName(path)!);await File.WriteAllTextAsync(path,relative);}
            var track=new Track{LibraryRootId=root.Id,RelativePath=relative,Title=title,Artist=artist,DurationMs=419000,Bpm=bpm,Format="flac"};track.Id=await tracks.UpsertAsync(track);return track;
        }
        var missing=await Add("Beatport/old/Machines.flac");await query.SetFlagAsync([missing.Id],"club",true);
        var copy=await Add("Beatport/Full/OnPsytrance/Machines.flac",exists:true);
        await Add("Outside/Machines.flac",exists:true);await Add("Beatport/WrongArtist.flac",artist:"Other Artist",exists:true);await Add("Beatport/WrongRemix.flac",title:"Machines (Other Remix)",exists:true);
        var resolver=new MissingTrackVersionResolver(query,roots);var source=new TrackQuery(new(LibraryTargetKind.Directory,"Beatport",Path:Path.Combine(dir,"Beatport")));
        var result=await resolver.FindAsync(missing,source);Check(result.Track?.Id==copy.Id,"A uniquely reachable matching version is found inside the selected music folder");
        var original=await tracks.GetByIdAsync(missing.Id);Check(original!.ClubReady&&original.RelativePath==missing.RelativePath&&!File.Exists(Path.Combine(dir,missing.RelativePath)),"Recovery preserves the original catalog path, tags and music files");
        var duplicate=await Add("Beatport/another/Machines.flac",exists:true);
        Check((await resolver.FindAsync(missing,source)).Track==null,"Multiple matching reachable versions are not silently guessed");
        duplicate.Bpm=130;await tracks.UpdateAsync(duplicate);
        var filtered=source with{Filters=[new("bpm",MetadataOperator.GreaterOrEqual,"140")]};
        Check((await resolver.FindAsync(missing,filtered)).Track?.Id==copy.Id,"Recovery obeys the selected source's metadata filters");
        var bytes=await File.ReadAllBytesAsync(Path.Combine(dir,copy.RelativePath));await tracks.SetContentHashAsync([missing.Id],Convert.ToHexString(SHA256.HashData(bytes)));missing=(await tracks.GetByIdAsync(missing.Id))!;
        Check((await resolver.FindAsync(missing,new(new(LibraryTargetKind.Collection,"All")))).Track?.Id==copy.Id,"A stored source hash is checked against the actual candidate file bytes before recovery");
        var unknown=await Add("Beatport/old/unknown.flac",artist:"Unknown");await Add("Beatport/unknown-copy.flac",artist:"Unknown",exists:true);
        Check((await resolver.FindAsync(unknown,source)).Track==null,"Unknown artists cannot turn a matching filename/title into an automatic replacement");
        async Task<Track> FlacCopy(string path,byte fingerprint)
        {
            var t=await Add(path,title:"Relocated Rave",artist:"Fixture",exists:true);var bytes=new byte[42];"fLaC"u8.CopyTo(bytes);bytes[4]=128;bytes[7]=34;
            bytes[18]=10;for(var i=26;i<42;i++)bytes[i]=fingerprint;await File.WriteAllBytesAsync(Path.Combine(dir,path),bytes);return t;
        }
        var stale=await Add("Beatport/old/Rave.flac",title:"Relocated Rave",artist:"Fixture");
        var flac1=await FlacCopy("Outside/Rave1.flac",42);var flac2=await FlacCopy("Outside/Rave2.flac",42);
        Check((await resolver.FindAsync(stale,source)).Track==null,"Ordinary scoped resolution does not expand a folder grant");
        Check((await resolver.FindAsync(stale,source,allowRelocated:true)).Track?.Id==flac1.Id,"Owner recovery identifies audio-equivalent FLAC copies outside a stale physical folder");
        var changed=await File.ReadAllBytesAsync(Path.Combine(dir,flac2.RelativePath));changed[26]=99;await File.WriteAllBytesAsync(Path.Combine(dir,flac2.RelativePath),changed);
        Check((await resolver.FindAsync(stale,source,allowRelocated:true)).Track==null,"Different FLAC audio fingerprints remain ambiguous and are never guessed");
    }
    private static void Check(bool condition,string text){if(!condition)throw new Exception(text);Console.WriteLine("PASS: "+text);}
}
