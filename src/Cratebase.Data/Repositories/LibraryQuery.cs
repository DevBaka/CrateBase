using Cratebase.Core.Abstractions;
using Cratebase.Core.Models;
using Dapper;

namespace Cratebase.Data.Repositories;

public sealed partial class LibraryQuery(SqliteConnectionFactory factory) : ILibraryQuery
{
    public async Task<IReadOnlyCollection<long>> ContainedIdsAsync(LibraryTarget source,IReadOnlyCollection<long> ids,CancellationToken ct=default)
    {
        var request=await ResolveAsync(new(source),ct);using var connection=factory.CreateConnection();var found=new List<long>();
        foreach(var chunk in ids.Distinct().Chunk(400))
        {var (filter,args)=Filter(request);args.Add("containedIds",chunk);found.AddRange(await connection.QueryAsync<long>(new CommandDefinition($"SELECT t.id {filter} AND t.id IN @containedIds",args,cancellationToken:ct)));}return found;
    }
    public async Task<bool> ContainsAsync(LibraryTarget source,long trackId,CancellationToken ct=default)
    {
        var request=await ResolveAsync(new(source),ct);var (filter,args)=Filter(request);args.Add("containsId",trackId);
        using var connection=factory.CreateConnection();
        return await connection.ExecuteScalarAsync<bool>(new CommandDefinition($"SELECT EXISTS(SELECT 1 {filter} AND t.id=@containsId)",args,cancellationToken:ct));
    }
    private static readonly IReadOnlyDictionary<string,string> Columns=new Dictionary<string,string>
    {
        ["club"]="t.club_ready",["extended"]="t.extended",["intro"]="t.intro",["trash"]="t.trash",["banger"]="t.banger",["chill"]="t.chill",["ok"]="t.ok",["melodic"]="t.melodic",["abriss"]="t.abriss",["kinky"]="t.kinky",["goodvibes"]="t.goodvibes",["depressed"]="t.depressed",["remixbootleg"]="t.remixbootleg",["party"]="t.party",["classic"]="t.classic",["dark"]="t.dark",["uplifting"]="t.uplifting",["oldschool"]="t.oldschool",["love"]="t.love",["sadlove"]="t.sadlove",["funny"]="t.funny",["custom1"]="t.custom1",["custom2"]="t.custom2",["custom3"]="t.custom3",["custom4"]="t.custom4",["custom5"]="t.custom5",["custom6"]="t.custom6",["happylove"]="t.happylove",["remixrap"]="t.remixrap",["remixmetal"]="t.remixmetal",["remixpop"]="t.remixpop",["remixothers"]="t.remixothers",["remixschlager"]="t.remixschlager",["title"]="COALESCE(NULLIF(t.title,''),t.relative_path)",["artist"]="t.artist",["album"]="t.album",["albumartist"]="t.album_artist",["tracknumber"]="t.track_number",
        ["bpm"]="t.bpm",["key"]="t.musical_key",["duration"]="t.duration_ms/1000.0",["format"]="t.format",["bitrate"]="t.bitrate_kbps",["samplerate"]="t.sample_rate_hz",["channels"]="t.channels",["filesize"]="t.file_size/1000000.0",
        ["genre"]="t.genre_raw",["subgenre"]="t.sub_genre",["year"]="t.year",["rating"]="t.rating",["playcount"]="t.play_count",["comment"]="t.comment",["comment2"]="t.comment2",["color"]="t.color_tag",["lastplayed"]="t.last_played_at",["added"]="t.date_added",["modified"]="t.date_modified",["filemodified"]="t.file_mtime",["missing"]="t.missing_since",["path"]="t.relative_path",["availability"]="CASE WHEN t.missing_since IS NOT NULL THEN 'Datei nicht erreichbar' ELSE '' END"
    };
    private static string Column(string field)=>Columns.TryGetValue(field,out var column)?column:throw new ArgumentException("Unbekanntes Metadatenfeld: "+field);
    private static string Escape(string value)=>value.Replace("~","~~").Replace("%","~%").Replace("_","~_");
    private static (string Sql, DynamicParameters Args) Filter(TrackQuery query)
    {
        var args = new DynamicParameters();
        var clauses = new List<string> { "1=1" };
        if(query.Source.Kind==LibraryTargetKind.UnreachableFiles)clauses.Add("t.missing_since IS NOT NULL");
        if (query.Source.Kind == LibraryTargetKind.ClubCollection) clauses.Add("t.club_ready=1");
        if(query.Source.Kind is LibraryTargetKind.ClubCollection or LibraryTargetKind.ClubUnsorted)
            clauses.Add("(t.content_sha256 IS NULL OR NOT EXISTS(SELECT 1 FROM track duplicate WHERE duplicate.content_sha256=t.content_sha256 AND duplicate.club_ready=1 AND ((duplicate.missing_since IS NULL AND t.missing_since IS NOT NULL) OR ((duplicate.missing_since IS NULL)=(t.missing_since IS NULL) AND duplicate.id<t.id))))");
        if (query.Source.Kind == LibraryTargetKind.ClubUnsorted)
            clauses.Add($"t.club_ready=1 AND NOT EXISTS(SELECT 1 FROM playlist_track pt JOIN ({PlaylistRepository.ClubNodesSql}) c ON c.id=pt.playlist_node_id WHERE pt.track_id=t.id)");
        if (query.Source.Kind == LibraryTargetKind.TraktorCollection||query.Source.TraktorOnly)
            clauses.Add("t.id IN (SELECT CAST(imported.value AS INTEGER) FROM workspace_state s, json_each(s.json) imported WHERE s.key='traktor-collection-track-ids')");
        if (query.Source.Kind is LibraryTargetKind.Playlist or LibraryTargetKind.PlaylistFolder)
        {
            args.Add("playlist", query.Source.PlaylistId);
            clauses.Add($"(t.club_ready=1 OR NOT EXISTS(SELECT 1 FROM ({PlaylistRepository.ClubNodesSql}) c WHERE c.id=@playlist))");
            clauses.Add(query.Source.Kind == LibraryTargetKind.Playlist
                ? "EXISTS (SELECT 1 FROM playlist_track pt WHERE pt.track_id=t.id AND pt.playlist_node_id=@playlist)"
                : "t.id IN (WITH RECURSIVE nodes(id) AS (SELECT @playlist UNION ALL SELECT p.id FROM playlist_node p JOIN nodes n ON p.parent_id=n.id) SELECT pt.track_id FROM playlist_track pt JOIN nodes n ON n.id=pt.playlist_node_id)");
        }
        if(query.TrackId is {} only){clauses.Add("t.id=@onlyTrack");args.Add("onlyTrack",only);}
        if(query.Source.Kind==LibraryTargetKind.PersonalCollection)
        {
            clauses.Add(PersonalMembershipSql);
            clauses.Add("(t.content_sha256 IS NULL OR NOT EXISTS(SELECT 1 FROM track other JOIN library_root other_root ON other_root.id=other.library_root_id WHERE other.content_sha256=t.content_sha256 AND EXISTS(SELECT 1 FROM personal_track_tag own JOIN track marked ON marked.id=own.track_id WHERE marked.content_sha256=other.content_sha256) AND ((other.missing_since IS NULL AND t.missing_since IS NOT NULL) OR ((other.missing_since IS NULL)=(t.missing_since IS NULL) AND (other_root.session_cache<r.session_cache OR (other_root.session_cache=r.session_cache AND other.id<t.id))))))");
        }
        if(query.Source.Kind==LibraryTargetKind.Collection)clauses.Add("r.session_cache=0");
        if (query.Source.Kind == LibraryTargetKind.Directory)
        {
            clauses.Add("instr('/' || replace(t.relative_path,'\\','/') || '/', '/../')=0 AND instr('/' || replace(t.relative_path,'\\','/') || '/', '/./')=0 AND instr(replace(r.path,'\\','/') || '/', '/../')=0");
            args.Add("directory", System.IO.Path.GetFullPath(query.Source.Path!).TrimEnd('\\', '/').Replace('\\', '/') + "/");
            clauses.Add("rtrim(replace(r.path,'\\','/'),'/') || '/' || replace(t.relative_path,'\\','/') LIKE @directory || '%' ESCAPE '~'");
            // Escape LIKE metacharacters in physical paths.
            args.Add("directory", ((string)args.Get<string>("directory")).Replace("~", "~~").Replace("%", "~%").Replace("_", "~_"));
        }
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var fields=query.SearchField=="all"?TrackMetadata.Fields:[TrackMetadata.Get(query.SearchField)];
            var search=query.Search.Trim();
            if(query.SearchField!="all"&&TrackMetadata.Get(query.SearchField).Kind==MetadataKind.Boolean)
            {
                args.Add("searchFlag",TrackMetadata.Parse(TrackMetadata.Get(query.SearchField),search)); clauses.Add(Column(query.SearchField)+"=@searchFlag");
            }
            else
            {
                if(query.SearchField!="all"&&TrackMetadata.Get(query.SearchField).Kind==MetadataKind.Number) search=search.Replace(',','.');
                args.Add("search","%"+Escape(search)+"%");
                clauses.Add("("+string.Join(" OR ",fields.Select(f=>$"CAST({Column(f.Key)} AS TEXT) LIKE @search ESCAPE '~'"))+")");
            }
        }
        var filterIndex=0;
        var smartClauses=new List<string>();
        foreach(var entry in (query.Filters??[]).Select(f=>(Filter:f,Smart:false)).Concat((query.SmartRules??[]).Select(f=>(Filter:f,Smart:true))))
        {
            var filter=entry.Filter;
            var destination=entry.Smart?smartClauses:clauses;
            TrackMetadata.Validate(filter);
            var field=TrackMetadata.Get(filter.Field); var column=Column(field.Key);
            var parameter="filter"+filterIndex++;
            if(filter.Operator is MetadataOperator.IsEmpty or MetadataOperator.IsNotEmpty)
            {
                var empty=$"({column} IS NULL OR TRIM(CAST({column} AS TEXT))='')";
                destination.Add(filter.Operator==MetadataOperator.IsEmpty?empty:"NOT "+empty); continue;
            }
            var value=TrackMetadata.Parse(field,filter.Value);
            if(filter.Operator is MetadataOperator.Contains or MetadataOperator.NotContains)
            {
                args.Add(parameter,"%"+Escape((string)value)+"%");
                destination.Add($"COALESCE({column},'') {(filter.Operator==MetadataOperator.NotContains?"NOT LIKE":"LIKE")} @{parameter} ESCAPE '~'"); continue;
            }
            args.Add(parameter,value);
            var operation=filter.Operator switch { MetadataOperator.Equals=>"=",MetadataOperator.NotEquals=>"<>",MetadataOperator.GreaterThan=>">",MetadataOperator.GreaterOrEqual=>">=",MetadataOperator.LessThan=>"<",MetadataOperator.LessOrEqual=>"<=",_=>throw new ArgumentException("Ungültiger Filtervergleich.") };
            var expression=field.Kind==MetadataKind.Date?$"date({column})":field.Kind==MetadataKind.Text?$"{column} COLLATE NOCASE":column;
            destination.Add($"{expression} {operation} @{parameter}");
        }
        if(smartClauses.Count>0)clauses.Add("("+string.Join(query.SmartMatchAny?" OR ":" AND ",smartClauses)+")");
        var where=string.Join(" AND ",clauses);if(query.Source.Kind==LibraryTargetKind.PersonalCollection)where=PersonalProjection(where);
        return ("FROM track t JOIN library_root r ON r.id=t.library_root_id WHERE "+where,args);
    }

    private async Task<TrackQuery> ResolveAsync(TrackQuery query,CancellationToken ct)
    {
        if(query.Source.Kind!=LibraryTargetKind.SmartPlaylist)return query;
        using var connection=factory.CreateConnection();
        var json=await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition("SELECT json FROM workspace_state WHERE key=@key",new {key=SmartPlaylist.StateKey},cancellationToken:ct));
        var definition=(System.Text.Json.JsonSerializer.Deserialize<List<SmartPlaylist>>(json??"[]")??[]).FirstOrDefault(p=>p.Id==query.Source.Path)
            ??throw new InvalidOperationException("Diese Smart-Playlist existiert nicht mehr.");
        definition.Validate();
        return query with {Source=definition.Source,SmartRules=definition.Rules,SmartMatchAny=definition.MatchAny,
            Sort=query.Sort=="default"?definition.Sort:query.Sort};
    }

    public async Task<IReadOnlyList<Track>> QueryAsync(TrackQuery query, CancellationToken ct = default)
    {
        query=await ResolveAsync(query,ct);
        using var connection = factory.CreateConnection();
        var (filter, args) = Filter(query);
        var direction=query.Descending?"DESC":"ASC";
        var order=query.Sort=="default"
            ?query.Source.Kind==LibraryTargetKind.Playlist?$"(SELECT position FROM playlist_track WHERE track_id=t.id AND playlist_node_id=@playlist) {direction}":$"t.artist COLLATE NOCASE {direction}, t.title COLLATE NOCASE {direction}"
            :$"{Column(query.Sort)} {(TrackMetadata.Get(query.Sort).Kind==MetadataKind.Text?"COLLATE NOCASE":"")} {direction}";
        args.Add("limit", Math.Clamp(query.Limit, 1, 2000)); args.Add("offset", Math.Max(0, query.Offset));
        var columns=query.Source.Kind==LibraryTargetKind.PersonalCollection?PersonalProjection(TrackRepository.SelectColumns):TrackRepository.SelectColumns;if(query.Source.Kind==LibraryTargetKind.PersonalCollection)order=PersonalProjection(order);
        var result = await connection.QueryAsync<Track>(new CommandDefinition($"SELECT {columns} {filter} ORDER BY {order}, t.id LIMIT @limit OFFSET @offset", args, cancellationToken: ct));
        return result.ToList();
    }
    public async Task<bool> MatchesAsync(TrackQuery request,long id,CancellationToken ct=default)
    {
        request=await ResolveAsync(request,ct);var (sql,args)=Filter(request);args.Add("matchId",id);
        using var connection=factory.CreateConnection();
        return await connection.ExecuteScalarAsync<long>(new CommandDefinition("SELECT EXISTS(SELECT 1 "+sql+" AND t.id=@matchId)",args,cancellationToken:ct))!=0;
    }

    public async Task<TrackTotals> TotalsAsync(TrackQuery query, CancellationToken ct = default)
    {
        query=await ResolveAsync(query,ct);
        using var connection = factory.CreateConnection();
        var (filter, args) = Filter(query);
        return await connection.QuerySingleAsync<TrackTotals>(new CommandDefinition($"SELECT COUNT(*) AS Count, COALESCE(SUM(t.file_size),0) AS Bytes, COALESCE(SUM(t.duration_ms),0) AS DurationMs, COALESCE(SUM(CASE WHEN t.file_size=0 THEN 1 ELSE 0 END),0) AS UnknownSizes {filter}", args, cancellationToken: ct));
    }

    private const string PersonalMembershipSql="(t.id IN(SELECT track_id FROM personal_track_tag) OR (t.content_sha256 IS NOT NULL AND t.content_sha256 IN(SELECT marked.content_sha256 FROM personal_track_tag own JOIN track marked ON marked.id=own.track_id WHERE marked.content_sha256 IS NOT NULL)))";
    private static string PersonalFlagSql(string field)=>"(t.id IN(SELECT track_id FROM personal_track_tag WHERE field='"+field+"') OR (t.content_sha256 IS NOT NULL AND t.content_sha256 IN(SELECT marked.content_sha256 FROM personal_track_tag own JOIN track marked ON marked.id=own.track_id WHERE own.field='"+field+"' AND marked.content_sha256 IS NOT NULL)))";
    private static string PersonalProjection(string sql){foreach(var field in TrackMetadata.Fields.Where(f=>f.Kind==MetadataKind.Boolean))sql=sql.Replace(Column(field.Key),PersonalFlagSql(field.Key));return sql;}
    public async Task RecordPersonalFlagAsync(IReadOnlyCollection<long> ids,string field,bool value,CancellationToken ct=default)
    {
        if(TrackMetadata.Get(field).Kind!=MetadataKind.Boolean)throw new ArgumentException("Keine Track-Markierung.");
        using var connection=factory.CreateConnection();using var transaction=connection.BeginTransaction();
        foreach(var id in ids.Distinct())await connection.ExecuteAsync(new CommandDefinition(value?"INSERT OR IGNORE INTO personal_track_tag(track_id,field) SELECT id,@field FROM track WHERE id=@id":"DELETE FROM personal_track_tag WHERE field=@field AND (track_id=@id OR track_id IN(SELECT copy.id FROM track copy JOIN track selected ON selected.id=@id AND selected.content_sha256 IS NOT NULL AND copy.content_sha256=selected.content_sha256))",new{id,field},transaction,cancellationToken:ct));
        foreach(var id in ids.Distinct())await connection.ExecuteAsync(new CommandDefinition("INSERT INTO personal_tag_change(track_id,field,value) SELECT id,@field,@value FROM track WHERE id=@id",new{id,field,value},transaction,cancellationToken:ct));
        transaction.Commit();
    }
    public async Task SetClubReadyAsync(IReadOnlyCollection<long> ids, bool value, CancellationToken ct = default)
        => await SetFlagAsync(ids,"club",value,ct);

    public async Task SetFlagAsync(IReadOnlyCollection<long> ids,string field,bool value,CancellationToken ct=default)
    {
        if(field is not ("club" or "extended" or "intro" or "trash" or "banger" or "chill" or "ok" or "melodic" or "abriss" or "kinky" or "goodvibes" or "depressed" or "remixbootleg" or "party" or "classic" or "dark" or "uplifting" or "oldschool" or "love" or "sadlove" or "funny" or "custom1" or "custom2" or "custom3" or "custom4" or "custom5" or "custom6" or "happylove" or "remixrap" or "remixmetal" or "remixpop" or "remixothers" or "remixschlager")) throw new ArgumentException("Dieses Feld ist keine Track-Markierung.");
        using var connection = factory.CreateConnection();
        using var transaction = connection.BeginTransaction();
        foreach (var chunk in ids.Chunk(400))
            await connection.ExecuteAsync(new CommandDefinition($"UPDATE track SET {Column(field).Replace("t.","")}=@value WHERE id IN @ids", new { value, ids = chunk }, transaction, cancellationToken: ct));
        transaction.Commit();
    }
}
