using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using CodeGraph.Domain;

namespace CodeGraph.Mcp;

/// <summary>Rank short source windows within the selected snapshot. No call edges are inferred.</summary>
internal static class SourceSearch
{
    private const int Block = 12;
    private const int MaxFile = 4 * 1024 * 1024;
    private const long ScanBudget = 64 * 1024 * 1024;
    private static readonly HashSet<string> Stop = new(
        ("the and are for with this that from into how what which where when why who does " +
         "find locate trace explain describe identify through before after between its each " +
         "these those their then using used use code file function method class name behavior " +
         "relevant implementation source line path example include including also both").Split(' '));
    private sealed record Source(string Path, string[] Lines, ulong Name, ulong[] Terms, bool Test);
    private sealed record Window(Source File, int Index, double Score);

    private static IEnumerable<string> Tokens(string query)
    {
        foreach (Match m in Regex.Matches(query, @"[A-Z]+(?![a-z])|[A-Z]?[a-z]+|[0-9]+|[^\W\d_]+",
                     RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100)))
        {
            var word = m.Value.ToLowerInvariant();
            if (word.Length < 3 || Stop.Contains(word)) continue;
            if (word.Length > 6 && word.EndsWith("ing",StringComparison.Ordinal)) word = word[..^3];
            else if (word.Length > 5 && word.EndsWith("ed",StringComparison.Ordinal)) word = word[..^2];
            else if (word.Length > 4 && word.EndsWith('s') && !word.EndsWith("ss",StringComparison.Ordinal)) word = word[..^1];
            yield return word;
        }
    }

    private static ulong Matches(string text,string[] terms)
    {
        ulong bits = 0;
        for (int i=0;i<terms.Length;i++)
            if (text.Contains(terms[i],StringComparison.OrdinalIgnoreCase)) bits |= 1UL << i;
        return bits;
    }

    public static async Task<(string Text, bool Truncated, bool Skipped)> Search(
        string root,IReadOnlyList<DocumentFact> documents,string query,int budget,CancellationToken ct)
    {
        var terms = Tokens(query).Distinct().Take(32).ToArray();
        if (terms.Length==0 && query.Trim().All(char.IsLetterOrDigit)) terms=[query.Trim()];
        if (terms.Length==0) return ("",false,false);
        var frequencies = new int[terms.Length];
        List<Source> files = [];
        long remaining = ScanBudget;
        int lineBudget = 1_500_000;
        bool skipped = false;
        foreach (var doc in documents)
        {
            ct.ThrowIfCancellationRequested();
            if (doc.ByteLength is < 0 or > MaxFile || doc.ByteLength > remaining)
            {
                skipped = true;
                continue;
            }
            remaining -= doc.ByteLength;
            var (_,lines) = await GraphQueryService.VerifiedLines(root,doc.Path,doc.Sha256,ct,doc.ByteLength);
            if (lines is null) { skipped = true; continue; }
            lineBudget -= lines.Length;
            if (lineBudget < 0) { skipped = true; break; }
            var name = Matches(Path.GetFileNameWithoutExtension(doc.Path),terms);
            var all = name;
            var blocks = new ulong[(lines.Length+Block-1)/Block];
            for (int i=0;i<blocks.Length;i++)
            {
                var chunk = string.Join("\n",lines,i*Block,Math.Min(Block,lines.Length-i*Block));
                all |= blocks[i] = Matches(chunk,terms);
            }
            if (all==0) continue;
            for (int i=0;i<terms.Length;i++) if ((all & (1UL<<i))!=0) frequencies[i]++;
            files.Add(new(doc.Path,lines,name,blocks,doc.Path.Contains("test",StringComparison.OrdinalIgnoreCase)));
        }

        // Reward distinct rare terms together, not a long list of repeated matches.
        var weights = frequencies.Select(n=>Math.Log(1+(documents.Count+1.0)/(n+1))).ToArray();
        double Score(ulong mask)
        {
            double sum=0;
            while(mask!=0)
            {
                sum+=weights[BitOperations.TrailingZeroCount(mask)];
                mask &= mask-1;
            }
            return sum;
        }
        var windows = new List<Window>();
        foreach(var f in files)
        {
            ct.ThrowIfCancellationRequested();
            var name = Score(f.Name);
            for (int i=0;i<f.Terms.Length;i++)
            {
                var all = f.Terms[i];
                if(all==0 && (i!=0 || name==0)) continue;
                if(i>0) all|=f.Terms[i-1];
                if(i+1<f.Terms.Length) all|=f.Terms[i+1];
                var score = Score(all|f.Name) + 0.6*Score(f.Terms[i]) + name;
                if(f.Test && !query.Contains("test",StringComparison.OrdinalIgnoreCase)) score*=0.68;
                windows.Add(new(f,i,score));
            }
        }
        return Render(windows,budget,skipped,ct);
    }

    private static (string,bool,bool) Render(List<Window> windows,int budget,bool skipped,CancellationToken ct)
    {
        var selected = new Dictionary<Source,SortedDictionary<int,string>>();
        var remaining = budget;
        bool truncated = false;
        foreach(var window in windows.OrderByDescending(x=>x.Score).ThenBy(x=>x.File.Path,StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            var f=window.File;
            if(!selected.TryGetValue(f,out var rows))
            {
                if(selected.Count==6 || f.Path.Length+20>remaining) {truncated=true;break;}
                rows = selected[f] = [];
                remaining-=f.Path.Length+2;
            }
            int start=Math.Max(0,(window.Index-1)*Block);
            int end=Math.Min(f.Lines.Length,(window.Index+3)*Block);
            for(int i=start;i<end;i++)
            {
                if(rows.ContainsKey(i)) continue;
                var text=f.Lines[i].Trim();
                if(text.Length==0) continue;
                if(text.Length>320)
                {
                    text=text[..(char.IsHighSurrogate(text[319])?319:320)]+"…";
                    truncated=true;
                }
                var line=$"{i+1} {text}\n";
                if(line.Length>remaining){truncated=true;break;}
                remaining-=line.Length;
                rows[i]=line;
            }
            if(remaining<80){truncated=true;break;}
        }
        var result=new StringBuilder(budget);
        foreach(var (f,lines) in selected)
        {
            if(lines.Count==0) continue;
            result.Append('\n').Append(f.Path).Append('\n');
            foreach(var line in lines.Values) result.Append(line);
        }
        return (result.ToString(),truncated,skipped);
    }
}
