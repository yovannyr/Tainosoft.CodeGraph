using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CodeGraph.Storage.Postgres;

/// <summary>Versioned, deterministic semantic fingerprints; source hashes alone are insufficient.</summary>
public static class FactBuckets
{
    public sealed record Bucket<T>(int Number,string Hash,IReadOnlyList<T> Rows);
    public static IReadOnlyList<Bucket<T>> Create<T>(IEnumerable<T> rows,Func<T,string> stableKey,CancellationToken ct=default)
    {
        var groups=new Dictionary<int,List<T>>();
        foreach(var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            var number=(int)SHA256.HashData(Encoding.UTF8.GetBytes(stableKey(row)))[0];
            if(!groups.TryGetValue(number,out var group))groups[number]=group=[];
            group.Add(row);
        }
        var result=new List<Bucket<T>>();
        foreach(var (number,group) in groups.OrderBy(x=>x.Key))
        {
            ct.ThrowIfCancellationRequested();
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData("tcg-fact-bucket-v1\n"u8);
            // JSON escapes embedded newlines; ordinal sorting retains multiplicity and ignores input order.
            foreach(var value in group.Select(x=>JsonSerializer.Serialize(x)).Order(StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                hash.AppendData(Encoding.UTF8.GetBytes(value));
                hash.AppendData("\n"u8);
            }
            result.Add(new(number,Convert.ToHexString(hash.GetHashAndReset()),group));
        }
        return result;
    }
}
