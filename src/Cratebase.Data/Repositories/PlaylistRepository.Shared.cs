using Cratebase.Core.Models;
using Dapper;
namespace Cratebase.Data.Repositories;

public sealed partial class PlaylistRepository
{
    public async Task<long?> SharedOperationAsync(long rootId,Guid grantId,Guid operationId,CancellationToken ct=default)
    {
        using var connection=connectionFactory.CreateConnection();return await connection.ExecuteScalarAsync<long?>(new CommandDefinition("SELECT node_id FROM shared_operation WHERE root_id=@rootId AND grant_id=@grantId AND operation_id=@operationId",new{rootId,grantId=grantId.ToString("N"),operationId=operationId.ToString("N")},cancellationToken:ct));
    }
    public async Task<long?> ApplySharedEditAsync(long rootId,long expectedRevision,SharedPlaylistEdit edit,CancellationToken ct=default)
    {
        using var connection=connectionFactory.CreateConnection();using var transaction=connection.BeginTransaction();
        async Task<T> Value<T>(string sql,object? args=null)=>(await connection.ExecuteScalarAsync<T>(new CommandDefinition(sql,args,transaction,cancellationToken:ct)))!;
        async Task Execute(string sql,object args)=>await connection.ExecuteAsync(new CommandDefinition(sql,args,transaction,cancellationToken:ct));
        if(edit.OperationId is {} operation)
        {
            if(edit.GrantId==null||edit.PayloadHash?.Length!=64)throw new ArgumentException("Ungültige Operationsidentität.");
            var prior=await connection.QuerySingleOrDefaultAsync<(string Payload,long Node)>(new CommandDefinition("SELECT payload_hash AS Payload,node_id AS Node FROM shared_operation WHERE grant_id=@grant AND operation_id=@operation AND root_id=@rootId",new{grant=edit.GrantId.Value.ToString("N"),operation=operation.ToString("N"),rootId},transaction,cancellationToken:ct));
            if(prior.Payload!=null){if(prior.Payload!=edit.PayloadHash)throw new ArgumentException("Operations-ID wurde mit anderem Inhalt wiederverwendet.");return prior.Node;}
        }
        if(await Value<long>("SELECT version FROM library_revision WHERE id=1")!=expectedRevision)throw new SharedEditConflictException();
        const string scope="WITH RECURSIVE scope(id) AS (SELECT @rootId UNION SELECT p.id FROM playlist_node p JOIN scope s ON p.parent_id=s.id) ";
        async Task<bool> Scoped(long? id,bool folder=false)=>id.HasValue&&await Value<int>(scope+"SELECT COUNT(*) FROM playlist_node p JOIN scope s ON p.id=s.id WHERE p.id=@id"+(folder?" AND p.node_type='folder'":""),new{rootId,id})==1;
        static void Name(string? name){if(string.IsNullOrWhiteSpace(name)||name.Length>200)throw new ArgumentException("Ungültiger Playlist-Name.");}
        var now=SqliteDateTime.ToText(DateTime.UtcNow);long? result=edit.Id;
        if(edit.Action=="create")
        {
            Name(edit.Name);var parent=edit.ParentId??rootId;if(!await Scoped(parent,true))throw new UnauthorizedAccessException();
            result=await Value<long>("INSERT INTO playlist_node(parent_id,node_type,name,sort_order,created_at,updated_at) VALUES(@parent,@type,@name,0,@now,@now) RETURNING id",new{parent,type=edit.Folder?"folder":"playlist",name=edit.Name!.Trim(),now});
        }
        else
        {
            if(!await Scoped(edit.Id))throw new UnauthorizedAccessException();var id=edit.Id!.Value;
            if(edit.Action is "add" or "remove")
            {
                if(edit.TrackIds is not{Length:>0 and <=200}||await Value<string>("SELECT node_type FROM playlist_node WHERE id=@id",new{id})!="playlist")throw new ArgumentException("1–200 Tracks und eine Playlist erforderlich.");
                foreach(var trackId in edit.TrackIds)
                {
                    if(edit.Action=="remove"){await Execute("DELETE FROM playlist_track WHERE playlist_node_id=@id AND track_id=@trackId",new{id,trackId});continue;}
                    var clubNodes=ClubNodesSql;
                    var allowed=await Value<int>(scope+$"SELECT COUNT(*) FROM track t WHERE t.id=@trackId AND ((EXISTS(SELECT 1 FROM playlist_track pt JOIN scope s ON pt.playlist_node_id=s.id WHERE pt.track_id=t.id) AND (t.club_ready=1 OR @rootId NOT IN ({clubNodes}))) OR (t.club_ready=1 AND @rootId=(SELECT CAST(json AS INTEGER) FROM workspace_state WHERE key='club-playlist-root')))",new{rootId,trackId});
                    if(allowed!=1)throw new UnauthorizedAccessException();
                    await Execute("INSERT OR IGNORE INTO playlist_track(playlist_node_id,track_id,position,date_added) VALUES(@id,@trackId,(SELECT COALESCE(MAX(position),-1)+1 FROM playlist_track WHERE playlist_node_id=@id),@now)",new{id,trackId,now});
                }
            }
            else
            {
                if(id==rootId)throw new UnauthorizedAccessException();
                if(edit.Action=="rename"){Name(edit.Name);await Execute("UPDATE playlist_node SET name=@name,updated_at=@now WHERE id=@id",new{id,name=edit.Name!.Trim(),now});}
                else if(edit.Action=="delete")await Execute("DELETE FROM playlist_node WHERE id=@id",new{id});
                else if(edit.Action=="move")
                {
                    if(!await Scoped(edit.ParentId,true))throw new UnauthorizedAccessException();
                    if(await Value<int>("WITH RECURSIVE descendants(id) AS (SELECT @id UNION SELECT p.id FROM playlist_node p JOIN descendants d ON p.parent_id=d.id) SELECT COUNT(*) FROM descendants WHERE id=@parent",new{id,parent=edit.ParentId})>0)throw new ArgumentException("Verschieben würde einen Kreis erzeugen.");
                    await Execute("UPDATE playlist_node SET parent_id=@parent,updated_at=@now WHERE id=@id",new{id,parent=edit.ParentId,now});
                }
                else throw new ArgumentException("Unbekannte Aktion.");
            }
        }
        await Execute("UPDATE workspace_state SET json=json_insert(json,'$.Audit[#]',json_object('At',@at,'Actor',@actor,'Action',@action,'NodeId',@nodeId)) WHERE key='collaboration-v1'",new{at=DateTime.UtcNow.ToString("O"),actor=edit.Actor,action=edit.Action,nodeId=result});
        await Execute("UPDATE workspace_state SET json=json_remove(json,'$.Audit[0]') WHERE key='collaboration-v1' AND json_array_length(json,'$.Audit')>1000",new{});
        if(edit.OperationId is {} op)await Execute("INSERT INTO shared_operation VALUES(@grant,@operation,@rootId,@hash,@node,@created)",new{grant=edit.GrantId!.Value.ToString("N"),operation=op.ToString("N"),rootId,hash=edit.PayloadHash,node=result,created=DateTime.UtcNow.ToString("O")});
        transaction.Commit();return result;
    }
}
