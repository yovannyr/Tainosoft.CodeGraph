using System.Data.Common;
using System.Text.Json;
using CodeGraph.Application;
using CodeGraph.Domain;
using global::Turso.Data.Sqlite;

namespace CodeGraph.Storage.Turso;

public sealed class TursoGraphStore : ICodeGraphStore
{
    private readonly string file;
    private readonly string connection;

    public TursoGraphStore(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.Replace('\\','/').StartsWith("//", StringComparison.Ordinal)
            || Path.EndsInDirectorySeparator(path))
            throw new ArgumentException("TCG_TURSO_PATH must be an absolute local file path.");
        file = Path.GetFullPath(path);
        connection = new DbConnectionStringBuilder { ["Data Source"] = file, ["Pooling"] = false }.ConnectionString;
    }

    // One local engine at a time, including across CLI, stdio and HTTP processes.
    private async Task<FileStream> LockAsync(CancellationToken ct)
    {
        var started = Environment.TickCount64;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try { return new FileStream(file + ".tcg.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (Environment.TickCount64 - started < 30000) { await Task.Delay(25, ct); }
        }
    }

    private async Task<T> Run<T>(CancellationToken ct, Func<Session,T> run, bool write = false, bool create = false)
    {
        using var lease = await LockAsync(ct);
        if (!create && !File.Exists(file)) throw new InvalidOperationException("Run migrate first.");
        using var db = new SqliteConnection(connection);
        await db.OpenAsync(ct);
        using var tx = write ? db.BeginTransaction() : null;
        var result = run(new Session(db, tx, ct));
        ct.ThrowIfCancellationRequested();
        tx?.Commit();
        return result;
    }

    private sealed class Session(DbConnection db, DbTransaction? tx, CancellationToken ct)
    {
        public DbCommand Command(string sql, params object[] values)
        {
            ct.ThrowIfCancellationRequested();
            var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            for (int i = 0; i < values.Length; i++)
            {
                var p = cmd.CreateParameter();
                p.ParameterName = "$p" + i;
                p.Value = values[i];
                cmd.Parameters.Add(p);
            }
            return cmd;
        }

        public int Execute(string sql, params object[] values)
        {
            using var cmd = Command(sql, values);
            return cmd.ExecuteNonQuery();
        }

        public string? Scalar(string sql, params object[] values)
        {
            using var cmd = Command(sql, values);
            return cmd.ExecuteScalar() as string;
        }

        public IReadOnlyList<T> Query<T>(string sql, Func<DbDataReader,T> read, params object[] values)
        {
            using var cmd = Command(sql, values);
            using var reader = cmd.ExecuteReader();
            List<T> rows = [];
            while (reader.Read())
            {
                ct.ThrowIfCancellationRequested();
                rows.Add(read(reader));
            }
            return rows;
        }
    }

    public Task MigrateAsync(CancellationToken ct) => Run(ct, db =>
    {
        db.Execute("CREATE TABLE IF NOT EXISTS tcg_repo(id TEXT PRIMARY KEY,root TEXT UNIQUE,head TEXT)");
        db.Execute("CREATE TABLE IF NOT EXISTS tcg_snapshot(id TEXT PRIMARY KEY,repo TEXT,info TEXT,manifest TEXT)");
        db.Execute("CREATE TABLE IF NOT EXISTS tcg_bucket(sid TEXT,family TEXT,b INTEGER,digest TEXT,PRIMARY KEY(sid,family,b))");
        db.Execute("CREATE TABLE IF NOT EXISTS tcg_doc(sid TEXT,b INTEGER,path TEXT,lang TEXT,sha TEXT,size INTEGER,encoding TEXT,PRIMARY KEY(sid,path))");
        db.Execute("CREATE TABLE IF NOT EXISTS tcg_sym(sid TEXT,b INTEGER,k TEXT,name TEXT,kind TEXT,sig TEXT,fold_name TEXT,fold_key TEXT,PRIMARY KEY(sid,k))");
        db.Execute("CREATE TABLE IF NOT EXISTS tcg_occ(sid TEXT,b INTEGER,k TEXT,path TEXT,sl INTEGER,sc INTEGER,el INTEGER,ec INTEGER,roles INTEGER,PRIMARY KEY(sid,k,path,sl,sc,el,ec,roles))");
        db.Execute("CREATE TABLE IF NOT EXISTS tcg_rel(sid TEXT,b INTEGER,src TEXT,dst TEXT,kind TEXT,PRIMARY KEY(sid,src,dst,kind))");
        db.Execute("CREATE INDEX IF NOT EXISTS tcg_reverse ON tcg_rel(sid,dst)");
        db.Execute("CREATE INDEX IF NOT EXISTS tcg_paths ON tcg_occ(sid,path)");
        foreach (var table in new[]{"tcg_doc","tcg_sym","tcg_occ","tcg_rel"})
            db.Execute($"CREATE INDEX IF NOT EXISTS {table}_bucket ON {table}(sid,b)");
        return true;
    }, write:true, create:true);

    public Task<Repository> RegisterAsync(string root, CancellationToken ct) => Run(ct, db =>
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
        var id = db.Scalar("SELECT id FROM tcg_repo WHERE root=$p0", root);
        if (id == null)
        {
            id = Guid.NewGuid().ToString();
            db.Execute("INSERT INTO tcg_repo(id,root) VALUES($p0,$p1)", id, root);
        }
        return new Repository(Guid.Parse(id), root);
    }, write:true);

    public Task<Repository> GetRepositoryAsync(Guid id, CancellationToken ct) => Run(ct, db =>
        new Repository(id, db.Scalar("SELECT root FROM tcg_repo WHERE id=$p0", id.ToString())
            ?? throw new KeyNotFoundException("Unknown repository.")));

    private static string? Resolve(Session db, Guid repo, Guid? snapshot) => snapshot.HasValue
        ? db.Scalar("SELECT id FROM tcg_snapshot WHERE repo=$p0 AND id=$p1", repo.ToString(), snapshot.ToString()!)
        : db.Scalar("SELECT head FROM tcg_repo WHERE id=$p0", repo.ToString());

    public Task PublishAsync(GraphSnapshot snapshot, CancellationToken ct) => Publish(snapshot, false, null, ct);
    public Task PublishIfCurrentAsync(GraphSnapshot snapshot, Guid? expectedCurrent, CancellationToken ct)
        => Publish(snapshot, true, expectedCurrent, ct);

    private Task Publish(GraphSnapshot s, bool compare, Guid? expected, CancellationToken ct) => Run(ct, db =>
    {
        string repo = s.RepositoryId.ToString(), sid = s.Id.ToString();
        if (db.Scalar("SELECT id FROM tcg_repo WHERE id=$p0", repo) == null)
            throw new KeyNotFoundException("Unknown repository.");
        var parent = Resolve(db, s.RepositoryId, null);
        if (compare && parent != expected?.ToString())
            throw new InvalidOperationException("Concurrent publication detected; refresh again.");

        var paths = s.Documents.Select(x => x.Path).ToHashSet(StringComparer.Ordinal);
        var keys = s.Symbols.Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        if (s.Occurrences.Any(o => !paths.Contains(o.Path) || !keys.Contains(o.SymbolKey))
            || s.Relationships.Any(r => !keys.Contains(r.From) || !keys.Contains(r.To)))
            throw new InvalidDataException("Dangling graph fact.");

        var previous = db.Query("SELECT family,b,digest FROM tcg_bucket WHERE sid=$p0",
            r => (r.GetString(0),r.GetInt32(1),r.GetString(2)), parent ?? "").ToHashSet();
        long reused = 0, written = 0;
        // Only internal table/column names reach SQL. All graph values are bound.
        void Persist<T>(string table, string columns, IEnumerable<T> rows, Func<T,string> key, Func<T,object[]> values)
        {
            var count = columns.Split(',').Length;
            var parameters = string.Join(",", Enumerable.Range(0,count+2).Select(i => "$p"+i));
            using var insert = db.Command($"INSERT INTO {table}(sid,b,{columns}) VALUES({parameters})",
                Enumerable.Repeat<object>(0,count+2).ToArray());
            insert.Parameters[0].Value = sid;
            foreach (var bucket in FactBuckets.Create(rows,key,ct))
            {
                db.Execute("INSERT INTO tcg_bucket VALUES($p0,$p1,$p2,$p3)",sid,table,bucket.Number,bucket.Hash);
                if (previous.Contains((table,bucket.Number,bucket.Hash)))
                {
                    var copied = db.Execute($"INSERT INTO {table}(sid,b,{columns}) SELECT $p0,b,{columns} FROM {table} WHERE sid=$p1 AND b=$p2",
                        sid,parent!,bucket.Number);
                    if (copied != bucket.Rows.Count) throw new InvalidDataException("Inconsistent semantic bucket.");
                    reused += copied;
                    continue;
                }
                insert.Parameters[1].Value = bucket.Number;
                foreach (var row in bucket.Rows)
                {
                    ct.ThrowIfCancellationRequested();
                    var fields = values(row);
                    for (int i=0; i<count; i++) insert.Parameters[i+2].Value = fields[i];
                    insert.ExecuteNonQuery();
                    written++;
                }
            }
        }

        Persist("tcg_doc","path,lang,sha,size,encoding",s.Documents,x=>x.Path,x=>[x.Path,x.Language,x.Sha256,x.ByteLength,x.PositionEncoding]);
        Persist("tcg_sym","k,name,kind,sig,fold_name,fold_key",s.Symbols,x=>x.Key,x=>[x.Key,x.DisplayName,x.Kind,x.Signature,x.DisplayName.ToUpperInvariant(),x.Key.ToUpperInvariant()]);
        Persist("tcg_occ","k,path,sl,sc,el,ec,roles",s.Occurrences,x=>x.Path,x=>[x.SymbolKey,x.Path,x.Range.StartLine,x.Range.StartColumn,x.Range.EndLine,x.Range.EndColumn,x.Roles]);
        Persist("tcg_rel","src,dst,kind",s.Relationships,x=>x.From,x=>[x.From,x.To,x.Kind]);
        var status = new SnapshotStatus(s.Id,s.Fingerprint,s.Analyzer,DateTime.UtcNow,s.Documents.Count,s.Symbols.Count,
            s.Occurrences.Count,s.ArtifactSha256,s.Manifest?.Commit,s.Manifest?.Fingerprint,reused,written);
        db.Execute("INSERT INTO tcg_snapshot VALUES($p0,$p1,$p2,$p3)",sid,repo,JsonSerializer.Serialize(status),JsonSerializer.Serialize(s.Manifest));
        return db.Execute("UPDATE tcg_repo SET head=$p0 WHERE id=$p1",sid,repo);
    }, write:true);

    public Task<WorktreeManifest?> ManifestAsync(Guid repo, Guid snapshot, CancellationToken ct) => Run(ct, db =>
        JsonSerializer.Deserialize<WorktreeManifest>(db.Scalar("SELECT manifest FROM tcg_snapshot WHERE repo=$p0 AND id=$p1",
            repo.ToString(),snapshot.ToString()) ?? "null"));

    public Task<SnapshotStatus?> StatusAsync(Guid repo, CancellationToken ct) => Status(repo,null,ct);
    public Task<SnapshotStatus?> SnapshotAsync(Guid repo, Guid snapshot, CancellationToken ct) => Status(repo,snapshot,ct);
    private Task<SnapshotStatus?> Status(Guid repo, Guid? snapshot, CancellationToken ct) => Run(ct, db =>
        JsonSerializer.Deserialize<SnapshotStatus>(db.Scalar("SELECT info FROM tcg_snapshot WHERE repo=$p0 AND id=$p1",
            repo.ToString(),Resolve(db,repo,snapshot) ?? "") ?? "null"));

    private Task<IReadOnlyList<T>> Read<T>(Guid repo, Guid? snapshot, CancellationToken ct, Func<Session,string,IReadOnlyList<T>> query)
        => Run<IReadOnlyList<T>>(ct, db => Resolve(db,repo,snapshot) is string sid ? query(db,sid) : []);

    public Task<IReadOnlyList<DocumentFact>> DocumentsAtAsync(Guid repo, Guid snapshot, int limit, CancellationToken ct)
        => Read(repo, snapshot, ct, (db, sid) => db.Query(
            "SELECT path,lang,sha,size,encoding FROM tcg_doc WHERE sid=$p0 ORDER BY path LIMIT $p1",
            r => new DocumentFact(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetString(4)),
            sid, Math.Clamp(limit, 1, 5000)));

    public Task<IReadOnlyList<SymbolHit>> FindSymbolsAsync(Guid repo,string query,int limit,CancellationToken ct)
        => Symbols(repo,null,query,limit,ct);
    public Task<IReadOnlyList<SymbolHit>> FindSymbolsAtAsync(Guid repo,Guid snapshot,string query,int limit,CancellationToken ct)
        => Symbols(repo,snapshot,query,limit,ct);
    private Task<IReadOnlyList<SymbolHit>> Symbols(Guid repo,Guid? snapshot,string query,int limit,CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Length>256) throw new ArgumentException("Query 1–256 characters.");
        return Read(repo,snapshot,ct,(db,sid) => db.Query("""
            SELECT k,name,kind,sig FROM tcg_sym WHERE sid=$p0 AND
              (instr(fold_name,$p3)>0 OR instr(fold_key,$p3)>0)
            ORDER BY (name=$p1) DESC,name,k LIMIT $p2
            """, r => new SymbolFact(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3)),sid,query,Math.Clamp(limit,1,100),query.ToUpperInvariant())
            .Select(x => new SymbolHit(x.Key,x.DisplayName,x.Kind,x.Signature,
                db.Scalar("SELECT k FROM tcg_occ WHERE sid=$p0 AND k=$p1 AND (roles & 1)=1 LIMIT 1",sid,x.Key)==null)).ToArray());
    }

    public Task<IReadOnlyList<OccurrenceHit>> FindOccurrencesAsync(Guid repo,string key,int limit,CancellationToken ct)
        => Occurrences(repo,null,key,null,limit,ct);
    public Task<IReadOnlyList<OccurrenceHit>> FindOccurrencesAtAsync(Guid repo,Guid snapshot,string key,bool? definitionsOnly,int limit,CancellationToken ct)
        => Occurrences(repo,snapshot,key,definitionsOnly,limit,ct);
    private Task<IReadOnlyList<OccurrenceHit>> Occurrences(Guid repo,Guid? snapshot,string key,bool? definitions,int limit,CancellationToken ct)
        => Read(repo,snapshot,ct,(db,sid) => db.Query("""
            SELECT o.path,sl,sc,el,ec,roles,d.encoding,d.sha FROM tcg_occ o
            JOIN tcg_doc d ON d.sid=o.sid AND d.path=o.path
            WHERE o.sid=$p0 AND o.k=$p1 AND ($p2=-1 OR (roles & 1)=$p2)
            ORDER BY (roles & 1) DESC,o.path,sl,sc,el,ec,roles LIMIT $p3
            """, r => new OccurrenceHit(r.GetString(0),new(r.GetInt32(1),r.GetInt32(2),r.GetInt32(3),r.GetInt32(4)),
                r.GetInt32(5),r.GetString(6),r.GetString(7)),sid,key,definitions is null ? -1 : definitions.Value ? 1 : 0,Math.Clamp(limit,1,100)));

    private static string Slots(int start,int count) => string.Join(",",Enumerable.Range(start,count).Select(i=>"$p"+i));

    public Task<IReadOnlyList<string>> DefinitionKeysInPathsAsync(Guid repo,Guid snapshot,string[] paths,int limit,CancellationToken ct)
        => paths.Length==0 ? Task.FromResult<IReadOnlyList<string>>([]) : Read(repo,snapshot,ct,(db,sid) =>
            db.Query($"SELECT DISTINCT k FROM tcg_occ WHERE sid=$p0 AND (roles & 1)=1 AND path IN ({Slots(2,paths.Length)}) ORDER BY k LIMIT $p1",
                r=>r.GetString(0),[sid,Math.Clamp(limit,1,100),..paths]));

    public Task<IReadOnlyList<RelationshipFact>> RelationshipsAtAsync(Guid repo,Guid snapshot,string key,bool reverse,string[] kinds,int limit,CancellationToken ct)
        => kinds.Length==0 ? Task.FromResult<IReadOnlyList<RelationshipFact>>([]) : Read(repo,snapshot,ct,(db,sid) =>
            db.Query($"SELECT src,dst,kind FROM tcg_rel WHERE sid=$p0 AND {(reverse?"dst":"src")}=$p1 AND kind IN ({Slots(3,kinds.Length)}) ORDER BY src,dst,kind LIMIT $p2",
                r=>new RelationshipFact(r.GetString(0),r.GetString(1),r.GetString(2)),[sid,key,Math.Clamp(limit,1,100),..kinds]));
}
