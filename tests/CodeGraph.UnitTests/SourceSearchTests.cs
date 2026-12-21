using System.Security.Cryptography;
using System.Text;
using CodeGraph.Domain;
using CodeGraph.Mcp;
using CodeGraph.Storage.Turso;

namespace CodeGraph.UnitTests;

public sealed class SourceSearchTests
{
    [Fact]
    public async Task BudgetAndHashApplyEvenWhenFilesChangeAfterIndexing()
    {
        var temp = Path.GetTempPath();
        if (OperatingSystem.IsMacOS() && temp.StartsWith("/var/", StringComparison.Ordinal))
            temp = "/private" + temp;
        var root = Directory.CreateDirectory(Path.Combine(temp,"tcg-search-"+Guid.NewGuid())).FullName;
        try
        {
            var store = new TursoGraphStore(Path.Combine(root,"test.db"));
            await store.MigrateAsync(default);
            var repo = await store.RegisterAsync(root, default);
            var text = string.Join("\n", Enumerable.Range(1,80).Select(i=>$"fn read_manifest_{i}() {{ /* 🚀 */ }}"));
            var bytes = Encoding.UTF8.GetBytes(text);
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            var source = Path.Combine(root,"lib.rs");
            await File.WriteAllBytesAsync(source,bytes);
            await File.WriteAllTextAsync(Path.Combine(root,"other.rs"),"read_manifest_unindexed");
            DocumentFact Doc(long length) => new("lib.rs","rust",hash,length,"Utf16CodeUnitOffsetFromLineStart");
            var snapshot = new GraphSnapshot(Guid.NewGuid(),repo.Id,"a","test","b",[Doc(bytes.Length)],[],[],[]);
            await store.PublishAsync(snapshot,default);
            var service = new GraphQueryService(store,new RepositoryAllowlist([repo.Id]));
            var hit = await service.Explore(repo.Id,"read manifest",256,null,default);
            Assert.Equal("ok",hit.Status);
            Assert.True(hit.Truncated);
            Assert.Contains("lib.rs\n1 fn read_manifest_1",hit.Results);
            Assert.DoesNotContain("unindexed",hit.Results);
            Assert.InRange(hit.Results!.Length,1,256);
            await store.PublishAsync(snapshot with {Id=Guid.NewGuid(), Documents=[Doc(1)]},default);
            // Correct digest, wrong indexed size. Checking just the hash would expose the whole file.
            var changed = await service.Explore(repo.Id,"manifest",512,null,default);
            Assert.Equal("partial",changed.Status);
            Assert.Empty(changed.Results!);
            await File.WriteAllTextAsync(source,text.Replace("read","leak"));
            var stale = await service.Explore(repo.Id,"leak",512,snapshot.Id,default);
            Assert.Equal("partial",stale.Status);
            Assert.Empty(stale.Results!);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>
                service.Explore(repo.Id,"manifest",512,null,new CancellationToken(true)));
        }
        finally { Directory.Delete(root,true); }
    }
}
