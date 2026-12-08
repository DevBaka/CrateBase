using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Cratebase.Data;
using Cratebase.Data.Repositories;
using Cratebase.Import;

namespace Cratebase.App.Desktop.Services;

public sealed class TraktorTaggedSync:IDisposable
{
    private readonly CancellationTokenSource stop=new();
    public TraktorTaggedSync(string database){_=Task.Run(async()=>{while(!stop.IsCancellationRequested){try{await RefreshAsync(database,stop.Token);}catch(OperationCanceledException){}catch(Exception ex){try{await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(database)!,"traktor-tagged-sync-error.txt"),ex.Message);}catch(IOException){}}try{await Task.Delay(TimeSpan.FromMinutes(1),stop.Token);}catch(OperationCanceledException){}}});}
    public static async Task<int> RefreshAsync(string database,CancellationToken ct=default,Func<bool>? isRunning=null)
    {
        bool Busy()=>isRunning?.Invoke()??Running();
        if(!File.Exists(database))return 0;
        var factory=new SqliteConnectionFactory(database);var store=new WorkspaceStateStore(factory);
        var generator=new TaggedTraktorPlaylists(new LibraryQuery(factory),new LibraryRootRepository(factory),store);
        var generated=await generator.BuildAsync(ct);var data=Path.GetDirectoryName(database)!;
        var folder=Path.Combine(data,"traktor-export");Directory.CreateDirectory(folder);
        await AtomicSave(generated,Path.Combine(folder,"Cratebase-Collection.nml"),ct);
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var source=JsonSerializer.Deserialize<string>(await store.ReadAsync("traktor-nml-source",ct)??"null");if(source!=null)paths.Add(source);
        var sandbox=Path.Combine(data,"traktor-lab","sandbox.json");
        if(File.Exists(sandbox)){using var config=JsonDocument.Parse(await File.ReadAllTextAsync(sandbox,ct));if(config.RootElement.TryGetProperty("profile_directory",out var profile)&&profile.GetString() is {} dir)paths.Add(Path.Combine(dir,"collection.nml"));if(config.RootElement.TryGetProperty("source_collection",out var original)&&original.GetString() is {} originalPath)paths.Add(originalPath);}
        var updated=0;
        foreach(var path in paths.Where(File.Exists))
        {
            if(Busy())break;
            var previous=await File.ReadAllBytesAsync(path,ct);using var input=new MemoryStream(previous);var document=XDocument.Load(input);
            var before=new XDocument(document);TaggedTraktorPlaylists.Merge(document,generated);if(XNode.DeepEquals(before,document))continue;
            var temporary=path+"."+Guid.NewGuid().ToString("N")+".cratebase.tmp";
            try
            {
                document.Save(temporary);ct.ThrowIfCancellationRequested();
                var current=await File.ReadAllBytesAsync(path,ct);
                if(Busy()||!SHA256.HashData(previous).SequenceEqual(SHA256.HashData(current)))continue;
                var backups=Path.Combine(folder,"backups");Directory.CreateDirectory(backups);
                await File.WriteAllBytesAsync(Path.Combine(backups,DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")+".nml"),previous,ct);
                File.Move(temporary,path,true);updated++;
            }
            finally{if(File.Exists(temporary))File.Delete(temporary);}
        }
        await File.WriteAllTextAsync(Path.Combine(folder,"status.json"),JsonSerializer.Serialize(new{UpdatedUtc=DateTime.UtcNow,UpdatedProfiles=updated,WaitingForTraktorExit=Busy(),ImportFile=Path.Combine(folder,"Cratebase-Collection.nml")}),ct);
        return updated;
    }
    private static bool Running(){var processes=Process.GetProcessesByName("Traktor Pro 4");try{return processes.Length>0;}finally{foreach(var p in processes)p.Dispose();}}
    private static async Task AtomicSave(XDocument document,string path,CancellationToken ct){var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";try{await Task.Run(()=>document.Save(temp),ct);ct.ThrowIfCancellationRequested();File.Move(temp,path,true);}finally{if(File.Exists(temp))File.Delete(temp);}}
    public void Dispose(){stop.Cancel();}
}
