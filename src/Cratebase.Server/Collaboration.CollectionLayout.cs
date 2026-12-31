namespace Cratebase.Server;
public sealed partial class Collaboration
{
    private bool LayoutMayRun=>DesktopRoomRoot==null&&!DesktopAudioActive&&!rooms.Values.Any(r=>r.Playing);
    private static bool LegacyStorage(string path)
    {
        var music=Path.GetDirectoryName(DefaultCollectionDirectory(""))!;
        return new[]{"CollabCollections","Cratebase Collection","HetzersCollab","ClubCollection","Club Collection"}.Any(name=>LibraryServer.PcContains(Path.Combine(music,name),path));
    }
    private async Task CanonicalStorageAsync(CancellationToken ct)
    {
        var saved=await ReadAsync(ct);var changes=saved.Collections.Where(c=>c.Shared&&c.Directory!=null&&LegacyStorage(c.Directory)).ToArray();
        if(changes.Length==0&&(saved.CollectionStorageDirectory==null||!LegacyStorage(saved.CollectionStorageDirectory)))return;
        var destination=saved.CollectionStorageDirectory is {} selected&&!LegacyStorage(selected)?selected:DefaultCollectionDirectory("");Directory.CreateDirectory(destination);
        await ChangeAsync(s=>{s.CollectionLayoutVersion=0;if(s.CollectionStorageDirectory is {} previous&&LegacyStorage(previous))s.ManagedStorageDirectories=s.ManagedStorageDirectories.Append(previous).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();s.CollectionStorageDirectory=destination;foreach(var old in changes){s.ManagedStorageDirectories=s.ManagedStorageDirectories.Append(old.Directory!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();var index=s.Collections.FindIndex(c=>c.Id==old.Id);s.Collections[index]=old with{Directory=destination};}},ct);
    }
    internal async Task<bool> OrganizeIdleStorageAsync(CancellationToken ct)
    {
        if(!LayoutMayRun)return false;var saved=await ReadAsync(ct);if(saved.CollectionLayoutVersion>=1)return true;
        using var migration=CancellationTokenSource.CreateLinkedTokenSource(ct);
        var monitor=Task.Run(async()=>{try{while(!migration.IsCancellationRequested){await Task.Delay(250,migration.Token);if(!LayoutMayRun){migration.Cancel();break;}}}catch(OperationCanceledException){}},ct);
        try{await MoveStorageAsync(saved.CollectionStorageDirectory??DefaultCollectionDirectory(""),ct:migration.Token,keepEmptyDirectories:true);return true;}
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){return false;}
        finally{migration.Cancel();await monitor;}
    }
}
