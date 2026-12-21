using CodeGraph.Domain;
using CodeGraph.Mcp;
using CodeGraph.Storage.Postgres;
using Npgsql;
namespace CodeGraph.UnitTests;
[Collection("PostgreSQL schema")]
public sealed class IncrementalStorageTests
{
    [PgFact]
    public async Task ReusesOnlyEqualSemanticFactsAndPreservesHistory()
    {
        await using var source=NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("TCG_TEST_CONNECTION_STRING")!);
        await Verify(new PostgresGraphStore(source));
    }

    [Fact]
    public async Task TursoReusesOnlyEqualSemanticFactsAndPreservesHistory()
    {
        var dir = Directory.CreateTempSubdirectory();
        try { await Verify(new CodeGraph.Storage.Turso.TursoGraphStore(Path.Combine(dir.FullName,"graph.db"))); }
        finally { dir.Delete(true); }
    }

    private static async Task Verify(CodeGraph.Application.ICodeGraphStore store)
    {
        var ct=CancellationToken.None;
        await store.MigrateAsync(ct);
        await store.MigrateAsync(ct);
        var root=Path.Combine(Path.GetTempPath(),"tcg-incremental-"+Guid.NewGuid());Directory.CreateDirectory(root);
        try {
            var repo=await store.RegisterAsync(root,ct);
            DocumentFact Doc(string p)=>new(p,"csharp","hash-"+p,10,"Utf16CodeUnitOffsetFromLineStart");
            var first=new GraphSnapshot(Guid.NewGuid(),repo.Id,"a","fixture","artifact-a",
                [Doc("A.cs"),Doc("Tests/Caller.cs"),Doc("Deleted.cs")],
                [new("A","A","Method","int A()"),new("B","B","Method","int B()")],
                [new("A","A.cs",new(0,0,0,1),1),new("A","Tests/Caller.cs",new(0,0,0,1),0),new("B","Deleted.cs",new(0,0,0,1),1)],
                [new("B","A","CALLS")]);
            await store.PublishIfCurrentAsync(first,null,ct);
            var initial=(await store.StatusAsync(repo.Id,ct))!;
            Assert.Equal(0,initial.ReusedFacts);Assert.Equal(9,initial.WrittenFacts);
            var queries=new GraphQueryService(store,new RepositoryAllowlist([repo.Id]));
            var impact=await queries.Impact(repo.Id,null,null,["A.cs"],2,20,first.Id,ct);
            Assert.Equal(new[]{"A","B"},impact.Results!.Select(h=>h.SymbolKey));
            var candidates=await queries.RelatedTests(repo.Id,null,null,["A.cs"],20,first.Id,ct);
            Assert.Equal("Tests/Caller.cs",Assert.Single(candidates.Results!).Path);
            Assert.Equal("invalid_input",(await queries.Impact(repo.Id,null,null,["../A.cs"],2,20,first.Id,ct)).Status);
            Assert.Equal("unauthorized",(await queries.Impact(Guid.NewGuid(),"A",null,null,2,20,first.Id,ct)).Status);
            var same=first with{Id=Guid.NewGuid()};
            await store.PublishIfCurrentAsync(same,first.Id,ct);
            var reused=(await store.StatusAsync(repo.Id,ct))!;
            Assert.Equal(9,reused.ReusedFacts);Assert.Equal(0,reused.WrittenFacts);
            var latest=first with{Id=Guid.NewGuid(),ArtifactSha256="artifact-b",Documents=[first.Documents[0],first.Documents[1]],
                Symbols=[first.Symbols[0] with{Signature="long A()"},first.Symbols[1]],
                Occurrences=[first.Occurrences[0],first.Occurrences[1] with{SymbolKey="B"}],Relationships=[]};
            await store.PublishIfCurrentAsync(latest,same.Id,ct);
            var status=(await store.StatusAsync(repo.Id,ct))!;
            Assert.True(status.ReusedFacts>0);Assert.True(status.WrittenFacts>0);
            Assert.Equal(6,status.ReusedFacts+status.WrittenFacts);
            Assert.Equal(new[]{"A"},await store.DefinitionKeysInPathsAsync(repo.Id,latest.Id,["A.cs","Deleted.cs"],20,ct));
            Assert.Empty(await store.DefinitionKeysInPathsAsync(Guid.NewGuid(),latest.Id,["A.cs"],20,ct));
            Assert.Single(await store.FindOccurrencesAtAsync(repo.Id,latest.Id,"A",null,20,ct));
            Assert.Equal("Tests/Caller.cs",Assert.Single(await store.FindOccurrencesAtAsync(repo.Id,latest.Id,"B",null,20,ct)).Path);
            Assert.Empty(await store.RelationshipsAtAsync(repo.Id,latest.Id,"A",true,["CALLS"],20,ct));
            Assert.Equal(2,(await store.FindOccurrencesAtAsync(repo.Id,first.Id,"A",null,20,ct)).Count);
            Assert.Equal("Deleted.cs",Assert.Single(await store.FindOccurrencesAtAsync(repo.Id,first.Id,"B",null,20,ct)).Path);
            // Two writers against the same parent: exactly one can publish.
            async Task<bool> Attempt(Guid id)
            {
                try{await store.PublishIfCurrentAsync(latest with{Id=id},latest.Id,ct);return true;}
                catch(InvalidOperationException){return false;}
            }
            var wins=await Task.WhenAll(Attempt(Guid.NewGuid()),Attempt(Guid.NewGuid()));
            Assert.Single(wins,x=>x);
            var before=(await store.StatusAsync(repo.Id,ct))!.SnapshotId;
            using var cancel=new CancellationTokenSource();cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>store.PublishIfCurrentAsync(latest with{Id=Guid.NewGuid()},before,cancel.Token));
            Assert.Equal(before,(await store.StatusAsync(repo.Id,ct))!.SnapshotId);
        } finally {Directory.Delete(root,true);}
    }
}
