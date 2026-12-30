using System.Text.Json;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Server;
namespace Cratebase.App.Desktop.Services;
internal static class StorageMoveCommand
{
    public static async Task<int> RunAsync(string destination,string report)
    {
        try
        {
            var data=Environment.GetEnvironmentVariable("CRATEBASE_DATA_DIR")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cratebase");
            var database=Path.Combine(data,"cratebase.db");if(!File.Exists(database))throw new FileNotFoundException("Cratebase-Datenbank fehlt.");
            var factory=new SqliteConnectionFactory(database);var backup=database+".before-storage-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
            using(var original=factory.CreateConnection())using(var copy=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+backup)){copy.Open();original.BackupDatabase(copy);}
            var tracks=new TrackRepository(factory);var roots=new LibraryRootRepository(factory);var lists=new PlaylistRepository(factory);var query=new LibraryQuery(factory);var state=new WorkspaceStateStore(factory);
            var store=new Collaboration(state,tracks,roots,lists,query,Path.Combine(data,"collab-cache"));
            var result=await store.MoveStorageAsync(destination);
            await File.WriteAllTextAsync(report,JsonSerializer.Serialize(new{success=true,backup,result}));return 0;
        }
        catch(Exception ex){await File.WriteAllTextAsync(report,JsonSerializer.Serialize(new{success=false,error=ex.ToString()}));return 1;}
    }
}
