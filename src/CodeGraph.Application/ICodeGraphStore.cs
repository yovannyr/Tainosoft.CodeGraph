using CodeGraph.Domain;
namespace CodeGraph.Application;
public interface ICodeGraphStore
{
    Task MigrateAsync(CancellationToken ct);
    Task<Repository> RegisterAsync(string root, CancellationToken ct);
    Task<Repository> GetRepositoryAsync(Guid id, CancellationToken ct);
    Task PublishAsync(GraphSnapshot snapshot, CancellationToken ct);
    Task PublishIfCurrentAsync(GraphSnapshot snapshot, Guid? expectedCurrent, CancellationToken ct);
    Task<WorktreeManifest?> ManifestAsync(Guid repositoryId, Guid snapshotId, CancellationToken ct);
    Task<IReadOnlyList<DocumentFact>> DocumentsAtAsync(Guid repositoryId, Guid snapshotId, int limit, CancellationToken ct);
    Task<SnapshotStatus?> StatusAsync(Guid repositoryId, CancellationToken ct);
    Task<SnapshotStatus?> SnapshotAsync(Guid repositoryId, Guid snapshotId, CancellationToken ct);
    Task<IReadOnlyList<string>> DefinitionKeysInPathsAsync(Guid repositoryId,Guid snapshotId,string[] paths,int limit,CancellationToken ct);
    Task<IReadOnlyList<RelationshipFact>> RelationshipsAtAsync(Guid repositoryId, Guid snapshotId, string key, bool reverse, string[] kinds, int limit, CancellationToken ct);
    Task<IReadOnlyList<SymbolHit>> FindSymbolsAtAsync(Guid repositoryId, Guid snapshotId, string query, int limit, CancellationToken ct);
    Task<IReadOnlyList<OccurrenceHit>> FindOccurrencesAtAsync(Guid repositoryId, Guid snapshotId, string key, bool? definitionsOnly, int limit, CancellationToken ct);
    Task<IReadOnlyList<SymbolHit>> FindSymbolsAsync(Guid repositoryId, string query, int limit, CancellationToken ct);
    Task<IReadOnlyList<OccurrenceHit>> FindOccurrencesAsync(Guid repositoryId, string key, int limit, CancellationToken ct);
}
