using System.Security.Cryptography;
using System.Text;
using CodeGraph.Domain;
using Google.Protobuf;
using Scip;
using ScipIndex = Scip.Index;

namespace CodeGraph.Indexing.Scip;

public static class ScipImporter
{
    private static readonly HashSet<string> Exclude = new(StringComparer.OrdinalIgnoreCase)
        { ".git", "bin", "obj", "target", "node_modules", ".vs" };

    public static async Task<GraphSnapshot> ImportAsync(Repository repository, string artifact, CancellationToken ct = default, IReadOnlySet<string>? allowedPaths = null)
    {
        var bytes = await ReadBoundedAsync(artifact,128*1024*1024,ct);
        ScipIndex index;
        try{index=ScipIndex.Parser.ParseFrom(bytes);}
        catch(InvalidProtocolBufferException e){throw new InvalidDataException("Malformed SCIP protobuf.",e);}
        if(index.Documents.Count>100000||index.ExternalSymbols.Count>1000000)
            throw new InvalidDataException("SCIP artifact exceeds document/symbol limits.");
        if (index.Metadata is null || index.Metadata.ProjectRoot.Length == 0)
            throw new InvalidDataException("Missing SCIP metadata/project root.");
        if (!Uri.TryCreate(index.Metadata.ProjectRoot, UriKind.Absolute, out var sourceRoot) || !sourceRoot.IsFile ||
            !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceRoot.LocalPath)), repository.Root,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidDataException("Artifact must be generated for the registered worktree.");
        var docs = new List<DocumentFact>();
        var symbols = new Dictionary<string, SymbolFact>(StringComparer.Ordinal);
        var occurrences = new HashSet<OccurrenceFact>();
        var relationships = new HashSet<RelationshipFact>();
        string Key(string raw, string path)
        {
            var key=raw.StartsWith("local ",StringComparison.Ordinal)?$"{path.Length}:{path}:{raw}":raw;
            // Composite PostgreSQL B-tree keys include two symbol keys or a key and path.
            if(Encoding.UTF8.GetByteCount(key)>1024||key.Contains('\0'))throw new InvalidDataException("SCIP symbol key exceeds storage constraints.");
            return key;
        }
        void Ensure(string key) { if (!symbols.ContainsKey(key)) symbols.Add(key, new(key, key, "", "")); }
        void CheckFactLimits()
        {
            ct.ThrowIfCancellationRequested();
            if(symbols.Count>1000000||occurrences.Count>2000000||relationships.Count>2000000)
                throw new InvalidDataException("SCIP artifact exceeds semantic fact limits.");
        }
        void AddSymbol(SymbolInformation info, string path)
        {
            CheckFactLimits();
            if (string.IsNullOrWhiteSpace(info.Symbol)) return;
            var key = Key(info.Symbol, path);
            var display=string.IsNullOrEmpty(info.DisplayName)?info.Symbol:info.DisplayName;
            var signature=info.SignatureDocumentation?.Text??"";
            if(Encoding.UTF8.GetByteCount(display)>4096||Encoding.UTF8.GetByteCount(signature)>65536||display.Contains('\0')||signature.Contains('\0'))
                throw new InvalidDataException("SCIP symbol metadata exceeds storage limits.");
            symbols[key]=new(key,display,info.Kind.ToString(),signature);
            foreach (var r in info.Relationships)
            {
                CheckFactLimits();
                if (string.IsNullOrWhiteSpace(r.Symbol)) continue;
                var target = Key(r.Symbol, path);
                Ensure(target);
                if (r.IsImplementation) relationships.Add(new(key, target, "IMPLEMENTS"));
                if (r.IsReference) relationships.Add(new(key, target, "RELATED_REFERENCE"));
                if (r.IsTypeDefinition) relationships.Add(new(key, target, "TYPE_DEFINITION"));
                if (r.IsDefinition) relationships.Add(new(key, target, "RELATED_DEFINITION"));
            }
        }
        foreach (var external in index.ExternalSymbols) AddSymbol(external, "");
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var doc in index.Documents)
        {
            ct.ThrowIfCancellationRequested();
            // Both native Windows indexers emit backslashes. Git manifests use '/'.
            if (OperatingSystem.IsWindows() && index.Metadata.ToolInfo?.Name is "scip-dotnet" or "rust-analyzer")
                doc.RelativePath = doc.RelativePath.Replace('\\', '/');
            var parts = doc.RelativePath.Split('/');
            if (parts.Any(Exclude.Contains)) continue;
            var rust=doc.RelativePath.EndsWith(".rs",StringComparison.OrdinalIgnoreCase);
            if (!rust && !doc.RelativePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) continue;
            if(rust && doc.PositionEncoding==PositionEncoding.UnspecifiedPositionEncoding)
                throw new InvalidDataException("Rust SCIP must explicitly identify position encoding.");
            if (allowedPaths is not null && !allowedPaths.Contains(doc.RelativePath)) continue;
            var full = SafeSourcePath(repository.Root, doc.RelativePath);
            if (!paths.Add(doc.RelativePath)) throw new InvalidDataException("Duplicate document.");
            var source = await ReadBoundedAsync(full,4*1024*1024,ct);
            using var reader = new StreamReader(new MemoryStream(source), new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
            var sourceText = await reader.ReadToEndAsync(ct);
            if (!string.IsNullOrEmpty(doc.Text) && !string.Equals(doc.Text, sourceText, StringComparison.Ordinal))
                throw new InvalidDataException("SCIP document text differs from the current source.");
            // Older scip-dotnet omits position_encoding; C# Roslyn columns are UTF-16.
            var encoding = doc.PositionEncoding == PositionEncoding.UnspecifiedPositionEncoding
                ? PositionEncoding.Utf16CodeUnitOffsetFromLineStart : doc.PositionEncoding;
            var lines = sourceText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            if(Encoding.UTF8.GetByteCount(doc.Language)>128||doc.Language.Contains('\0'))throw new InvalidDataException("Invalid document language metadata.");
            docs.Add(new(doc.RelativePath, doc.Language, Hash(source), source.LongLength, PositionEncoding.Utf16CodeUnitOffsetFromLineStart.ToString()));
            foreach (var sym in doc.Symbols) AddSymbol(sym, doc.RelativePath);
            foreach (var occ in doc.Occurrences)
            {
                CheckFactLimits();
                if (string.IsNullOrWhiteSpace(occ.Symbol)) continue;
                var key = Key(occ.Symbol, doc.RelativePath);
                Ensure(key);
                occurrences.Add(new(key, doc.RelativePath, NormalizeRange(DecodeRange(occ), lines, encoding), occ.SymbolRoles));
            }
        }
        CheckFactLimits();
        if (docs.Count == 0) throw new InvalidDataException("No supported C# or Rust documents indexed.");
        // This fingerprint represents imported documents, not Git/configuration freshness (SPEC-04).
        var fingerprint = Hash(Encoding.UTF8.GetBytes(string.Join("\n", docs.OrderBy(d => d.Path, StringComparer.Ordinal).Select(d => d.Path + "\0" + d.Sha256))));
        var analyzer=$"{index.Metadata.ToolInfo?.Name} {index.Metadata.ToolInfo?.Version}".Trim();
        if(Encoding.UTF8.GetByteCount(analyzer)>1024||analyzer.Contains('\0'))throw new InvalidDataException("Invalid analyzer metadata.");
        return new(Guid.NewGuid(), repository.Id, fingerprint,
            analyzer, Hash(bytes),
            docs, symbols.Values.ToArray(), occurrences.ToArray(), relationships.ToArray());
    }
    public static async Task<byte[]> ReadBoundedAsync(string path,int maximum,CancellationToken ct)
    {
        await using var stream=File.OpenRead(path);
        var length=stream.Length;
        if(length>maximum)throw new InvalidDataException("SCIP input exceeds byte limit.");
        using var buffer=new MemoryStream((int)length);
        var chunk=new byte[8192];int count;
        while((count=await stream.ReadAsync(chunk,ct))>0)
        {
            if(buffer.Length+count>maximum)throw new InvalidDataException("SCIP input exceeds byte limit.");
            buffer.Write(chunk,0,count);
        }
        return buffer.ToArray();
    }
    public static string SafeSourcePath(string root, string path)
    {
        if (string.IsNullOrWhiteSpace(path) || Encoding.UTF8.GetByteCount(path)>1024 || path.Contains('\0') || Path.IsPathRooted(path) || path.Contains('\\') || path.Contains(':') ||
            path.Split('/').Any(s => s is "" or "." or ".." || Exclude.Contains(s)))
            throw new InvalidDataException("Invalid relative source path.");
        var current = Path.GetFullPath(root);
        // Reject links/reparse points in the source path; do not follow links outside the root.
        for (var directory = new DirectoryInfo(current); directory is not null; directory = directory.Parent)
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Linked repository root.");
        foreach (var component in path.Split('/'))
        {
            current = Path.Combine(current, component);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Linked source path.");
        }
        if (!File.Exists(current)) throw new FileNotFoundException("Source not found.");
        return current;
    }
    public static SourceRange DecodeRange(Occurrence occ)
    {
        SourceRange range;
        if (occ.SingleLineRange is { } single) range = new(single.Line, single.StartCharacter, single.Line, single.EndCharacter);
        else if (occ.MultiLineRange is { } multi) range = new(multi.StartLine, multi.StartCharacter, multi.EndLine, multi.EndCharacter);
#pragma warning disable CS0612, CS0618
        else range = occ.Range.Count switch { 3 => new(occ.Range[0], occ.Range[1], occ.Range[0], occ.Range[2]),
            4 => new(occ.Range[0], occ.Range[1], occ.Range[2], occ.Range[3]), _ => throw new InvalidDataException("Invalid SCIP range.") };
#pragma warning restore CS0612, CS0618
        if (range.StartLine < 0 || range.StartColumn < 0 || range.EndLine < range.StartLine ||
            range.EndColumn < 0 || range.EndLine == range.StartLine && range.EndColumn < range.StartColumn)
            throw new InvalidDataException("Inverted or negative SCIP range.");
        return range;
    }
    public static SourceRange NormalizeRange(SourceRange range, IReadOnlyList<string> lines, PositionEncoding encoding)
    {
        if (range.StartLine < 0 || range.EndLine >= lines.Count || range.EndLine < range.StartLine ||
            range.StartColumn < 0 || range.EndColumn < 0)
            throw new InvalidDataException("SCIP range is outside the source document.");
        int ToUtf16(string line, int offset)
        {
            if (encoding is not (PositionEncoding.Utf8CodeUnitOffsetFromLineStart or PositionEncoding.Utf16CodeUnitOffsetFromLineStart or PositionEncoding.Utf32CodeUnitOffsetFromLineStart))
                throw new InvalidDataException("Unsupported SCIP position encoding.");
            if (encoding == PositionEncoding.Utf16CodeUnitOffsetFromLineStart)
            {
                if (offset > line.Length || offset > 0 && offset < line.Length && char.IsHighSurrogate(line[offset - 1]) && char.IsLowSurrogate(line[offset]))
                    throw new InvalidDataException("SCIP column is outside the line or splits a Unicode scalar.");
                return offset;
            }
            int units = 0, utf16 = 0;
            foreach (var rune in line.EnumerateRunes())
            {
                if (offset == units) return utf16;
                units += encoding switch
                {
                    PositionEncoding.Utf8CodeUnitOffsetFromLineStart => rune.Utf8SequenceLength,
                    PositionEncoding.Utf32CodeUnitOffsetFromLineStart => 1,
                    _ => rune.Utf16SequenceLength
                };
                utf16 += rune.Utf16SequenceLength;
                if (units > offset) throw new InvalidDataException("SCIP range splits a Unicode scalar.");
            }
            if (units == offset) return utf16;
            throw new InvalidDataException("SCIP column is outside the source line.");
        }
        var start = ToUtf16(lines[range.StartLine], range.StartColumn);
        var end = ToUtf16(lines[range.EndLine], range.EndColumn);
        if (range.StartLine == range.EndLine && end < start) throw new InvalidDataException("Inverted SCIP range.");
        return new(range.StartLine, start, range.EndLine, end);
    }
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
