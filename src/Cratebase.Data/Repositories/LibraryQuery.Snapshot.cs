using System.Data.Common;
using System.Runtime.CompilerServices;
using Cratebase.Core.Models;
using Dapper;
namespace Cratebase.Data.Repositories;

public sealed partial class LibraryQuery
{
    /// <summary>A WAL read transaction provides one consistent snapshot while the owner keeps editing.</summary>
    public async IAsyncEnumerable<SharedLibraryBatch> ReadSharedSnapshotAsync(LibraryTarget source,[EnumeratorCancellation] CancellationToken ct=default)
    {
        if(source.Kind is not(LibraryTargetKind.Collection or LibraryTargetKind.ClubCollection or LibraryTargetKind.Playlist or LibraryTargetKind.PlaylistFolder or LibraryTargetKind.Directory or LibraryTargetKind.TraktorCollection))throw new ArgumentException("Ungültige Snapshot-Quelle.");
        using var c=factory.CreateConnection();using var tx=c.BeginTransaction(deferred:true);
        var revision=await c.ExecuteScalarAsync<long>(new CommandDefinition("SELECT version FROM library_revision WHERE id=1",transaction:tx,cancellationToken:ct));
        const string nodeCte="WITH RECURSIVE scope(id) AS(SELECT @root UNION SELECT p.id FROM playlist_node p JOIN scope s ON p.parent_id=s.id) ";
        var all=source.Kind is LibraryTargetKind.Collection or LibraryTargetKind.Directory or LibraryTargetKind.TraktorCollection or LibraryTargetKind.PersonalCollection;
        var rows=await c.QueryAsync<SnapshotNode>(new CommandDefinition((all?"":nodeCte)+"SELECT id,parent_id AS Parent,name,node_type='folder' AS Folder FROM playlist_node"+(all?"":" WHERE id IN scope"),new{root=source.PlaylistId},tx,cancellationToken:ct));
        var nodes=rows.Select(n=>new PlaylistNode{Id=n.Id,ParentId=n.Parent,Name=n.Name,NodeType=n.Folder?PlaylistNodeType.Folder:PlaylistNodeType.Playlist}).ToArray();
        if(!all&&!nodes.Any(n=>n.Id==source.PlaylistId))throw new KeyNotFoundException("Freigabequelle fehlt.");
        yield return new(revision,Nodes:nodes);
        var (filter,args)=Filter(new(source));
        var columns=source.Kind==LibraryTargetKind.PersonalCollection?PersonalProjection(TrackRepository.SelectColumns):TrackRepository.SelectColumns;
        await using(var reader=(DbDataReader)await c.ExecuteReaderAsync(new CommandDefinition($"SELECT {columns} {filter} ORDER BY t.id",args,tx,cancellationToken:ct)))
        {
            var parser=reader.GetRowParser<Track>();var batch=new List<Track>(64);
            while(await reader.ReadAsync(ct)){batch.Add(parser(reader));if(batch.Count==64){yield return new(revision,Tracks:batch.ToArray());batch.Clear();}}
            if(batch.Count>0)yield return new(revision,Tracks:batch.ToArray());
        }
        if(source.Kind is LibraryTargetKind.Directory or LibraryTargetKind.PersonalCollection){tx.Commit();yield break;}
        args.Add("root",source.PlaylistId);
        var membersSql=(all?"":nodeCte)+$"SELECT pt.playlist_node_id AS NodeId,pt.track_id AS TrackId,pt.position AS Position FROM playlist_track pt JOIN (SELECT t.id,t.club_ready {filter}) shared ON shared.id=pt.track_id WHERE "+(all?"1=1":"pt.playlist_node_id IN scope")+$" AND (shared.club_ready=1 OR pt.playlist_node_id NOT IN ({PlaylistRepository.ClubNodesSql})) ORDER BY pt.playlist_node_id,pt.position,pt.track_id";
        await using(var reader=(DbDataReader)await c.ExecuteReaderAsync(new CommandDefinition(membersSql,args,tx,cancellationToken:ct)))
        {
            var batch=new List<SharedLibraryMember>(200);
            while(await reader.ReadAsync(ct)){batch.Add(new(reader.GetInt64(0),reader.GetInt64(1),reader.GetInt32(2)));if(batch.Count==200){yield return new(revision,Members:batch.ToArray());batch.Clear();}}
            if(batch.Count>0)yield return new(revision,Members:batch.ToArray());
        }
        tx.Commit();
    }
    private sealed class SnapshotNode{public long Id{get;set;}public long? Parent{get;set;}public string Name{get;set;}="";public bool Folder{get;set;}}
}
