using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using CodeGraph.Domain;

namespace CodeGraph.Mcp;

/// <summary>Lexical ranking for a small first reply. Only reopened and hash-checked files can contribute text.</summary>
internal sealed class FocusedSearch
{
    private const int Block = 8;
    private readonly string[] terms;
    private readonly int[] frequencies;
    private readonly List<Candidate> files = [];
    private readonly bool wantTests;
    private readonly Dictionary<string, DocumentFact> inventory = new(StringComparer.Ordinal);
    private sealed record Candidate(DocumentFact Doc, uint Name, uint All, uint[] Blocks, bool Test);
    private sealed record Window(Candidate File, int Index, double Score);
    private sealed record Segment(DocumentFact Doc, string[] Lines, int Start, int End, double Score);
    private static readonly Regex Words = new(@"[A-Z]+(?![a-z])|[A-Z]?[a-z]+|[0-9]+|[^\W\d_]+",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly HashSet<string> Ignore = new(
        ("the and are for with this that from into how what which where when why who does " +
         "find locate trace explain describe identify through before after between its each " +
         "these those their then using used use code file function method class name behavior " +
         "relevant implementation source line path example include including also both separate " +
         "determine determines existing available distinguishes distinguish complete based called " +
         "wie und der die das ein eine von für mit ist welche zeigt wird sich bitte erkläre").Split(' '));

    internal FocusedSearch(string query)
    {
        terms = Words.Matches(query).Select(m => m.Value.ToLowerInvariant())
            .Where(s => s.Length >= 3 && !Ignore.Contains(s)).Select(Stem).Distinct().Take(32).ToArray();
        if (terms.Length == 0) terms = [query.Trim().ToLowerInvariant()];
        wantTests = terms.Contains("test");
        frequencies = new int[terms.Length];
    }

    private static string Stem(string s)
    {
        if (s.Length > 7 && s.EndsWith("ation", StringComparison.Ordinal)) return s[..^3];
        if (s.Length > 6 && s.EndsWith("ison", StringComparison.Ordinal)) return s[..^4];
        if (s.Length > 6 && s.EndsWith("ing", StringComparison.Ordinal)) return s[..^3];
        if (s.Length > 5 && s.EndsWith("ed", StringComparison.Ordinal)) return s[..^2];
        if (s.Length > 4 && s.EndsWith('s') && !s.EndsWith("ss", StringComparison.Ordinal)) return s[..^1];
        return s;
    }

    private uint MatchTerms(string s)
    {
        uint mask = 0;
        for (int i = 0; i < terms.Length; i++)
            if (s.Contains(terms[i], StringComparison.OrdinalIgnoreCase)) mask |= 1U << i;
        return mask;
    }

    public void Add(DocumentFact doc, string[] lines, CancellationToken ct)
    {
        inventory[doc.Path] = doc;
        var name = MatchTerms(Path.GetFileNameWithoutExtension(doc.Path));
        uint all = name;
        var blocks = new uint[(lines.Length + Block - 1) / Block];
        for (int i = 0; i < blocks.Length; i++)
        {
            if ((i & 255) == 0) ct.ThrowIfCancellationRequested();
            all |= blocks[i] = MatchTerms(string.Join("\n", lines, i * Block, Math.Min(Block, lines.Length - i * Block)));
        }
        if (all == 0) return;
        for (int i = 0; i < terms.Length; i++)
            if ((all & (1U << i)) != 0) frequencies[i]++;
        files.Add(new(doc, name, all, blocks, doc.Path.Contains("test", StringComparison.OrdinalIgnoreCase)));
    }

    private IEnumerable<Window> Rank(CancellationToken ct)
    {
        var weights = frequencies.Select(n => Math.Log(1 + (inventory.Count + 1.0) / (n + 1))).ToArray();
        double Score(uint mask)
        {
            double sum = 0;
            while (mask != 0)
            {
                sum += weights[BitOperations.TrailingZeroCount(mask)];
                mask &= mask - 1;
            }
            return sum;
        }
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            double bonus = Score(f.Name) + 0.28 * Score(f.All);
            for (int i = 0; i < f.Blocks.Length; i++)
            {
                uint mask = f.Blocks[i];
                if (mask == 0 && (i > 0 || f.Name == 0)) continue;
                uint nearby = mask;
                if (i > 0) nearby |= f.Blocks[i - 1];
                if (i + 1 < f.Blocks.Length) nearby |= f.Blocks[i + 1];
                double value = bonus + Score(nearby | f.Name) + 0.58 * Score(mask);
                if (f.Test && !wantTests) value *= 0.6;
                yield return new(f, i, value);
            }
        }
    }

    // Prefer declarations and complete neighboring guards over incidental string matches.
    private static readonly Regex Declaration = new(
        @"^(?:(?:pub(?:\([^)]{0,32}\))?\s+)?(?:async\s+)?fn\s+(\w+)|(?:public|private|internal|protected)\s+[^;=()]{1,140}\s+(\w+))\s*[(<]",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex StaticMember = new(@"\b([A-Z]\w{4,})\.[A-Z]\w+\(", RegexOptions.NonBacktracking);
    private static readonly Regex Call = new(@"\b(\w{4,})\(", RegexOptions.NonBacktracking);
    private static readonly Regex Qualified = new(@"\bcrate::([a-zA-Z0-9_:]+)::([a-zA-Z0-9_]+)\(",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private sealed record Member(string Name, int Start, int End, bool Test);

    private static IEnumerable<Member> Members(string[] lines)
    {
        for (int i = 0; i < lines.Length; i++)
        {
            var row = lines[i].TrimStart();
            var m = Declaration.Match(row);
            if (!m.Success) continue;
            var key = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            int indent = lines[i].Length - row.Length;
            int start = i;
            while (start > 0 && lines[start - 1].TrimStart().StartsWith("#[", StringComparison.Ordinal)) start--;
            int end = i + 1;
            for (; end < Math.Min(lines.Length, i + 100); end++)
            {
                var next = lines[end].TrimStart();
                if (next.Length == 0 || lines[end].Length - next.Length > indent) continue;
                if (next.StartsWith('}')) { end++; break; }
                if (Declaration.IsMatch(next)) break;
            }
            yield return new(key, start, end, lines[start].Contains("[test]", StringComparison.Ordinal));
        }
    }

    public async Task<(string Text, bool Truncated, bool Skipped)> Render(
        string root, int budget, bool skipped, CancellationToken ct)
    {
        var ranked = Rank(ct).OrderByDescending(w => w.Score)
            .ThenBy(w => w.File.Doc.Path, StringComparer.Ordinal).ToList();
        if (ranked.Count == 0) return ("", false, skipped);
        var opened = new Dictionary<string, string[]?>(StringComparer.Ordinal);
        long bytesLeft = 24 * 1024 * 1024;
        async Task<string[]?> Read(DocumentFact doc)
        {
            if (opened.TryGetValue(doc.Path, out var value)) return value;
            if (opened.Count >= 12 || doc.ByteLength > bytesLeft) return null;
            bytesLeft -= doc.ByteLength;
            var (_, lines) = await GraphQueryService.VerifiedLines(root, doc.Path, doc.Sha256, ct, doc.ByteLength);
            if (lines is null) skipped = true;
            return opened[doc.Path] = lines;
        }

        // Restrict any further local reads to candidates from this exact snapshot.
        List<Segment> segments = [];
        var candidates = ranked.DistinctBy(w => w.File).Take(9).ToList();
        var symbols = new Dictionary<string, List<Segment>>(StringComparer.Ordinal);
        var weights = frequencies.Select(n => Math.Log(1 + (inventory.Count + 1.0) / (n + 1))).ToArray();
        double Score(uint mask)
        {
            double sum = 0;
            while (mask != 0)
            {
                sum += weights[BitOperations.TrailingZeroCount(mask)];
                mask &= mask - 1;
            }
            return sum;
        }
        foreach (var w in candidates)
        {
            var doc = w.File.Doc;
            var lines = await Read(doc);
            if (lines is null) continue;
            double prior = w.Score / ranked[0].Score;
            var sections = Members(lines).ToArray();
            if (lines.Length <= 44 && sections.Length != 0)
                segments.Add(new(doc, lines, 0, lines.Length, w.Score * 1.06));
            if (sections.Length == 0)
            {
                int at = w.Index * Block;
                segments.Add(new(doc,lines,Math.Max(0,at - 8),Math.Min(lines.Length,at + 24),w.Score * 0.6));
                continue;
            }
            foreach (var m in sections)
            {
                ct.ThrowIfCancellationRequested();
                var bodyText = string.Join("\n", lines, m.Start, m.End - m.Start);
                uint body = MatchTerms(bodyText);
                uint signature = MatchTerms(m.Name);
                uint heading = m.Start > 0 ? MatchTerms(lines[m.Start - 1]) : 0;
                double value = Score(body | w.File.Name | heading) + 1.2 * Score(signature)
                    + 0.5 * Score(body) + 0.74 * Score(w.File.Name);
                value *= 0.48 + 0.52 * prior;
                if (m.Name == "new" && (body & ~w.File.Name) != 0 && w.File.Name != 0) value *= 1.18;
                if (m.Test || w.File.Test) value *= wantTests ? 0.97 : 0.35;
                if (m.End - m.Start > 56 && signature == 0) value *= 0.6;
                else if (m.End - m.Start > 28 && signature == 0) value *= 0.84;
                if (lines[m.Start].Contains("#[cfg(test)]", StringComparison.Ordinal) && wantTests) value *= 1.6;
                if (Qualified.IsMatch(bodyText) && signature == 0 && m.End - m.Start <= 16 && wantTests) value *= 1.68;
                if (m.Test && wantTests && m.Start + 1 < lines.Length)
                {
                    uint namedTerms = signature & ~MatchTerms("test");
                    if (namedTerms == 0 || (namedTerms & ~w.File.Name) == 0) value *= 0.57;
                    if ((namedTerms & ~w.File.Name) != 0) value *= 1.13;
                }
                var seg = new Segment(doc, lines, m.Start, m.End, value);
                if (!symbols.TryGetValue(m.Name, out var named)) symbols[m.Name] = named = [];
                named.Add(seg);
                if ((body | heading) != 0) segments.Add(seg);
            }
        }
        if (segments.Count == 0)
        {
            var match = ranked[0];
            var lines = await Read(match.File.Doc);
            if (lines is null) return ("",false,skipped);
            int at = match.Index * Block;
            segments.Add(new(match.File.Doc, lines, Math.Max(0, at - 8), Math.Min(lines.Length, at + 16), match.Score));
        }
        // Keep matching members in a short Rust impl together, including guard helpers.
        foreach (var w in candidates)
        {
            if (!w.File.Doc.Path.EndsWith(".rs", StringComparison.Ordinal)) continue;
            if (!opened.TryGetValue(w.File.Doc.Path, out var lines)) continue;
            if (lines is null) continue;
            var byStart = segments.Where(s => s.Doc == w.File.Doc).ToLookup(s => s.Start);
            for (int i = 0; i < lines.Length; i++)
            {
                if ((i & 255) == 0) ct.ThrowIfCancellationRequested();
                if (!lines[i].StartsWith("impl ", StringComparison.Ordinal)) continue;
                int end = i + 1;
                while (end < Math.Min(lines.Length, i + 52) && !lines[end].StartsWith('}')) end++;
                if (end >= i + 52 || end >= lines.Length || MatchTerms(lines[i]) == 0) continue;
                double peak = Enumerable.Range(i, end - i).SelectMany(j => byStart[j])
                    .Select(s => s.Score).DefaultIfEmpty().Max();
                if (peak > 0)
                {
                    int from = i;
                    for (int j = i - 1; j >= Math.Max(0, i - 24); j--)
                    {
                        if (lines[j].Contains("struct ", StringComparison.Ordinal) && MatchTerms(lines[j]) != 0)
                        {
                            from = j;
                            break;
                        }
                    }
                    segments.Add(new(w.File.Doc, lines, from, end, peak * 1.08));
                }
            }
        }
        var top = segments.OrderByDescending(s => s.Score).First();
        var leaders = segments.OrderByDescending(s => s.Score).Take(8).ToList();
        HashSet<string> linked = new(StringComparer.Ordinal);
        foreach (var seg in leaders)
        {
            if (seg.Score < top.Score * 0.48) continue;
            for (int i = seg.Start; i < seg.End; i++)
            {
                var row = seg.Lines[i].Trim();
                if (row.StartsWith("//", StringComparison.Ordinal)) continue;
                var helperMatch = StaticMember.Match(row);
                if (helperMatch.Success && MatchTerms(helperMatch.Groups[1].Value) != 0)
                {
                    var nameHint = helperMatch.Groups[1].Value + ".cs";
                    var helper = inventory.Values.FirstOrDefault(x => Path.GetFileName(x.Path) == nameHint);
                    if (helper is not null && helper.ByteLength < 1800 && helper != seg.Doc)
                    {
                        var content = await Read(helper);
                        if (content is not null) segments.Add(new(helper, content, 0, content.Length, top.Score * 0.96));
                    }
                }
                foreach (Match m in Call.Matches(row))
                {
                    var symbol = m.Groups[1].Value;
                    if (!symbols.TryGetValue(symbol, out var targets)) continue;
                    var fromTest = seg.Lines[seg.Start].Contains("[test]", StringComparison.Ordinal);
                    if (fromTest && MatchTerms(symbol) == 0) continue;
                    if (m.Index > 0 && row[m.Index - 1] == '.' && symbol.Contains('_')
                        && targets.Count == 1 && targets[0].Doc != seg.Doc && targets[0].End - targets[0].Start < 35
                        && leaders.Any(l => l.Doc == targets[0].Doc) && MatchTerms(symbol) != 0)
                        segments.Add(targets[0] with { Score = top.Score * 0.96 });
                    foreach (var target in targets.Where(s => s.Doc == seg.Doc && s.Start != seg.Start
                             && !s.Lines[s.Start].Contains("[test]", StringComparison.Ordinal)).Take(2))
                    {
                        var mult = fromTest ? 1.15 : target.End - target.Start <= 16 ? 0.90 : 0.80;
                        segments.Add(target with { Score = Math.Max(target.Score, seg.Score * mult) });
                    }
                }
                var q = Qualified.Match(row);
                if (!q.Success || linked.Count >= 3) continue;
                if (!wantTests && seg.Score < top.Score * 0.75 && MatchTerms(q.Groups[1].Value) == 0) continue;
                var path = "src/" + q.Groups[1].Value.Replace("::", "/") + ".rs";
                var name = q.Groups[2].Value;
                if (!inventory.TryGetValue(path, out var other) || !linked.Add(path + ":" + name)) continue;
                var source = await Read(other);
                if (source is null) continue;
                var member = Members(source).FirstOrDefault(m => m.Name == name);
                if (member is not null)
                    segments.Add(new(other, source, member.Start, member.End, top.Score * 1.01));
            }
        }
        // Prefer an enclosing type's own methods over other modules sharing a common prefix.
        var primary = leaders.Take(3).Where(s => s.Score >= top.Score * 0.63)
            .Select(s => s.Doc.Path).ToHashSet(StringComparer.Ordinal);
        // Keep a neighboring constructor when the selected method uses initialized fields.
        if (top.Doc.Path.EndsWith(".rs", StringComparison.Ordinal) && symbols.TryGetValue("new", out var constructors))
        {
            var init = constructors.LastOrDefault(s => s.Doc == top.Doc && s.End <= top.Start && top.Start - s.End < 24);
            if (init is not null) segments.Add(init with { Score = top.Score * 0.90 });
        }
        var best = segments.OrderByDescending(s => s.Score).DistinctBy(s => (s.Doc.Path, s.Start))
            .Where(s => s.Score >= top.Score * (primary.Contains(s.Doc.Path) ? 0.61 : 0.95)).ToList();
        return Format(best, budget, skipped, ct);
    }

    private static readonly Regex Critical = new(
        @"\b(?:if|else|throw|return|break|continue|match|switch|await|for|foreach|Err|Some|None|assert\w*|[A-Z]\w{3,}\()|=>|\d{2,}|[<>]=|!=|\.filter|\.clear\(|[+*/-]=|:\s*\(|\.then",
        RegexOptions.NonBacktracking);
    private (string, bool, bool) Format(List<Segment> segments, int budget, bool skipped, CancellationToken ct)
    {
        var selected = new Dictionary<string, SortedDictionary<int, string>>(StringComparer.Ordinal);
        var left = budget;
        bool clipped = false;
        var dense = segments.Sum(seg => seg.End - seg.Start) * 29 > budget;
        foreach (var seg in segments)
        {
            ct.ThrowIfCancellationRequested();
            if (left < 80) { clipped = true; break; }
            if (!selected.TryGetValue(seg.Doc.Path, out var rows))
            {
                if (selected.Count >= 5 || seg.Doc.Path.Length + 28 > left) { clipped = true; continue; }
                selected.Add(seg.Doc.Path, rows = []);
                left -= seg.Doc.Path.Length + 2;
            }
            if (seg.Doc.Path.EndsWith(".rs", StringComparison.Ordinal) && seg.Lines[seg.Start].StartsWith("    ", StringComparison.Ordinal))
            {
                for (int j = seg.Start - 1; j >= Math.Max(0, seg.Start - 160); j--)
                {
                    if (seg.Lines[j].StartsWith('}')) break;
                    if (!seg.Lines[j].StartsWith("impl ", StringComparison.Ordinal)) continue;
                    var header = $"{j + 1} {seg.Lines[j].Trim()}\n";
                    if (header.Length < 135 && header.Length + 24 <= left && rows.TryAdd(j, header)) left -= header.Length;
                    break;
                }
            }
            for (int i = seg.Start; i < seg.End; i++)
            {
                if (rows.ContainsKey(i)) continue;
                var s = seg.Lines[i].Trim();
                if (s is "" or "{" or "}" || s.StartsWith("[System.Diagnostics.", StringComparison.Ordinal)
                    || s.StartsWith("namespace ", StringComparison.Ordinal) || (s.StartsWith("_logger.", StringComparison.Ordinal)
                        && s.IndexOf(';') == s.Length - 1)
                    || (s.StartsWith("//", StringComparison.Ordinal) && (i < 2 || !seg.Lines[i - 2].Contains("catch", StringComparison.Ordinal)))
                    || s.StartsWith("using ", StringComparison.Ordinal) && s.EndsWith(';')) continue;
                if (s.StartsWith("[derive", StringComparison.Ordinal) || s.StartsWith("#[derive", StringComparison.Ordinal)) continue;
                if (dense && seg.End - seg.Start > 20 && i > seg.Start + 1 && i < seg.End - 2
                    && MatchTerms(s) == 0 && !Critical.IsMatch(s)) continue;
                if (s.Length > 320)
                {
                    s = s[..(char.IsHighSurrogate(s[319]) ? 319 : 320)] + "…";
                    clipped = true;
                }
                var row = $"{i + 1} {s}\n";
                if (row.Length > left) { clipped = true; break; }
                left -= row.Length;
                rows[i] = row;
            }
        }
        var result = new StringBuilder(budget);
        foreach (var (path, rows) in selected)
        {
            if (rows.Count == 0) continue;
            result.Append('\n').Append(path).Append('\n');
            foreach (var row in rows.Values) result.Append(row);
        }
        return (result.ToString(), clipped, skipped);
    }
}
