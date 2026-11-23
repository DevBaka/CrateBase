using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Cratebase.Core.Models;
namespace Cratebase.Server;

public sealed record CollabBaseline(CollabNode? Node,CollabNode? Parent,CollabNode[]? Descendants=null,Dictionary<long,long[]>? Members=null);

/// <summary>One WAL database per invitation. Publishing a snapshot is atomic.</summary>
public sealed class CollabOfflineStore(string directory)
{
    private readonly ConcurrentDictionary<Guid,SemaphoreSlim> locks=new();
    private readonly ConcurrentDictionary<Guid,SemaphoreSlim> synchronizations=new();
    public async Task<IDisposable> EnterSynchronizationAsync(Guid peer,CancellationToken ct)
    {var gate=synchronizations.GetOrAdd(peer,_=>new(1,1));await gate.WaitAsync(ct);return new Release(gate);}
    private sealed class Release(SemaphoreSlim gate):IDisposable{public void Dispose()=>gate.Release();}
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    private string FileName(Guid peer)=>Path.Combine(directory,peer.ToString("N")+".sqlite");
    private static SqliteCommand Command(SqliteConnection c,string sql,SqliteTransaction? tx=null,params (string,object?)[] parameters)
    {var cmd=c.CreateCommand();cmd.CommandText=sql;cmd.Transaction=tx;foreach(var (name,value) in parameters)cmd.Parameters.AddWithValue(name,value??DBNull.Value);return cmd;}
    private SqliteConnection Open(Guid peer,bool create=false)
    {
        if(create)Directory.CreateDirectory(directory);
        var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=FileName(peer),Mode=create?SqliteOpenMode.ReadWriteCreate:SqliteOpenMode.ReadWrite,Pooling=false}.ToString());c.Open();
        using var setup=Command(c,(create?"PRAGMA journal_mode=WAL;":"")+" PRAGMA busy_timeout=5000;");setup.ExecuteNonQuery();
        if(create)
        {
            using var schema=Command(c,"""
                CREATE TABLE IF NOT EXISTS snapshot(id INTEGER PRIMARY KEY CHECK(id=1),json TEXT NOT NULL,updated TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS node(id INTEGER PRIMARY KEY,parent INTEGER,name TEXT NOT NULL,folder INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS base_node(id INTEGER PRIMARY KEY,parent INTEGER,name TEXT NOT NULL,folder INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS track(id INTEGER PRIMARY KEY,json TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS member(node INTEGER NOT NULL,track INTEGER NOT NULL,position INTEGER NOT NULL,PRIMARY KEY(node,track));
                CREATE INDEX IF NOT EXISTS member_track ON member(track);
                CREATE TABLE IF NOT EXISTS base_member(node INTEGER NOT NULL,track INTEGER NOT NULL,position INTEGER NOT NULL,PRIMARY KEY(node,track));
                CREATE TABLE IF NOT EXISTS pending(id TEXT PRIMARY KEY,json TEXT NOT NULL,created INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS temporary(id INTEGER PRIMARY KEY,remote INTEGER NOT NULL);
                """);schema.ExecuteNonQuery();
        }
        return c;
    }
    public CollabCatalog? Catalog(Guid peer)
    {
        if(!File.Exists(FileName(peer)))return null;
        using var c=Open(peer);if(!HasTable(c,"snapshot"))return null;using var cmd=Command(c,"SELECT json FROM snapshot WHERE id=1");
        if(cmd.ExecuteScalar() is not string json)return null;
        return JsonSerializer.Deserialize<CollabCatalog>(json,Json)! with{Nodes=Nodes(c)};
    }
    private static CollabNode[] Nodes(SqliteConnection c,SqliteTransaction? tx=null)
    {
        using var cmd=Command(c,"SELECT id,parent,name,folder FROM node ORDER BY id",tx);using var read=cmd.ExecuteReader();var list=new List<CollabNode>();
        while(read.Read())list.Add(new(read.GetInt64(0),read.IsDBNull(1)?null:read.GetInt64(1),read.GetString(2),read.GetBoolean(3)));return list.ToArray();
    }
    public CollabPage Page(Guid peer,long node,int offset,string? search=null,IReadOnlyCollection<long>? onlyIds=null)
    {
        using var c=Open(peer);using var tx=c.BeginTransaction(deferred:true);
        using var exists=Command(c,"SELECT folder FROM node WHERE id=@id",tx,("@id",node));var folder=exists.ExecuteScalar();if(folder==null)throw new KeyNotFoundException("Quelle nicht im Offline-Katalog.");
        var tree="WITH RECURSIVE scope(id) AS(SELECT @node UNION SELECT n.id FROM node n JOIN scope s ON n.parent=s.id) ";
        var where=" FROM track t WHERE t.id IN(SELECT m.track FROM member m JOIN scope s ON m.node=s.id)";
        if(onlyIds!=null)where+=" AND t.id IN(SELECT CAST(value AS INTEGER) FROM json_each(@ids))";
        if(!string.IsNullOrWhiteSpace(search))
            where+=" AND ("+string.Join(" OR ",new[]{"title","artist","album","genre","subGenre","bpm","musicalKey","format","comment","comment2"}.Select(f=>$"COALESCE(CAST(json_extract(t.json,'$.{f}') AS TEXT),'') LIKE @search ESCAPE '~'"))+")";
        var needle="%"+(search??"").Replace("~","~~").Replace("%","~%").Replace("_","~_")+"%";
        using var count=Command(c,tree+"SELECT COUNT(*)"+where,tx,("@node",node),("@search",needle),("@ids",JsonSerializer.Serialize(onlyIds??[])));var total=Convert.ToInt32(count.ExecuteScalar());
        var order=Convert.ToBoolean(folder)?"json_extract(t.json,'$.artist') COLLATE NOCASE,json_extract(t.json,'$.title') COLLATE NOCASE,t.id":"(SELECT position FROM member WHERE node=@node AND track=t.id),t.id";
        using var query=Command(c,tree+"SELECT t.json"+where+" ORDER BY "+order+" LIMIT 200 OFFSET @offset",tx,("@node",node),("@search",needle),("@offset",Math.Max(0,offset)),("@ids",JsonSerializer.Serialize(onlyIds??[])));using var rows=query.ExecuteReader();var result=new List<CollabTrack>();
        while(rows.Read())result.Add(JsonSerializer.Deserialize<CollabTrack>(rows.GetString(0),Json)!);return new(result.ToArray(),total);
    }
    public CollabPending[] Pending(Guid peer)
    {
        if(!File.Exists(FileName(peer)))return [];
        using var c=Open(peer);if(!HasTable(c,"pending"))return [];using var cmd=Command(c,"SELECT json FROM pending ORDER BY rowid");using var rows=cmd.ExecuteReader();var list=new List<CollabPending>();
        while(rows.Read())list.Add(JsonSerializer.Deserialize<CollabPending>(rows.GetString(0),Json)!);return list.ToArray();
    }
    public CollabTrack? Track(Guid peer,long id)
    {
        if(!File.Exists(FileName(peer)))return null;using var c=Open(peer);if(!HasTable(c,"track"))return null;
        using var cmd=Command(c,"SELECT json FROM track WHERE id=@id",null,("@id",id));return cmd.ExecuteScalar() is string json?JsonSerializer.Deserialize<CollabTrack>(json,Json):null;
    }
    public CollabTrack? FindHash(Guid peer,string hash)
    {
        if(!File.Exists(FileName(peer)))return null;using var c=Open(peer);if(!HasTable(c,"track"))return null;
        using var cmd=Command(c,"SELECT json FROM track WHERE json_extract(json,'$.contentHash')=@hash LIMIT 1",null,("@hash",hash));return cmd.ExecuteScalar() is string json?JsonSerializer.Deserialize<CollabTrack>(json,Json):null;
    }
    private static bool HasTable(SqliteConnection c,string name)
    {using var cmd=Command(c,"SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@name",null,("@name",name));return Convert.ToInt32(cmd.ExecuteScalar())!=0;}
    public Dictionary<long,long> Mapping(Guid peer)
    {using var c=Open(peer);using var cmd=Command(c,"SELECT id,remote FROM temporary");using var rows=cmd.ExecuteReader();var map=new Dictionary<long,long>();while(rows.Read())map[rows.GetInt64(0)]=rows.GetInt64(1);return map;}
    public async Task<Snapshot> BeginAsync(Guid peer,CollabCatalog catalog,CancellationToken ct)
    {
        var gate=locks.GetOrAdd(peer,_=>new(1,1));await gate.WaitAsync(ct);
        SqliteConnection? connection=null;
        try{connection=Open(peer,true);return new Snapshot(connection,catalog,gate);}catch{connection?.Dispose();gate.Release();throw;}
    }
    public sealed class Snapshot:IDisposable
    {
        private readonly SqliteConnection connection;private readonly SqliteTransaction transaction;private readonly SemaphoreSlim gate;private readonly CollabCatalog catalog;
        internal Snapshot(SqliteConnection c,CollabCatalog catalog,SemaphoreSlim gate)
        {
            connection=c;this.catalog=catalog;this.gate=gate;transaction=c.BeginTransaction();
            using(var clear=Command(c,"DELETE FROM member;DELETE FROM track;DELETE FROM node;",transaction))clear.ExecuteNonQuery();
            foreach(var n in catalog.Nodes){using var insert=Command(c,"INSERT INTO node VALUES(@id,@parent,@name,@folder)",transaction,("@id",n.Id),("@parent",n.ParentId),("@name",n.Name),("@folder",n.Folder));insert.ExecuteNonQuery();}
        }
        public void Add(long node,int start,CollabTrack[] tracks,bool membership,CancellationToken ct)
        {
            foreach(var (track,index) in tracks.Select((t,i)=>(t,i)))
            {
                ct.ThrowIfCancellationRequested();using var insert=Command(connection,"INSERT INTO track VALUES(@id,@json) ON CONFLICT(id) DO UPDATE SET json=excluded.json",transaction,("@id",track.Id),("@json",JsonSerializer.Serialize(track,Json)));insert.ExecuteNonQuery();
                if(membership){using var member=Command(connection,"INSERT OR REPLACE INTO member VALUES(@node,@id,@position)",transaction,("@node",node),("@id",track.Id),("@position",start+index));member.ExecuteNonQuery();}
            }
        }
        public void Commit()
        {
            using(var baseline=Command(connection,"DELETE FROM base_node;INSERT INTO base_node SELECT * FROM node;DELETE FROM base_member;INSERT INTO base_member SELECT * FROM member;",transaction))baseline.ExecuteNonQuery();
            using var cmd=Command(connection,"INSERT INTO snapshot VALUES(1,@json,@updated) ON CONFLICT(id) DO UPDATE SET json=excluded.json,updated=excluded.updated",transaction,("@json",JsonSerializer.Serialize(catalog with{Nodes=[]},Json)),("@updated",DateTime.UtcNow.ToString("O")));cmd.ExecuteNonQuery();transaction.Commit();
        }
        public void AddMembers(SharedLibraryMember[] members,CancellationToken ct)
        {
            foreach(var m in members)
            {ct.ThrowIfCancellationRequested();using var insert=Command(connection,"INSERT INTO member VALUES(@node,@track,@position)",transaction,("@node",m.NodeId),("@track",m.TrackId),("@position",m.Position));insert.ExecuteNonQuery();}
        }
        public void CheckCounts(long tracks,long members)
        {
            using var t=Command(connection,"SELECT COUNT(*) FROM track",transaction);using var m=Command(connection,"SELECT COUNT(*) FROM member",transaction);
            using var invalid=Command(connection,"SELECT COUNT(*) FROM member m LEFT JOIN node n ON n.id=m.node LEFT JOIN track t ON t.id=m.track WHERE n.id IS NULL OR t.id IS NULL",transaction);
            if(Convert.ToInt64(t.ExecuteScalar())!=tracks||Convert.ToInt64(m.ExecuteScalar())!=members||Convert.ToInt64(invalid.ExecuteScalar())!=0)throw new IOException("Snapshot ist unvollständig oder enthält ungültige Verweise.");
        }
        public void Dispose(){transaction.Dispose();connection.Dispose();gate.Release();}
    }
    private static long[] Members(SqliteConnection c,long id,SqliteTransaction? tx=null)
    {using var cmd=Command(c,"SELECT track FROM member WHERE node=@id ORDER BY position,track",tx,("@id",id));using var rows=cmd.ExecuteReader();var ids=new List<long>();while(rows.Read())ids.Add(rows.GetInt64(0));return ids.ToArray();}
    public async Task<CollabPending> QueueAsync(Guid peer,CollabEdit edit,CancellationToken ct=default,long? reuseTemporary=null)
    {
        var gate=locks.GetOrAdd(peer,_=>new(1,1));await gate.WaitAsync(ct);
        try
        {
            var catalog=Catalog(peer)??throw new InvalidOperationException("Zuerst einen Offline-Katalog synchronisieren.");
            if(!catalog.Rights.EditPlaylists||catalog.RootId==0)throw new UnauthorizedAccessException("Keine gemeinsame Playlist-Bearbeitung erlaubt.");
            using var c=Open(peer);using var tx=c.BeginTransaction();var nodes=Nodes(c,tx);var node=nodes.FirstOrDefault(n=>n.Id==edit.Id);var parent=nodes.FirstOrDefault(n=>n.Id==(edit.ParentId??catalog.RootId));
            if(edit.Action=="create"){Collaboration.ValidateName(edit.Name);if(parent?.Folder!=true)throw new ArgumentException("Zielgruppe fehlt.");}
            else if(node==null)throw new ArgumentException("Playlist fehlt im Offline-Katalog.");
            if(edit.Id==catalog.RootId&&edit.Action is "delete" or "move" or "rename")throw new UnauthorizedAccessException();
            if(edit.Action is "add" or "remove"&&(node?.Folder!=false||edit.TrackIds is not{Length:>0 and <=200}))throw new ArgumentException("Track-Auswahl oder Playlist ungültig.");
            if(edit.Action is "rename" or "move") {if(edit.Action=="rename")Collaboration.ValidateName(edit.Name);if(edit.Action=="move"&&parent?.Folder!=true)throw new ArgumentException("Zielgruppe fehlt.");}
            if(edit.Action is "create" or "move")edit=edit with{ParentId=parent!.Id};
            if(edit.Action=="move")
            {var cursor=parent;var visited=new HashSet<long>();while(cursor!=null){if(cursor.Id==node!.Id||!visited.Add(cursor.Id))throw new ArgumentException("Verschieben würde einen Kreis erzeugen.");cursor=nodes.FirstOrDefault(n=>n.Id==cursor.ParentId);}}
            if(edit.Action=="add")foreach(var id in edit.TrackIds??[]){using var exists=Command(c,"SELECT COUNT(*) FROM track WHERE id=@id",tx,("@id",id));if(Convert.ToInt32(exists.ExecuteScalar())!=1)throw new ArgumentException("Track fehlt im Offline-Katalog.");}
            if(edit.Action is not("create" or "rename" or "move" or "delete" or "add" or "remove"))throw new ArgumentException("Unbekannte Aktion.");
            CollabNode[]? descendants=null;Dictionary<long,long[]>? members=null;
            if(edit.Action=="delete")
            {
                var ids=new HashSet<long>{node!.Id};bool added;do{added=false;foreach(var n in nodes)if(n.ParentId is {} p&&ids.Contains(p))added|=ids.Add(n.Id);}while(added);
                descendants=nodes.Where(n=>ids.Contains(n.Id)).OrderBy(n=>n.Id).ToArray();members=descendants.Where(n=>!n.Folder).ToDictionary(n=>n.Id,n=>Members(c,n.Id,tx));
            }
            long? temporary=null;
            if(edit.Action=="create")
            {
                using var min=Command(c,"SELECT MIN(id) FROM node",tx);var smallest=min.ExecuteScalar();temporary=Math.Min(0,smallest is long value?value:0)-1;
                if(reuseTemporary.HasValue)
                {if(reuseTemporary>=0||!Pending(peer).Any(p=>p.Status=="conflict"&&p.TemporaryId==reuseTemporary))throw new ArgumentException("Ungültige lokale Konflikt-Identität.");temporary=reuseTemporary;}
            }
            var pending=new CollabPending(Guid.NewGuid(),edit,JsonSerializer.Serialize(new CollabBaseline(node,parent,descendants,members),Json),"pending",null,DateTime.UtcNow,temporary);
            using(var size=Command(c,"SELECT COUNT(*) FROM pending WHERE json_extract(json,'$.status') NOT IN ('applied','discarded')",tx))if(Convert.ToInt32(size.ExecuteScalar())>=1000)throw new InvalidOperationException("Maximal 1.000 offene Änderungen pro Freigabe.");
            SavePending(c,tx,pending);Project(c,tx,pending);tx.Commit();return pending;
        }
        finally{gate.Release();}
    }
    private static void SavePending(SqliteConnection c,SqliteTransaction tx,CollabPending pending)
    {using var cmd=Command(c,"INSERT INTO pending VALUES(@id,@json,@created) ON CONFLICT(id) DO UPDATE SET json=excluded.json",tx,("@id",pending.Id.ToString("N")),("@json",JsonSerializer.Serialize(pending,Json)),("@created",pending.CreatedUtc.Ticks));cmd.ExecuteNonQuery();}
    private static void Project(SqliteConnection c,SqliteTransaction tx,CollabPending pending)
    {
        var e=pending.Edit;var id=e.Id;var parent=e.ParentId;
        if(e.Action=="create") {using var cmd=Command(c,"INSERT OR IGNORE INTO node VALUES(@id,@parent,@name,@folder)",tx,("@id",pending.TemporaryId),("@parent",parent),("@name",e.Name),("@folder",e.Folder));cmd.ExecuteNonQuery();}
        else if(e.Action is "rename" or "move") {using var cmd=Command(c,e.Action=="rename"?"UPDATE node SET name=@value WHERE id=@id":"UPDATE node SET parent=@value WHERE id=@id",tx,("@id",id),("@value",e.Action=="rename"?e.Name:(object?)parent));cmd.ExecuteNonQuery();}
        else if(e.Action=="delete")
        {using var cmd=Command(c,"WITH RECURSIVE scope(id) AS(SELECT @id UNION SELECT n.id FROM node n JOIN scope s ON n.parent=s.id) DELETE FROM member WHERE node IN scope;WITH RECURSIVE scope(id) AS(SELECT @id UNION SELECT n.id FROM node n JOIN scope s ON n.parent=s.id) DELETE FROM node WHERE id IN scope",tx,("@id",id));cmd.ExecuteNonQuery();}
        else foreach(var track in e.TrackIds??[])
        {using var cmd=Command(c,e.Action=="add"?"INSERT OR IGNORE INTO member SELECT @id,@track,COALESCE(MAX(position),-1)+1 FROM member WHERE node=@id":"DELETE FROM member WHERE node=@id AND track=@track",tx,("@id",id),("@track",track));cmd.ExecuteNonQuery();}
    }
    public async Task SetStatusAsync(Guid peer,CollabPending pending,string status,string? error=null,long? remoteId=null,CancellationToken ct=default)
    {
        var gate=locks.GetOrAdd(peer,_=>new(1,1));await gate.WaitAsync(ct);try
        {
            using var c=Open(peer);using var tx=c.BeginTransaction();SavePending(c,tx,pending with{Status=status,Error=error});
            if(remoteId.HasValue&&pending.TemporaryId.HasValue){using var cmd=Command(c,"INSERT OR REPLACE INTO temporary VALUES(@id,@remote)",tx,("@id",pending.TemporaryId.Value),("@remote",remoteId.Value));cmd.ExecuteNonQuery();}
            tx.Commit();
        }finally{gate.Release();}
    }
    public async Task ReapplyAsync(Guid peer,CancellationToken ct=default)
    {
        var edits=Pending(peer).Where(p=>p.Status=="pending").ToArray();var map=Mapping(peer);var gate=locks.GetOrAdd(peer,_=>new(1,1));await gate.WaitAsync(ct);try
        {
            using var c=Open(peer);using var tx=c.BeginTransaction();using(var restore=Command(c,"DELETE FROM node;INSERT INTO node SELECT * FROM base_node;DELETE FROM member;INSERT INTO member SELECT * FROM base_member;",tx))restore.ExecuteNonQuery();
            long? Resolve(long? id)=>id is <0&&map.TryGetValue(id.Value,out var actual)?actual:id;
            foreach(var pending in edits)Project(c,tx,pending with{Edit=pending.Edit with{Id=Resolve(pending.Edit.Id),ParentId=Resolve(pending.Edit.ParentId)}});tx.Commit();
        }finally{gate.Release();}
    }
}
