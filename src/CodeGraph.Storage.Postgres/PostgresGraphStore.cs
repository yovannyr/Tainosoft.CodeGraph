using CodeGraph.Application;
using CodeGraph.Domain;
using Npgsql;

namespace CodeGraph.Storage.Postgres;

public sealed class PostgresGraphStore(NpgsqlDataSource dataSource) : ICodeGraphStore
{
    private static NpgsqlCommand Command(NpgsqlConnection connection, string sql, NpgsqlTransaction? tx, params object[] values)
    {
        var cmd = new NpgsqlCommand(sql, connection, tx);
        foreach (var value in values)
            cmd.Parameters.Add(value is TypedNull n ? new NpgsqlParameter { Value = DBNull.Value, NpgsqlDbType = n.Type } : new NpgsqlParameter { Value = value });
        return cmd;
    }
    private sealed record TypedNull(NpgsqlTypes.NpgsqlDbType Type);
    private static async Task Execute(NpgsqlConnection c, NpgsqlTransaction? t, CancellationToken ct, string sql, params object[] values)
    {
        await using var cmd = Command(c, sql, t, values);
        await cmd.ExecuteNonQueryAsync(ct);
    }
    public async Task MigrateAsync(CancellationToken ct)
    {
        await using var c = await dataSource.OpenConnectionAsync(ct);
        await using var t = await c.BeginTransactionAsync(ct);
        await Execute(c,t,ct,"SELECT pg_advisory_xact_lock(15715443)");
        using var stream = typeof(PostgresGraphStore).Assembly.GetManifestResourceStream("CodeGraph.Storage.Postgres.schema.sql")!;
        using var reader = new StreamReader(stream);
        await Execute(c,t,ct,await reader.ReadToEndAsync(ct));
        await t.CommitAsync(ct);
    }
    public async Task<Repository> RegisterAsync(string root, CancellationToken ct)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
        await using var c = await dataSource.OpenConnectionAsync(ct);
        await using var cmd = Command(c,"INSERT INTO repository(id,root) VALUES($1,$2) ON CONFLICT(root) DO UPDATE SET root=excluded.root RETURNING id",null,Guid.NewGuid(),root);
        return new((Guid)(await cmd.ExecuteScalarAsync(ct))!,root);
    }
    public async Task<Repository> GetRepositoryAsync(Guid id, CancellationToken ct)
    {
        await using var c = await dataSource.OpenConnectionAsync(ct);
        await using var cmd = Command(c,"SELECT root FROM repository WHERE id=$1",null,id);
        return new(id, (string?)await cmd.ExecuteScalarAsync(ct) ?? throw new KeyNotFoundException("Unknown repository."));
    }
    public Task PublishAsync(GraphSnapshot s, CancellationToken ct) => PublishCoreAsync(s,null,false,ct);
    public Task PublishIfCurrentAsync(GraphSnapshot s, Guid? expectedCurrent, CancellationToken ct) => PublishCoreAsync(s,expectedCurrent,true,ct);
    private async Task PublishCoreAsync(GraphSnapshot s, Guid? expectedCurrent, bool compare, CancellationToken ct)
    {
        await using var c = await dataSource.OpenConnectionAsync(ct);
        await using var t = await c.BeginTransactionAsync(ct);
        await Execute(c,t,ct,"SELECT id FROM repository WHERE id=$1 FOR UPDATE",s.RepositoryId);
        Guid? actual;
        await using(var head=Command(c,"SELECT snapshot_id FROM current_snapshot WHERE repo_id=$1",t,s.RepositoryId))
            actual=(Guid?)await head.ExecuteScalarAsync(ct);
        if(compare&&actual!=expectedCurrent)throw new InvalidOperationException("Concurrent publication detected; refresh again.");
        var previous=new Dictionary<(string Table,int Bucket),(string Hash,int Count)>();
        if(actual is { } parent)
        {
            await using var q=Command(c,"SELECT fact_table,bucket,hash,row_count FROM snapshot_bucket WHERE snapshot_id=$1",t,parent);
            await using var reader=await q.ExecuteReaderAsync(ct);
            while(await reader.ReadAsync(ct))previous.Add((reader.GetString(0),reader.GetInt32(1)),(reader.GetString(2),reader.GetInt32(3)));
        }
        await Execute(c,t,ct,"INSERT INTO snapshot(id,repo_id,fingerprint,analyzer,artifact_sha256,worktree_manifest) VALUES($1,$2,$3,$4,$5,$6::jsonb)",s.Id,s.RepositoryId,s.Fingerprint,s.Analyzer,s.ArtifactSha256,
            s.Manifest is null ? new TypedNull(NpgsqlTypes.NpgsqlDbType.Text) : System.Text.Json.JsonSerializer.Serialize(s.Manifest));
        // Reuse only full semantic equality, not merely unchanged file bytes.
        long reused=0,written=0;
        async Task Persist<T>(string table,string columns,IEnumerable<T> rows,Func<T,string> key,Func<NpgsqlBinaryImporter,T,Task> write)
        {
            var buckets=FactBuckets.Create(rows,key,ct);
            var unchanged=buckets.Where(b=>previous.TryGetValue((table,b.Number),out var old)&&old.Hash==b.Hash&&old.Count==b.Rows.Count).ToArray();
            if(unchanged.Length>0)
            {
                // All identifiers are internal fixed literals, never user input.
                await using var copy=Command(c,$"INSERT INTO {table}(snapshot_id,bucket,{columns}) SELECT $1,bucket,{columns} FROM {table} WHERE snapshot_id=$2 AND bucket=ANY($3)",t,
                    s.Id,actual!.Value,unchanged.Select(b=>b.Number).ToArray());
                var copied=await copy.ExecuteNonQueryAsync(ct);
                if(copied!=unchanged.Sum(b=>b.Rows.Count))throw new InvalidDataException("Previous semantic bucket has inconsistent row count.");
                reused+=copied;
            }
            var oldNumbers=unchanged.Select(b=>b.Number).ToHashSet();
            var changed=buckets.Where(b=>!oldNumbers.Contains(b.Number)).ToArray();
            if(changed.Length>0)
            {
                await using var w=await c.BeginBinaryImportAsync($"COPY {table}(snapshot_id,bucket,{columns}) FROM STDIN (FORMAT BINARY)",ct);
                foreach(var bucket in changed)
                foreach(var row in bucket.Rows)
                {
                    await w.StartRowAsync(ct);await w.WriteAsync(s.Id,ct);await w.WriteAsync(bucket.Number,ct);
                    await write(w,row);written++;
                }
                await w.CompleteAsync(ct);
            }
            if(buckets.Count>0)
            {
                await using var w=await c.BeginBinaryImportAsync("COPY snapshot_bucket(snapshot_id,fact_table,bucket,hash,row_count) FROM STDIN (FORMAT BINARY)",ct);
                foreach(var bucket in buckets)
                {
                    await w.StartRowAsync(ct);await w.WriteAsync(s.Id,ct);await w.WriteAsync(table,ct);await w.WriteAsync(bucket.Number,ct);
                    await w.WriteAsync(bucket.Hash,ct);await w.WriteAsync(bucket.Rows.Count,ct);
                }
                await w.CompleteAsync(ct);
            }
        }
        await Persist("document","path,language,sha256,byte_length,encoding",s.Documents,d=>d.Path,async(w,d)=>{
            await w.WriteAsync(d.Path,ct);await w.WriteAsync(d.Language,ct);await w.WriteAsync(d.Sha256,ct);await w.WriteAsync(d.ByteLength,ct);await w.WriteAsync(d.PositionEncoding,ct);});
        await Persist("symbol","key,name,kind,signature",s.Symbols,x=>x.Key,async(w,x)=>{
            await w.WriteAsync(x.Key,ct);await w.WriteAsync(x.DisplayName,ct);await w.WriteAsync(x.Kind,ct);await w.WriteAsync(x.Signature,ct);});
        await Persist("occurrence","symbol_key,path,sl,sc,el,ec,roles",s.Occurrences,o=>o.Path,async(w,o)=>{
            await w.WriteAsync(o.SymbolKey,ct);await w.WriteAsync(o.Path,ct);await w.WriteAsync(o.Range.StartLine,ct);await w.WriteAsync(o.Range.StartColumn,ct);
            await w.WriteAsync(o.Range.EndLine,ct);await w.WriteAsync(o.Range.EndColumn,ct);await w.WriteAsync(o.Roles,ct);});
        await Persist("relationship","source_key,target_key,kind",s.Relationships,r=>r.From,async(w,r)=>{
            await w.WriteAsync(r.From,ct);await w.WriteAsync(r.To,ct);await w.WriteAsync(r.Kind,ct);});
        await Execute(c,t,ct,"UPDATE snapshot SET reused_facts=$2,written_facts=$3 WHERE id=$1",s.Id,reused,written);
        await Execute(c,t,ct,"INSERT INTO current_snapshot VALUES($1,$2) ON CONFLICT(repo_id) DO UPDATE SET snapshot_id=excluded.snapshot_id",s.RepositoryId,s.Id);
        await t.CommitAsync(ct);
    }
    public Task<SnapshotStatus?> StatusAsync(Guid id, CancellationToken ct) => ReadStatusAsync(id, null, ct);
    public Task<SnapshotStatus?> SnapshotAsync(Guid id, Guid snapshotId, CancellationToken ct) => ReadStatusAsync(id, snapshotId, ct);
    private async Task<SnapshotStatus?> ReadStatusAsync(Guid id, Guid? snapshotId, CancellationToken ct)
    {
        await using var c=await dataSource.OpenConnectionAsync(ct);
        await using var cmd=Command(c,"""
            SELECT s.id,s.fingerprint,s.analyzer,s.published_at,
              (SELECT count(*) FROM document WHERE snapshot_id=s.id),
              (SELECT count(*) FROM symbol WHERE snapshot_id=s.id),
              (SELECT count(*) FROM occurrence WHERE snapshot_id=s.id),s.artifact_sha256,s.worktree_manifest->>'Commit',s.worktree_manifest->>'Fingerprint',s.reused_facts,s.written_facts
            FROM snapshot s WHERE s.repo_id=$1 AND s.id=COALESCE($2::uuid,(SELECT snapshot_id FROM current_snapshot WHERE repo_id=$1))
            """,null,id,(object?)snapshotId ?? new TypedNull(NpgsqlTypes.NpgsqlDbType.Uuid));
        await using var r=await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new(r.GetGuid(0),r.GetString(1),r.GetString(2),r.GetDateTime(3),r.GetInt64(4),r.GetInt64(5),r.GetInt64(6),r.GetString(7),r.IsDBNull(8)?null:r.GetString(8),r.IsDBNull(9)?null:r.GetString(9),r.GetInt64(10),r.GetInt64(11)) : null;
    }
    public async Task<WorktreeManifest?> ManifestAsync(Guid id,Guid snapshotId,CancellationToken ct)
    {
        await using var c=await dataSource.OpenConnectionAsync(ct);
        await using var cmd=Command(c,"SELECT worktree_manifest::text FROM snapshot WHERE repo_id=$1 AND id=$2",null,id,snapshotId);
        return await cmd.ExecuteScalarAsync(ct) is string json ? System.Text.Json.JsonSerializer.Deserialize<WorktreeManifest>(json) : null;
    }
    public async Task<IReadOnlyList<DocumentFact>> DocumentsAtAsync(Guid repo, Guid snapshot, int limit, CancellationToken ct)
    {
        await using var c = await dataSource.OpenConnectionAsync(ct);
        await using var cmd = Command(c, """
            SELECT d.path,d.language,d.sha256,d.byte_length,d.encoding FROM document d
            JOIN snapshot s ON d.snapshot_id=s.id
            WHERE s.repo_id=$1 AND s.id=$2 ORDER BY d.path LIMIT $3
            """, null, repo, snapshot, Math.Clamp(limit, 1, 5000));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        List<DocumentFact> result = [];
        while (await r.ReadAsync(ct))
            result.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetString(4)));
        return result;
    }

    public Task<IReadOnlyList<SymbolHit>> FindSymbolsAsync(Guid id,string query,int limit,CancellationToken ct)
        => ReadSymbolsAsync(id,null,query,limit,ct);
    public Task<IReadOnlyList<SymbolHit>> FindSymbolsAtAsync(Guid id,Guid snapshotId,string query,int limit,CancellationToken ct)
        => ReadSymbolsAsync(id,snapshotId,query,limit,ct);
    private async Task<IReadOnlyList<SymbolHit>> ReadSymbolsAsync(Guid id,Guid? snapshotId,string query,int limit,CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query)||query.Length>256) throw new ArgumentException("Query 1–256 characters.");
        await using var c=await dataSource.OpenConnectionAsync(ct);
        await using var cmd=Command(c,"""
            SELECT s.key,s.name,s.kind,s.signature, NOT EXISTS(
              SELECT 1 FROM occurrence o WHERE o.snapshot_id=s.snapshot_id AND o.symbol_key=s.key AND (o.roles & 1)=1)
            FROM symbol s JOIN snapshot sn ON sn.id=s.snapshot_id
            WHERE sn.repo_id=$1 AND sn.id=COALESCE($2::uuid,(SELECT snapshot_id FROM current_snapshot WHERE repo_id=$1))
              AND (strpos(lower(s.name),lower($3))>0 OR strpos(lower(s.key),lower($3))>0)
            ORDER BY (s.name=$3) DESC,s.name,s.key LIMIT $4
            """,null,id,(object?)snapshotId ?? new TypedNull(NpgsqlTypes.NpgsqlDbType.Uuid),query,Math.Clamp(limit,1,100));
        await using var r=await cmd.ExecuteReaderAsync(ct);
        var result=new List<SymbolHit>();
        while(await r.ReadAsync(ct)) result.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetBoolean(4)));
        return result;
    }
    public Task<IReadOnlyList<OccurrenceHit>> FindOccurrencesAsync(Guid id,string key,int limit,CancellationToken ct)
        => ReadOccurrencesAsync(id,null,key,null,limit,ct);
    public Task<IReadOnlyList<OccurrenceHit>> FindOccurrencesAtAsync(Guid id,Guid snapshotId,string key,bool? definitionsOnly,int limit,CancellationToken ct)
        => ReadOccurrencesAsync(id,snapshotId,key,definitionsOnly,limit,ct);
    private async Task<IReadOnlyList<OccurrenceHit>> ReadOccurrencesAsync(Guid id,Guid? snapshotId,string key,bool? definitionsOnly,int limit,CancellationToken ct)
    {
        await using var c=await dataSource.OpenConnectionAsync(ct);
        await using var cmd=Command(c,"""
            SELECT o.path,o.sl,o.sc,o.el,o.ec,o.roles,d.encoding,d.sha256
            FROM occurrence o JOIN snapshot sn ON sn.id=o.snapshot_id
            JOIN document d ON d.snapshot_id=o.snapshot_id AND d.path=o.path
            WHERE sn.repo_id=$1 AND sn.id=COALESCE($2::uuid,(SELECT snapshot_id FROM current_snapshot WHERE repo_id=$1))
              AND o.symbol_key=$3 AND ($4::boolean IS NULL OR ((o.roles & 1)=1)=$4)
            ORDER BY (o.roles & 1) DESC,o.path,o.sl,o.sc,o.el,o.ec,o.roles LIMIT $5
            """,null,id,(object?)snapshotId ?? new TypedNull(NpgsqlTypes.NpgsqlDbType.Uuid),key,(object?)definitionsOnly ?? new TypedNull(NpgsqlTypes.NpgsqlDbType.Boolean),Math.Clamp(limit,1,100));
        await using var r=await cmd.ExecuteReaderAsync(ct);
        var result=new List<OccurrenceHit>();
        while(await r.ReadAsync(ct)) result.Add(new(r.GetString(0),new(r.GetInt32(1),r.GetInt32(2),r.GetInt32(3),r.GetInt32(4)),r.GetInt32(5),r.GetString(6),r.GetString(7)));
        return result;
    }
    public async Task<IReadOnlyList<string>> DefinitionKeysInPathsAsync(Guid repo,Guid snapshot,string[] paths,int limit,CancellationToken ct)
    {
        await using var c=await dataSource.OpenConnectionAsync(ct);
        await using var cmd=Command(c,"""
            SELECT DISTINCT o.symbol_key FROM occurrence o JOIN snapshot s ON s.id=o.snapshot_id
            WHERE s.repo_id=$1 AND s.id=$2 AND o.path=ANY($3) AND (o.roles&1)=1
            ORDER BY o.symbol_key LIMIT $4
            """,null,repo,snapshot,paths,Math.Clamp(limit,1,100));
        await using var reader=await cmd.ExecuteReaderAsync(ct);
        var keys=new List<string>();
        while(await reader.ReadAsync(ct))keys.Add(reader.GetString(0));
        return keys;
    }
    public async Task<IReadOnlyList<RelationshipFact>> RelationshipsAtAsync(Guid repo,Guid snapshot,string key,bool reverse,string[] kinds,int limit,CancellationToken ct)
    {
        await using var c=await dataSource.OpenConnectionAsync(ct);
        await using var cmd=Command(c,"""
            SELECT r.source_key,r.target_key,r.kind FROM relationship r JOIN snapshot s ON s.id=r.snapshot_id
            WHERE s.repo_id=$1 AND s.id=$2 AND (CASE WHEN $4 THEN r.target_key ELSE r.source_key END)=$3
              AND r.kind=ANY($5) ORDER BY r.source_key,r.target_key,r.kind LIMIT $6
            """,null,repo,snapshot,key,reverse,kinds,Math.Clamp(limit,1,100));
        await using var reader=await cmd.ExecuteReaderAsync(ct);
        var rows=new List<RelationshipFact>();
        while(await reader.ReadAsync(ct)) rows.Add(new(reader.GetString(0),reader.GetString(1),reader.GetString(2)));
        return rows;
    }
}
