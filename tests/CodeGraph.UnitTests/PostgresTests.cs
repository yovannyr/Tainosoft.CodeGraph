using CodeGraph.Domain;
using CodeGraph.Storage.Postgres;
using Npgsql;

namespace CodeGraph.UnitTests;
public sealed class PgFactAttribute : FactAttribute
{
    public PgFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TCG_TEST_CONNECTION_STRING")))
            Skip = "Requires explicit disposable PostgreSQL test database.";
    }
}

public sealed class PostgresTests
{
    [PgFact]
    public async Task PublishesAndQueriesAtomically()
    {
        await using var dataSource=NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("TCG_TEST_CONNECTION_STRING")!);
        var store=new PostgresGraphStore(dataSource);
        var ct=CancellationToken.None;
        await store.MigrateAsync(ct);
        await store.MigrateAsync(ct);
        var root=Path.Combine(Path.GetTempPath(),"tcg-pg-"+Guid.NewGuid());
        Directory.CreateDirectory(root);
        try {
            var repo=await store.RegisterAsync(root,ct);
            Assert.Equal(repo.Id,(await store.RegisterAsync(root,ct)).Id);
            var key="scip-dotnet nuget Fixture 1.0 A#M().";
            var graph=new GraphSnapshot(Guid.NewGuid(),repo.Id,"abc","test","def",
                [new("A.cs","csharp","hash",100,"Utf16CodeUnitOffsetFromLineStart"),new("B.cs","csharp","hash2",100,"Utf16CodeUnitOffsetFromLineStart")],
                [new(key,"M","Method","int M()")],
                [new(key,"A.cs",new(0,0,0,1),1),new(key,"B.cs",new(1,0,1,1),0)],[]);
            await store.PublishAsync(graph,ct);
            var status=await store.StatusAsync(repo.Id,ct);
            Assert.Equal(graph.Id,status!.SnapshotId);
            Assert.Equal(2,status.Occurrences);
            var symbol=Assert.Single(await store.FindSymbolsAsync(repo.Id,"M",20,ct));
            Assert.False(symbol.External);
            Assert.Equal(key,symbol.Key);
            Assert.Equal(2,(await store.FindOccurrencesAsync(repo.Id,key,100,ct)).Count);
            var invalid=graph with { Id=Guid.NewGuid(), Occurrences=[new(key,"missing.cs",new(0,0,0,1),0)] };
            await Assert.ThrowsAsync<PostgresException>(()=>store.PublishAsync(invalid,ct));
            Assert.Equal(graph.Id,(await store.StatusAsync(repo.Id,ct))!.SnapshotId);
        } finally { Directory.Delete(root,true); }
    }
}
