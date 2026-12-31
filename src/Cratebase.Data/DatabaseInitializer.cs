using Microsoft.Data.Sqlite;

namespace Cratebase.Data;

public static class DatabaseInitializer
{
    /// <summary>Erstellt das Schema, falls es noch nicht existiert, und wendet ausstehende Spalten-
    /// Migrationen an. Idempotent, sicher bei jedem App-Start aufzurufen.</summary>
    public static void EnsureCreated(SqliteConnectionFactory connectionFactory)
    {
        WorkspaceCheckpoint.Recover(connectionFactory);
        using var connection = connectionFactory.CreateConnection();
        using var transaction = connection.BeginTransaction();

        using (var createCommand = connection.CreateCommand())
        {
            createCommand.Transaction = transaction;
            createCommand.CommandText = Schema.Sql;
            createCommand.ExecuteNonQuery();
        }

        ApplyColumnMigrations(connection, transaction, "track", Schema.TrackColumnMigrations);
        ApplyColumnMigrations(connection, transaction, "library_root", Schema.LibraryRootColumnMigrations);
        using(var hashes=connection.CreateCommand())
        {
            hashes.Transaction=transaction;
            hashes.CommandText="CREATE INDEX IF NOT EXISTS ix_track_content_sha256 ON track(content_sha256,club_ready,id);";hashes.ExecuteNonQuery();
            hashes.CommandText="UPDATE track SET content_sha256=upper(h.value) FROM json_each((SELECT json FROM workspace_state WHERE key='collaboration-v1'),'$.FileHashes') h WHERE track.id=CAST(h.key AS INTEGER) AND track.content_sha256 IS NULL AND length(h.value)=64 AND NOT EXISTS(SELECT 1 FROM workspace_state WHERE key='content-hashes-migrated-v1');";hashes.ExecuteNonQuery();
            hashes.CommandText="INSERT OR IGNORE INTO workspace_state(key,json) VALUES('content-hashes-migrated-v1','true');";hashes.ExecuteNonQuery();
        }
        using(var personal=connection.CreateCommand())
        {
            personal.Transaction=transaction;
            foreach(var field in Cratebase.Core.Models.TrackMetadata.Fields.Where(f=>f.Kind==Cratebase.Core.Models.MetadataKind.Boolean))
            {
                var column=field.Key=="club"?"club_ready":field.Key;
                personal.CommandText=$"INSERT OR IGNORE INTO personal_track_tag(track_id,field) SELECT id,@field FROM track WHERE {column}=1 AND id NOT IN(SELECT CAST(value AS INTEGER) FROM json_each(COALESCE((SELECT json FROM workspace_state WHERE key='collaboration-v1'),'{{}}'),'$.SharedFiles')) AND id NOT IN(SELECT CAST(value AS INTEGER) FROM json_each(COALESCE((SELECT json FROM workspace_state WHERE key='collaboration-v1'),'{{}}'),'$.ImportedTracks')) AND NOT EXISTS(SELECT 1 FROM workspace_state WHERE key='personal-tags-seeded-v1');";
                personal.Parameters.Clear();personal.Parameters.AddWithValue("@field",field.Key);personal.ExecuteNonQuery();
            }
            personal.Parameters.Clear();personal.CommandText="INSERT OR IGNORE INTO workspace_state(key,json) VALUES('personal-tags-seeded-v1','true');";personal.ExecuteNonQuery();
        }
        using(var journal=connection.CreateCommand())
        {
            journal.Transaction=transaction;
            journal.CommandText="CREATE TABLE IF NOT EXISTS personal_tag_change(sequence INTEGER PRIMARY KEY AUTOINCREMENT,track_id INTEGER NOT NULL,field TEXT NOT NULL,value INTEGER NOT NULL); INSERT INTO personal_tag_change(track_id,field,value) SELECT track_id,field,1 FROM personal_track_tag WHERE NOT EXISTS(SELECT 1 FROM workspace_state WHERE key='personal-tag-journal-seeded-v1'); INSERT OR IGNORE INTO workspace_state(key,json) VALUES('personal-tag-journal-seeded-v1','true');";
            journal.ExecuteNonQuery();
        }
        using(var revision=connection.CreateCommand())
        {
            revision.Transaction=transaction;
            revision.CommandText="CREATE TABLE IF NOT EXISTS library_revision(id INTEGER PRIMARY KEY CHECK(id=1),version INTEGER NOT NULL); INSERT OR IGNORE INTO library_revision(id,version) VALUES(1,1);";
            revision.ExecuteNonQuery();
            revision.CommandText="CREATE TABLE IF NOT EXISTS shared_operation(grant_id TEXT NOT NULL,operation_id TEXT NOT NULL,root_id INTEGER NOT NULL,payload_hash TEXT NOT NULL,node_id INTEGER NOT NULL,created TEXT NOT NULL,PRIMARY KEY(grant_id,operation_id));";revision.ExecuteNonQuery();
            foreach(var table in new[]{"track","playlist_node","playlist_track","library_root","workspace_state","personal_track_tag"})
                foreach(var action in new[]{"INSERT","UPDATE","DELETE"})
                {
                    var when=table=="workspace_state"?$" WHEN {(action=="DELETE"?"OLD":"NEW")}.key<>'collaboration-v1'":"";
                    revision.CommandText=$"CREATE TRIGGER IF NOT EXISTS revision_{table}_{action} AFTER {action} ON {table}{when} BEGIN UPDATE library_revision SET version=version+1 WHERE id=1; END;";
                    revision.ExecuteNonQuery();
                }
        }

        // schema_version wird gepflegt (insert-or-update), primär informativ - die eigentliche
        // Idempotenz läuft über "IF NOT EXISTS" (Tabellen) bzw. PRAGMA table_info (Spalten), nicht
        // über einen Vergleich mit dieser Nummer.
        using (var upsertVersionCommand = connection.CreateCommand())
        {
            upsertVersionCommand.Transaction = transaction;
            upsertVersionCommand.CommandText = """
                DELETE FROM schema_version;
                INSERT INTO schema_version (version) VALUES (@version);
                """;
            upsertVersionCommand.Parameters.AddWithValue("@version", Schema.CurrentVersion);
            upsertVersionCommand.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    /// <summary>
    /// SQLite kennt kein "ALTER TABLE ... ADD COLUMN IF NOT EXISTS" - ohne diese Prüfung würde
    /// jeder zweite Start (Spalte existiert schon) mit einem SQL-Fehler abbrechen. PRAGMA
    /// table_info listet die tatsächlich vorhandenen Spalten, unabhängig davon, ob die DB frisch
    /// (Spalten kamen direkt aus dem CREATE TABLE) oder eine ältere, bereits befüllte DB ist
    /// (Spalten fehlen noch, ALTER TABLE muss laufen). Generisch über den Tabellennamen, damit
    /// dasselbe Muster für track UND library_root (NML-Export-Spalten, s. Schema.cs) gilt.
    /// </summary>
    private static void ApplyColumnMigrations(SqliteConnection connection, SqliteTransaction transaction, string tableName, (string Column, string Ddl)[] migrations)
    {
        var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var pragmaCommand = connection.CreateCommand())
        {
            pragmaCommand.Transaction = transaction;
            pragmaCommand.CommandText = $"PRAGMA table_info({tableName});";
            using var reader = pragmaCommand.ExecuteReader();
            var nameOrdinal = reader.GetOrdinal("name");
            while (reader.Read())
            {
                existingColumns.Add(reader.GetString(nameOrdinal));
            }
        }

        foreach (var (column, ddl) in migrations)
        {
            if (existingColumns.Contains(column))
            {
                continue;
            }

            using var alterCommand = connection.CreateCommand();
            alterCommand.Transaction = transaction;
            alterCommand.CommandText = ddl;
            alterCommand.ExecuteNonQuery();
        }
    }
}
