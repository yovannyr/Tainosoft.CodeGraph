using System.Security.Cryptography;
using System.Text;
using CodeGraph.Domain;
using CodeGraph.Indexing.Scip;

namespace CodeGraph.Cli;

internal static class RustLineEndings
{
    private const int MaxBytes = 4 * 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    // Rust normalizes CRLF before parsing. Prove the old raw digest by reversing
    // the checkout conversion. Never normalize the hashes used for publication.
    internal static async Task<bool> VerifyAsync(string root, SnapshotStatus previous, WorktreeManifest old,
        WorktreeManifest current, GraphSnapshot graph, CancellationToken ct)
    {
        if (previous.WorktreeFingerprint != old.Fingerprint || previous.GitCommit != old.Commit
            || previous.ArtifactSha256 != graph.ArtifactSha256 || previous.Analyzer != graph.Analyzer
            || !graph.Analyzer.StartsWith("rust-analyzer ", StringComparison.Ordinal)
            || graph.Documents.Any(d => !d.Path.EndsWith(".rs", StringComparison.Ordinal))
            || old.Files.Count != current.Files.Count) return false;

        var prior = old.Files.ToDictionary(f => f.Path, f => f.Sha256, StringComparer.Ordinal);
        bool changed = false;
        foreach (var file in current.Files)
        {
            ct.ThrowIfCancellationRequested();
            if (!prior.Remove(file.Path, out var original) || original is null || file.Sha256 is null) return false;
            if (original == file.Sha256) continue;
            if (!file.Path.EndsWith(".rs", StringComparison.Ordinal)) return false;
            var path = ScipImporter.SafeSourcePath(root, file.Path);
            var bytes = await ScipImporter.ReadBoundedAsync(path, MaxBytes, ct);
            if (Digest(bytes) != file.Sha256 || !MatchesOpposite(bytes, original)) return false;
            changed = true;
        }
        return changed && prior.Count == 0;
    }

    private static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static bool MatchesOpposite(byte[] bytes, string original)
    {
        string text;
        try { text = StrictUtf8.GetString(bytes); }
        catch (DecoderFallbackException) { return false; }
        if (text.Contains('\0') || !text.Contains('\n')) return false;
        string opposite;
        if (text.Contains('\r'))
        {
            if (text.Replace("\r\n", "").AsSpan().ContainsAny('\r', '\n')) return false;
            opposite = text.Replace("\r\n", "\n");
        }
        else
        {
            if (bytes.Length + text.Count(c => c == '\n') > MaxBytes) return false;
            opposite = text.Replace("\n", "\r\n");
        }
        return Digest(StrictUtf8.GetBytes(opposite)) == original;
    }
}
