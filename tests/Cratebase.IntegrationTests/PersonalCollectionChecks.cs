using Cratebase.Core.Models;
using Cratebase.Data;
using Cratebase.Data.Repositories;
internal static class PersonalCollectionChecks
{
    public static async Task RunAsync()
    {
        var directory=Path.Combine(Path.GetTempPath(),"Cratebase-personal-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        var factory=new SqliteConnectionFactory(Path.Combine(directory,"library.db"));DatabaseInitializer.EnsureCreated(factory);
        var roots=new LibraryRootRepository(factory);var tracks=new TrackRepository(factory);var query=new LibraryQuery(factory);
        var root=await roots.AddOrGetAsync(directory,"Music");var own=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="mine.wav",Title="Mine"});var foreign=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="friend.wav",Title="Friend"});
        await query.SetFlagAsync([foreign],"banger",true);await query.SetFlagAsync([own],"dark",true);await query.RecordPersonalFlagAsync([own],"dark",true);
        var request=new TrackQuery(new(LibraryTargetKind.PersonalCollection,"Persönlich"));var result=await query.QueryAsync(request);
        Check(result.Count==1&&result[0].Id==own&&result[0].Dark,"Personal collection contains own tag actions and excludes other authors' effective tags");
        Check((await query.QueryAsync(request with{Filters=[new("club",MetadataOperator.Equals,"false")]})).Count==1,"An unset personal flag is false even before a content hash exists");
        await query.SetFlagAsync([own],"dark",false);result=await query.QueryAsync(request with{Filters=[new("dark",MetadataOperator.Equals,"true")]});
        Check(result.Count==1&&result[0].Dark,"Personal collection projects own tags even if a shared/library tag changes later");
        var copy=await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath="copy.wav",Title="Copy"});await tracks.SetContentHashAsync([own,copy],new string('A',64));await tracks.SetFileAvailabilityAsync(own,false);
        result=await query.QueryAsync(request);Check(result.Count==1&&result[0].Id==copy&&result[0].Dark,"Verified shared copies retain personal membership and prefer reachable audio without duplicate rows");
        await query.RecordPersonalFlagAsync([copy],"dark",false);Check((await query.TotalsAsync(request)).Count==0,"Clearing a tag on the displayed verified copy clears the same personal recording without changing another user's marks");
        Check((await tracks.GetByIdAsync(foreign))!.Banger,"Personal collection operations preserve foreign tag state");
        DatabaseInitializer.EnsureCreated(factory);Check((await query.TotalsAsync(request)).Count==0,"Personal migration is idempotent and does not reattribute foreign tags on restart");
    }
    private static void Check(bool result,string message){if(!result)throw new Exception(message);Console.WriteLine("PASS: "+message);}
}
