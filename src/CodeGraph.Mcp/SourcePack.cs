using System.Security.Cryptography;
using CodeGraph.Domain;

namespace CodeGraph.Mcp;

/// <summary>
/// Optional private ranking cache. One replaceable, uncompressed pack per repository.
/// The snapshot ID is followed by exact source bytes in document order. All record
/// sizes and hashes come from the authorized index, never from the cache itself.
/// </summary>
internal sealed class SourcePack(string path, byte[] bytes, bool hit)
{
    private const int HeaderSize = 16;
    private readonly MemoryStream data = new(bytes, writable: !hit) { Position = HeaderSize };
    public bool Hit => hit;
    public Stream? Writer => hit ? null : data;

    private static bool CacheFailure(Exception e) =>
        e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    public static async Task<SourcePack?> OpenAsync(string? directory, string root, Guid repo, Guid snapshot,
        IReadOnlyList<DocumentFact> docs, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(directory) || docs.Count == 0) return null;
        long size = 0;
        foreach (var doc in docs)
        {
            if (doc.ByteLength is < 0 or > SourceSearch.MaxFile) return null;
            size += doc.ByteLength;
            if (size > SourceSearch.ScanBudget) return null;
        }

        string path;
        try
        {
            if (!Path.IsPathFullyQualified(directory)) return null;
            var cache = new DirectoryInfo(directory);
            // Require an explicit, existing private directory outside the registered worktree.
            var source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            for (var dir = cache; dir is not null; dir = dir.Parent)
                if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    string.Equals(Path.TrimEndingDirectorySeparator(dir.FullName), source,
                        StringComparison.OrdinalIgnoreCase)) return null;
            path = Path.Combine(cache.FullName, $"tcg-rank-v1-{repo:N}.pack");
            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return null;
        }
        catch (Exception e) when (CacheFailure(e)) { return null; }

        ct.ThrowIfCancellationRequested();
        var buffer = new byte[HeaderSize + (int)size];
        try
        {
            if (File.Exists(path))
            {
                await using var file = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.Read | FileShare.Delete, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
                if (file.Length == buffer.Length)
                {
                    await file.ReadExactlyAsync(buffer, ct);
                    if (new Guid(buffer.AsSpan(0, HeaderSize)) == snapshot && Matches(buffer, docs, ct))
                        return new(path, buffer, true);
                }
            }
        }
        catch (Exception e) when (CacheFailure(e)) { /* Rebuild from verified local bytes. */ }
        snapshot.TryWriteBytes(buffer);
        return new(path, buffer, false);
    }

    private static bool Matches(byte[] buffer, IReadOnlyList<DocumentFact> docs, CancellationToken ct)
    {
        var offset = HeaderSize;
        foreach (var doc in docs)
        {
            ct.ThrowIfCancellationRequested();
            var size = (int)doc.ByteLength;
            var hash = SHA256.HashData(buffer.AsSpan(offset, size));
            if (!string.Equals(Convert.ToHexString(hash), doc.Sha256, StringComparison.OrdinalIgnoreCase)) return false;
            offset += size;
        }
        return true;
    }

    public async Task<string[]?> ReadForRankingAsync(DocumentFact doc, CancellationToken ct)
    {
        if (!hit) throw new InvalidOperationException();
        using var slice = new MemoryStream(bytes, (int)data.Position, (int)doc.ByteLength, false);
        data.Position += doc.ByteLength;
        return await GraphQueryService.DecodeLines(slice, ct);
    }

    public async Task PublishAsync(CancellationToken ct)
    {
        if (hit || data.Position != bytes.Length) return;
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write,
                Options = FileOptions.Asynchronous, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            await using (var file = new FileStream(temp, options))
                await file.WriteAsync(bytes, ct);
            ct.ThrowIfCancellationRequested();
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (CacheFailure(e)) { /* A read-only directory must not break exploration. */ }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception e) when (CacheFailure(e)) { }
        }
    }
}
