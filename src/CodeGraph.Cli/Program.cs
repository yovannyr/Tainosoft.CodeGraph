using System.Text.Json;
using CodeGraph.Indexing.Scip;
using CodeGraph.Cli;
using CodeGraph.Storage;

static void Print(object? value) => Console.WriteLine(JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
if (args.Length == 0 || args[0] is "-h" or "--help")
{
    Console.WriteLine("tcg verify-artifact --path <root> --scip <file> --expect <json> [--require-analyzer <name/version>] [--require-artifact-sha256 <hash>] [--require-commit <sha>] | migrate | repo add --path <root> | index --repo <uuid> --scip <file> [--roslyn-manifest <json>] | sync --repo <uuid> --scip <file> [--roslyn-manifest <json>] | freshness --repo <uuid> | status --repo <uuid> | symbols --repo <uuid> --query <text> | references --repo <uuid> --symbol <key>");
    Console.WriteLine("sync accepts --verify-rust-line-endings for regenerated, identical rust-analyzer SCIP after verified LF/CRLF changes only.");
    return 0;
}
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
var ct = cts.Token;
string Get(string option)
{
    var i = Array.IndexOf(args, option);
    if (i < 0 || i + 1 >= args.Length) throw new ArgumentException($"Missing {option}");
    return args[i+1];
}
Guid RepositoryId() => Guid.Parse(Get("--repo"));
try
{
    var verifyRustLineEndings = args.Contains("--verify-rust-line-endings");
    if (verifyRustLineEndings && (args[0] != "sync" || args.Contains("--roslyn-manifest")))
        throw new ArgumentException("--verify-rust-line-endings requires sync without Roslyn enrichment.");
    if(args[0]=="verify-artifact")
    {
        var root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(Get("--path")));
        var manifest=await WorktreeRefresh.CaptureAsync(root,ct);
        var paths=manifest.Files.Where(f=>f.Sha256!=null).Select(f=>f.Path).ToHashSet(StringComparer.Ordinal);
        var graph=await ScipImporter.ImportAsync(new CodeGraph.Domain.Repository(Guid.NewGuid(),root),Get("--scip"),ct,paths);
        var expectedFile=Get("--expect");
        var expectedBytes=await ScipImporter.ReadBoundedAsync(expectedFile,1024*1024,ct);
        var groups=JsonSerializer.Deserialize<ExpectedSymbolGroup[]>(expectedBytes,new JsonSerializerOptions{PropertyNameCaseInsensitive=true})
            ??throw new InvalidDataException("Missing expected facts.");
        var evidence=ArtifactVerifier.Verify(graph,groups);
        var after=await WorktreeRefresh.CaptureAsync(root,ct);
        if(manifest.Fingerprint!=after.Fingerprint)throw new InvalidOperationException("Worktree changed during verification.");
        var identity=ArtifactVerifier.VerifyIdentity(graph,manifest.Commit,
            args.Contains("--require-analyzer")?Get("--require-analyzer"):null,
            args.Contains("--require-artifact-sha256")?Get("--require-artifact-sha256"):null,
            args.Contains("--require-commit")?Get("--require-commit"):null);
        var passed=evidence.All(x=>x.Passed)&&identity.Count==0;
        var expectationSha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(expectedBytes)).ToLowerInvariant();
        Print(new{passed,graph.Analyzer,graph.ArtifactSha256,manifest.Commit,manifest.Fingerprint,expectationSha256,identityErrors=identity,groups=evidence,warning="Declared facts and optional identity pins only; metadata is not proof of generator provenance."});
        return passed?0:2;
    }
    await using var storage = GraphStorage.Open();
    var store = storage.Store;
    switch (args[0])
    {
        case "migrate": await store.MigrateAsync(ct); Print(new { status = "ok" }); break;
        case "repo" when args.Length > 1 && args[1] == "add":
            var repo = await store.RegisterAsync(Get("--path"), ct); Print(new { repo.Id }); break;
        case "index":
        case "sync":
            var registered = await store.GetRepositoryAsync(RepositoryId(),ct);
            Print(await WorktreeRefresh.RunAsync(store, registered, Get("--scip"),ct,args.Contains("--roslyn-manifest")?Get("--roslyn-manifest"):null,verifyRustLineEndings)); break;
        case "freshness":
            var repoForCheck=await store.GetRepositoryAsync(RepositoryId(),ct);
            var current=await store.StatusAsync(repoForCheck.Id,ct);
            var live=await WorktreeRefresh.CaptureAsync(repoForCheck.Root,ct);
            Print(new { status=current?.WorktreeFingerprint==live.Fingerprint?"matching_manifest":"stale_or_unverified", indexed=current, live.Commit, live.Fingerprint, changes=CodeGraph.Domain.ManifestDiff.Compare(current is null?null:await store.ManifestAsync(repoForCheck.Id,current.SnapshotId,ct),live) }); break;
        case "status":
            Print(await store.StatusAsync(RepositoryId(),ct) ?? throw new InvalidOperationException("No published index.")); break;
        case "symbols": Print(await store.FindSymbolsAsync(RepositoryId(),Get("--query"),20,ct)); break;
        case "references": Print(await store.FindOccurrencesAsync(RepositoryId(),Get("--symbol"),100,ct)); break;
        default: throw new ArgumentException("Unknown command. Run --help.");
    }
    return 0;
}
catch (OperationCanceledException) { Console.Error.WriteLine("Cancelled."); return 130; }
catch (Exception e) { Console.Error.WriteLine($"TCG error ({e.GetType().Name}): {e.Message}"); return 1; }
