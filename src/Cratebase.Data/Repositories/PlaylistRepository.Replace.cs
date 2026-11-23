using Dapper;
namespace Cratebase.Data.Repositories;
public sealed partial class PlaylistRepository
{
    public async Task<bool> ReplaceImportedTracksAsync(long playlist,IReadOnlyList<long> expected,IReadOnlyList<long> replacement,CancellationToken ct=default)
    {
        using var c=connectionFactory.CreateConnection();using var tx=c.BeginTransaction();
        var actual=(await c.QueryAsync<long>(new CommandDefinition("SELECT track_id FROM playlist_track WHERE playlist_node_id=@playlist ORDER BY position",new{playlist},tx,cancellationToken:ct))).ToArray();
        if(actual.SequenceEqual(replacement.Distinct())){tx.Commit();return true;}
        if(!actual.SequenceEqual(expected)){tx.Rollback();return false;}
        if(await c.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM playlist_node WHERE id=@playlist AND node_type='playlist'",new{playlist},tx,cancellationToken:ct))!=1){tx.Rollback();return false;}
        await c.ExecuteAsync(new CommandDefinition("DELETE FROM playlist_track WHERE playlist_node_id=@playlist",new{playlist},tx,cancellationToken:ct));
        var position=0;
        foreach(var id in replacement.Distinct())await c.ExecuteAsync(new CommandDefinition("INSERT INTO playlist_track(playlist_node_id,track_id,position,date_added) VALUES(@playlist,@id,@position,@now)",new{playlist,id,position=position++,now=SqliteDateTime.ToText(DateTime.UtcNow)},tx,cancellationToken:ct));
        tx.Commit();return true;
    }
    public async Task ReplaceTrackAsync(long playlist,long original,long replacement,CancellationToken ct=default)
    {
        if(original==replacement)return;using var c=connectionFactory.CreateConnection();using var tx=c.BeginTransaction();
        await c.ExecuteAsync(new CommandDefinition("DELETE FROM playlist_track WHERE playlist_node_id=@playlist AND track_id=@original AND EXISTS(SELECT 1 FROM playlist_track WHERE playlist_node_id=@playlist AND track_id=@replacement); UPDATE playlist_track SET track_id=@replacement WHERE playlist_node_id=@playlist AND track_id=@original;",new{playlist,original,replacement},tx,cancellationToken:ct));tx.Commit();
    }
}
