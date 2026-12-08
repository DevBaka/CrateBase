using Cratebase.Core.Models;
using Cratebase.Data;
using Cratebase.Data.Repositories;

internal static class DjCandidateChecks
{
    public static async Task RunAsync()
    {
        var folder=Path.Combine(Path.GetTempPath(),"Cratebase-dj-query-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        var factory=new SqliteConnectionFactory(Path.Combine(folder,"db.sqlite"));DatabaseInitializer.EnsureCreated(factory);
        var roots=new LibraryRootRepository(factory);var tracks=new TrackRepository(factory);var lists=new PlaylistRepository(factory);var query=new LibraryQuery(factory);
        var root=await roots.AddOrGetAsync(folder,"Music");
        var rows=Enumerable.Range(0,6000).Select(i=>new Track{LibraryRootId=root.Id,RelativePath=(i<5000?"Techno/Nested/":"Pop/")+i+".mp3",Title="Track "+i,Bpm=120+i%60,GenreRaw=i<5000?"Techno":"Pop",DurationMs=300000}).ToArray();
        var ids=await tracks.UpsertBatchAsync(rows);
        var source=new LibraryTarget(LibraryTargetKind.Directory,"Techno",Path:Path.Combine(folder,"Techno"));
        var excluded=ids.Take(3000).ToArray();var filters=new[]{new MetadataFilter("bpm",MetadataOperator.LessThan,"145")};
        var candidates=await query.DjCandidatesAsync(new(source,Filters:filters),140,excluded,2048);
        var expected=rows.Select((t,i)=>(Track:t,Id:ids[i])).Where(p=>p.Track.RelativePath.StartsWith("Techno/")&&p.Track.Bpm<145&&!excluded.Contains(p.Id)).OrderBy(p=>Math.Abs(p.Track.Bpm!.Value-140)).ThenBy(p=>p.Id).Take(2048).Select(p=>p.Id);
        Check(candidates.Select(t=>t.Id).SequenceEqual(expected),"DJ query retains nested-folder scope and BPM filters, excludes thousands of IDs, and orders nearest tempos deterministically");
        var list=await lists.CreateAsync("Chosen",PlaylistNodeType.Playlist,null);await lists.AddTracksAsync(list.Id,ids.Where((_,i)=>i%37==0).ToArray());
        var playlist=new LibraryTarget(LibraryTargetKind.Playlist,"Chosen",list.Id);
        var inside=await query.DjCandidatesAsync(new(playlist),140,[],100);
        var membership=ids.Where((_,i)=>i%37==0).ToHashSet();
        Check(inside.All(t=>membership.Contains(t.Id))&&inside.Count==100,"DJ candidates cannot escape a selected playlist");
        using var cancel=new CancellationTokenSource();cancel.Cancel();
        try{await query.DjCandidatesAsync(new(source),140,[],ct:cancel.Token);throw new Exception("Cancelled query executed");}catch(OperationCanceledException){}
        Check(true,"DJ source query honors cancellation");
    }
    private static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);}
}
