namespace CodeGraph.Domain;

public sealed record Repository(Guid Id, string Root);
public sealed record SourceRange(int StartLine, int StartColumn, int EndLine, int EndColumn);
public sealed record DocumentFact(string Path, string Language, string Sha256, long ByteLength, string PositionEncoding);
public sealed record SymbolFact(string Key, string DisplayName, string Kind, string Signature);
public sealed record OccurrenceFact(string SymbolKey, string Path, SourceRange Range, int Roles)
{
    public bool IsDefinition => (Roles & 1) != 0;
}
public sealed record RelationshipFact(string From, string To, string Kind);
public sealed record GraphSnapshot(Guid Id, Guid RepositoryId, string Fingerprint, string Analyzer, string ArtifactSha256,
    IReadOnlyList<DocumentFact> Documents, IReadOnlyList<SymbolFact> Symbols,
    IReadOnlyList<OccurrenceFact> Occurrences, IReadOnlyList<RelationshipFact> Relationships, WorktreeManifest? Manifest = null);
public sealed record SnapshotStatus(Guid SnapshotId, string Fingerprint, string Analyzer, DateTime PublishedAt, long Documents, long Symbols, long Occurrences, string ArtifactSha256 = "", string? GitCommit = null, string? WorktreeFingerprint = null, long ReusedFacts = 0, long WrittenFacts = 0);
public sealed record SymbolHit(string Key, string DisplayName, string Kind, string Signature, bool External);
public sealed record OccurrenceHit(string Path, SourceRange Range, int Roles, string PositionEncoding, string SourceSha256);

public sealed record ManifestFile(string Path, string? Sha256);
public sealed record WorktreeManifest(string Commit, string Fingerprint, IReadOnlyList<ManifestFile> Files);
public sealed record ManifestDiff(IReadOnlyList<string> Added, IReadOnlyList<string> Modified, IReadOnlyList<string> Deleted)
{
    public static ManifestDiff Compare(WorktreeManifest? old, WorktreeManifest current)
    {
        var before=(old?.Files??[]).Where(x=>x.Sha256!=null).ToDictionary(x=>x.Path,x=>x.Sha256,StringComparer.Ordinal);
        var after=current.Files.Where(x=>x.Sha256!=null).ToDictionary(x=>x.Path,x=>x.Sha256,StringComparer.Ordinal);
        return new(after.Keys.Except(before.Keys,StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            after.Keys.Intersect(before.Keys,StringComparer.Ordinal).Where(k=>before[k]!=after[k]).Order(StringComparer.Ordinal).ToArray(),
            before.Keys.Except(after.Keys,StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());
    }
}
