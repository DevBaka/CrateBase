using System.Text.Json;
using Cratebase.Import;

internal static class DjSetupChecks
{
    public static void Run()
    {
        var root=Path.Combine(Path.GetTempPath(),"Cratebase-dj-setup-"+Guid.NewGuid().ToString("N"));var docs=Path.Combine(root,"Documents");var local=Path.Combine(root,"Local");var roaming=Path.Combine(root,"Roaming");
        var traktor=Path.Combine(docs,"Native Instruments","Traktor 4.5.1","collection.nml");var vdj=Path.Combine(local,"VirtualDJ","database.xml");
        Directory.CreateDirectory(Path.GetDirectoryName(traktor)!);Directory.CreateDirectory(Path.GetDirectoryName(vdj)!);File.WriteAllText(traktor,"<NML/>");File.WriteAllText(vdj,"<VirtualDJ_Database/>");File.SetLastWriteTimeUtc(traktor,new(2026,11,14));File.SetLastWriteTimeUtc(vdj,new(2026,11,15));
        var sources=DjLibraryDiscovery.Discover(docs,local,roaming);Check(sources.Count==2&&sources[0].Kind=="VirtualDJ","Both DJ sources are discovered and newest changed library is identified");
        var before=sources.Single(s=>s.Kind=="VirtualDJ").Stamp;var lists=Path.Combine(Path.GetDirectoryName(vdj)!,"MyLists");Directory.CreateDirectory(lists);var playlist=Path.Combine(lists,"Set.vdjfolder");File.WriteAllText(playlist,"<VirtualFolder/>");
        var after=DjLibraryDiscovery.Inspect("VirtualDJ",vdj)!;Check(after.Stamp!=before,"Playlist changes invalidate VirtualDJ's imported stamp even without a database change");
        File.Delete(playlist);Check(DjLibraryDiscovery.Inspect("VirtualDJ",vdj)!.Stamp==before,"Removing a playlist also changes the catalog fingerprint");
        var preferences=new DjLibraryPreferences{Configured=true,Primary="Traktor",TraktorPath=traktor,VirtualDjPath=vdj};preferences.ImportedStamps["VirtualDJ"]=before;
        var restored=JsonSerializer.Deserialize<DjLibraryPreferences>(JsonSerializer.Serialize(preferences))!;
        Check(restored.Primary=="Traktor"&&sources[0].Kind=="VirtualDJ"&&restored.ImportedStamps["VirtualDJ"]==before,"Primary preference remains independent of the newest other library and survives persistence");
        Check(DjLibraryDiscovery.Inspect("Traktor",Path.Combine(root,"missing.nml"))==null,"Disconnected or missing sources are reported without inventing an empty library");
        Console.WriteLine("DJ setup checks passed. Fixture: "+root);
    }
    private static void Check(bool condition,string message){if(!condition)throw new Exception(message);Console.WriteLine("PASS: "+message);}
}
