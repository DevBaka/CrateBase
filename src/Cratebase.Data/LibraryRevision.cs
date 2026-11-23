using Cratebase.Core.Abstractions;
using Microsoft.Data.Sqlite;

namespace Cratebase.Data;

/// <summary>Persistent, trigger-backed change counter shared by all connections and restarts.</summary>
public sealed class LibraryRevision : ILibraryRevision
{
    private readonly SqliteConnection _connection;
    private readonly SemaphoreSlim _gate=new(1,1);
    public LibraryRevision(SqliteConnectionFactory factory) { _connection=factory.CreateConnection(); }
    public async Task<long> ReadAsync(CancellationToken ct=default)
    {
        await _gate.WaitAsync(ct);
        try { using var command=_connection.CreateCommand();command.CommandText="SELECT version FROM library_revision WHERE id=1";return Convert.ToInt64(await command.ExecuteScalarAsync(ct)); }
        finally {_gate.Release();}
    }
    public void Dispose()=>_connection.Dispose();
}
