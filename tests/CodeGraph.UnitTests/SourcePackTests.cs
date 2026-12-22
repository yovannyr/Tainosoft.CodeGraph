using System.Security.Cryptography;
using System.Text;
using CodeGraph.Domain;
using CodeGraph.Mcp;
using CodeGraph.Storage.Turso;

namespace CodeGraph.UnitTests;

public sealed class SourcePackTests
{
    [Fact]
    public async Task WarmRankingReopensOnlySelectedFilesAndRejectsChangedSource()
    {
        var temp = Path.GetTempPath();
        if (OperatingSystem.IsMacOS() && temp.StartsWith("/var/", StringComparison.Ordinal))
            temp = "/private" + temp;
        var work = Directory.CreateDirectory(Path.Combine(temp,"tcg-pack-"+Guid.NewGuid())).FullName;
        try
        {
            var root = Directory.CreateDirectory(Path.Combine(work,"repo")).FullName;
            var cache = Directory.CreateDirectory(Path.Combine(work,"private")).FullName;
            var store = new TursoGraphStore(Path.Combine(work,"test.db"));
            await store.MigrateAsync(default);
            var repo = await store.RegisterAsync(root, default);
            DocumentFact Write(string path, string text)
            {
                var bytes = Encoding.UTF8.GetBytes(text);
                File.WriteAllBytes(Path.Combine(root,path),bytes);
                return new(path,"rust",Convert.ToHexString(SHA256.HashData(bytes)),bytes.Length,
                    "Utf16CodeUnitOffsetFromLineStart");
            }
            const string text = "fn read_manifest() {\r\n    /* 🚀 */\r\n}\r\n";
            var a = Write("a.rs","fn unrelated() {}");
            var b = Write("b.rs",text);
            var id = Guid.NewGuid();
            var snapshot = new GraphSnapshot(id,repo.Id,"a","test","b",[a,b],[],[],[]);
            await store.PublishAsync(snapshot,default);
            Task<QueryResult<string>> Query(string? directory, string query = "manifest") =>
                new GraphQueryService(store,new RepositoryAllowlist([repo.Id])) { SearchCacheDirectory = directory }
                    .Explore(repo.Id,query,256,null,default);

            var plain = await Query(null);
            Assert.Equal("ok",plain.Status);
            Assert.Contains("b.rs\n1 fn read_manifest()",plain.Results);
            Assert.Equal(plain.Results,(await Query(root)).Results);
            Assert.Empty(Directory.GetFiles(root,"*.pack"));
            var cold = await Query(cache);
            Assert.Equal(plain.Results,cold.Results);
            var pack = Assert.Single(Directory.GetFiles(cache));
            var original = File.ReadAllBytes(pack);
            Assert.Equal(16+a.ByteLength+b.ByteLength,original.LongLength);
            Assert.Equal(id,new Guid(original.AsSpan(0,16)));

            // Each query creates a new service. An unselected source can be offline on warm reads.
            File.Delete(Path.Combine(root,a.Path));
            var warm = await Query(cache);
            Assert.Equal("ok",warm.Status);
            Assert.Equal(plain.Results,warm.Results);
            Assert.InRange(warm.Results!.Length,1,256);
            Assert.Equal("partial",(await Query(cache,"unrelated")).Status);

            Write(b.Path,text.Replace("read","leak")); // tamper without changing size
            var stale = await Query(cache);
            Assert.Equal("partial",stale.Status);
            Assert.Empty(stale.Results!);
            Write(a.Path,"fn unrelated() {}");
            Write(b.Path,text);

            // A poisoned, truncated or oversized pack must degrade to a verified cold scan.
            var changed = original.ToArray();
            changed[^1] ^= 1;
            foreach (var corrupt in new[] {changed,original[..^1],original.Append((byte)0).ToArray()})
            {
                File.WriteAllBytes(pack,corrupt);
                Assert.Equal(plain.Results,(await Query(cache)).Results);
                Assert.Equal(original,File.ReadAllBytes(pack));
            }
            var next = Guid.NewGuid();
            await store.PublishAsync(snapshot with {Id=next},default);
            Assert.Equal(plain.Results,(await Query(cache)).Results);
            Assert.Equal(next,new Guid(File.ReadAllBytes(pack).AsSpan(0,16)));
            Assert.Single(Directory.GetFiles(cache));

            File.Delete(pack);
            await store.PublishAsync(snapshot with {Id=Guid.NewGuid(),Documents=[a,b with {ByteLength=4194305}]},default);
            Assert.Equal("partial",(await Query(cache)).Status);
            Assert.Empty(Directory.GetFiles(cache));
        }
        finally { Directory.Delete(work,true); }
    }
}
