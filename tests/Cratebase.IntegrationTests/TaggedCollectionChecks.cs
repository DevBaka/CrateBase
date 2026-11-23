using Cratebase.Core.Models;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Server;
internal static class TaggedCollectionChecks
{
    public static async Task RunAsync()
    {
        var folder=Path.Combine(Path.GetTempPath(),"Cratebase-tagged-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        var factory=new SqliteConnectionFactory(Path.Combine(folder,"library.db"));DatabaseInitializer.EnsureCreated(factory);
        var tracks=new TrackRepository(factory);var roots=new LibraryRootRepository(factory);var lists=new PlaylistRepository(factory);var query=new LibraryQuery(factory);var state=new WorkspaceStateStore(factory);
        var collab=new Collaboration(state,tracks,roots,lists,query,Path.Combine(folder,"cache"));
        var old=await collab.CreateAsync("Hetzers");var destination=Path.Combine(folder,"existing-shared-folder");await collab.EnableSharedAsync(old.RootId,destination);
        await collab.InviteAsync(old.RootId,"Existing friend",new(true,true,true,true),DateTime.UtcNow.AddHours(1),true);
        var renamed=await collab.EnsureTaggedCollectionAsync();
        if(renamed?.Id!=old.Id||renamed.RootId!=old.RootId||renamed.Directory!=destination||renamed.Name!="Shared Collection"||(await collab.ReadAsync()).Grants.Single().RootId!=old.RootId)throw new Exception("Rename changed identities, access or paths");
        var root=await roots.AddOrGetAsync(folder,"Personal music");var ids=new List<long>();
        for(var i=0;i<3;i++){var path=Path.Combine(folder,$"track-{i}.wav");await File.WriteAllBytesAsync(path,[(byte)i]);ids.Add(await tracks.UpsertAsync(new(){LibraryRootId=root.Id,RelativePath=Path.GetFileName(path),Title="Personal "+i,FileSizeBytes=1,FileModifiedAtUtc=File.GetLastWriteTimeUtc(path),DurationMs=60000}));}
        await query.SetFlagAsync([ids[0]],"club",true);await query.SetFlagAsync([ids[1]],"melodic",true);
        await collab.ReconcileTaggedCollectionAsync();
        var members=await query.QueryAsync(new(new(LibraryTargetKind.PlaylistFolder,"Shared",old.RootId)));
        if(members.Count!=2||members.Any(t=>t.Id==ids[0]||t.Id==ids[1]||t.Id==ids[2]))throw new Exception("Tagged copy routing or unmarked privacy failed");
        var club=await query.QueryAsync(new(new(LibraryTargetKind.ClubCollection,"Club")));
        if(club.Count!=1||club[0].Id!=ids[0]||!club[0].ClubReady)throw new Exception("Club flags or verified-copy deduplication failed");
        await collab.EnsureTaggedMembershipAsync(ids[0]);
        if(Directory.GetFiles(destination,"*.wav",SearchOption.AllDirectories).Length!=2)throw new Exception("Repeated enrollment created copies");
        await tracks.SetFileAvailabilityAsync(ids[0],false);
        club=await query.QueryAsync(new(new(LibraryTargetKind.ClubCollection,"Club")));
        if(club.Count!=1||club[0].Id==ids[0])throw new Exception("Reachable shared copy was hidden behind missing original");
        await tracks.SetFileAvailabilityAsync(ids[0],true);
        await query.SetFlagAsync([ids[0]],"club",false);await collab.EnsureTaggedMembershipAsync(ids[0],"club",false);
        if((await query.TotalsAsync(new(new(LibraryTargetKind.ClubCollection,"Club")))).Count!=0||!File.Exists(Path.Combine(folder,"track-0.wav")))throw new Exception("Clearing Club did not update both identities or removed an original");
        foreach(var field in new[]{"dark","uplifting","oldschool"})await query.SetFlagAsync([ids[2]],field,true);
        await collab.EnsureTaggedMembershipAsync(ids[2]);
        var moods=await tracks.GetByIdAsync(ids[2]);if(moods is not{Dark:true,Uplifting:true,Oldschool:true})throw new Exception("Mood flags did not persist");
        var moodCopies=await query.QueryAsync(new(new(LibraryTargetKind.PlaylistFolder,"Shared",old.RootId),Filters:[new("dark",MetadataOperator.Equals,"true"),new("uplifting",MetadataOperator.Equals,"true"),new("oldschool",MetadataOperator.Equals,"true")]));
        if(moodCopies.Count!=1)throw new Exception("New moods did not route to shared copies and database filters");
        Console.WriteLine("PASS: Shared Collection rename preserves IDs/invitations/folder; any tag routes a copy, unmarked files stay private, and Club remains a deduplicated Club-only subset.");
    }
}
