using CodeGraph.Domain;
namespace CodeGraph.Indexing.Scip;

public sealed record ExpectedOccurrence(string Path,SourceRange Range,bool Definition);
public sealed record ExpectedSymbolGroup(string Name,ExpectedOccurrence[] Occurrences);
public sealed record ArtifactVerification(string Name,bool Passed,string? SymbolKey,string? Error,IReadOnlyList<OccurrenceFact>? Observed = null);

/// <summary>Compare independently specified source positions with semantic symbol identity.</summary>
public static class ArtifactVerifier
{
    public static IReadOnlyList<string> VerifyIdentity(GraphSnapshot graph,string commit,string? analyzer,string? artifactSha256,string? expectedCommit)
    {
        var errors=new List<string>();
        if(analyzer is not null&&(string.IsNullOrWhiteSpace(analyzer)||!string.Equals(graph.Analyzer,analyzer,StringComparison.Ordinal)))
            errors.Add("Analyzer name/version mismatch.");
        if(artifactSha256 is not null&&(!IsHex(artifactSha256,64)||!string.Equals(graph.ArtifactSha256,artifactSha256,StringComparison.OrdinalIgnoreCase)))
            errors.Add("Artifact SHA-256 mismatch.");
        if(expectedCommit is not null&&(!(IsHex(expectedCommit,40)||IsHex(expectedCommit,64))||!string.Equals(commit,expectedCommit,StringComparison.OrdinalIgnoreCase)))
            errors.Add("Git commit mismatch.");
        return errors;
    }

    private static bool IsHex(string value,int length)=>value.Length==length&&value.All(Uri.IsHexDigit);

    public static IReadOnlyList<ArtifactVerification> Verify(GraphSnapshot graph,IReadOnlyList<ExpectedSymbolGroup> groups)
    {
        if(groups.Count is <1 or >1000)throw new InvalidDataException("Supply 1–1000 expected symbol groups.");
        var lookup=graph.Occurrences.ToLookup(o=>(o.Path,o.Range,o.IsDefinition));
        var used=new HashSet<string>(StringComparer.Ordinal);
        var names=new HashSet<string>(StringComparer.Ordinal);
        var results=new List<ArtifactVerification>();
        foreach(var group in groups)
        {
            if(string.IsNullOrWhiteSpace(group.Name)||!names.Add(group.Name)||group.Occurrences is null||group.Occurrences.Length is <1 or >1000
                ||!group.Occurrences.Any(o=>o.Definition))throw new InvalidDataException("Every unique group must contain a definition.");
            HashSet<string>? common=null;
            foreach(var expected in group.Occurrences)
            {
                var actual=lookup[(expected.Path,expected.Range,expected.Definition)].Select(o=>o.SymbolKey);
                if(common is null)common=actual.ToHashSet(StringComparer.Ordinal);else common.IntersectWith(actual);
            }
            if(common?.Count!=1)
            {
                // Capture bounded exact observations (regardless of role) and actual definitions for those keys.
                // This is diagnostic evidence, not a fallback or a weakened assertion.
                var exact=group.Occurrences.SelectMany(e=>lookup[(e.Path,e.Range,true)].Concat(lookup[(e.Path,e.Range,false)])).Distinct().Take(32).ToArray();
                var keys=exact.Select(o=>o.SymbolKey).ToHashSet(StringComparer.Ordinal);
                var definitions=graph.Occurrences.Where(o=>o.IsDefinition&&keys.Contains(o.SymbolKey)).Take(32);
                results.Add(new(group.Name,false,null,"Expected positions do not resolve to exactly one common symbol.",exact.Concat(definitions).Distinct().Take(48).ToArray()));
            }
            else {
                var key=common.Single();
                var unique=used.Add(key);
                results.Add(new(group.Name,unique,key,unique?null:"Distinct expected groups resolve to the same symbol."));
            }
        }
        return results;
    }
}
