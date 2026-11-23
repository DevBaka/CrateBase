using Cratebase.Core.Models;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Scanning;
using Cratebase.Tagging;
internal static class IndexChecks
{
    public static async Task RunAsync()
    {
        var dir=Path.Combine(Path.GetTempPath(),"Cratebase-index-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);var music=Path.Combine(dir,"Music");Directory.CreateDirectory(music);
        var factory=new SqliteConnectionFactory(Path.Combine(dir,"db.sqlite"));DatabaseInitializer.EnsureCreated(factory);var tracks=new TrackRepository(factory);var roots=new LibraryRootRepository(factory);var query=new LibraryQuery(factory);var root=await roots.AddOrGetAsync(music,"Music");
        for(var i=0;i<405;i++)File.WriteAllBytes(Path.Combine(music,i+".mp3"),[0]);var pending=Path.Combine(music,".cratebase-download-test");Directory.CreateDirectory(pending);File.WriteAllBytes(Path.Combine(pending,"unfinished.mp3"),[0]);
        var first=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="0.mp3",Title="Kept title",ClubReady=true,Extended=true,Rating=4});
        await query.SetFlagAsync([first],"club",true);await query.SetFlagAsync([first],"extended",true);await tracks.UpdateMetadataAsync(new Track{Id=first,Rating=4},["rating"]);
        var scanner=new LibraryScanner(tracks,roots,new TagLibTagReader());await scanner.ScanAsync(root,null);var target=new LibraryTarget(LibraryTargetKind.Directory,"Music",Path:music);
        if((await query.TotalsAsync(new(target))).Count!=405)throw new Exception("Batch indexing included an unfinished download or lost a batch.");
        if(await tracks.GetByIdAsync(first) is not {ClubReady:true,Extended:true,Rating:4})throw new Exception("Indexing overwrote user tags.");
        await scanner.ScanAsync(root,null);if((await query.TotalsAsync(new(target))).Count!=405)throw new Exception("Repeated indexing duplicated tracks.");
        Console.WriteLine("PASS: 405-track batched index preserves user flags, excludes staged downloads and is idempotent.");
    }
}
