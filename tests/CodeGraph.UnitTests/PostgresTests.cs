using System.Security.Cryptography;
using System.Text;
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

// Both classes migrate the same disposable schema. DDL can deadlock with a
// concurrent reader even though migrations themselves take an advisory lock.
[Collection("PostgreSQL schema")]
public sealed class PostgresTests
{
    [PgFact]
    public async Task PublishesAndQueriesAtomically()
    {
        await using var dataSource=NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("TCG_TEST_CONNECTION_STRING")!);
        await Verify(new PostgresGraphStore(dataSource),null);
    }

    [Fact]
    public async Task TursoPublishesAndQueriesAtomically()
    {
        var dir = Directory.CreateTempSubdirectory();
        var path = Path.Combine(dir.FullName,"local graph.db");
        try { await Verify(new CodeGraph.Storage.Turso.TursoGraphStore(path),path); }
        finally { dir.Delete(true); }
    }

    private static async Task Verify(CodeGraph.Application.ICodeGraphStore store,string? path)
    {
        var ct=CancellationToken.None;
        await store.MigrateAsync(ct);
        await store.MigrateAsync(ct);
        // SafeSourcePath rejects linked ancestors, including the macOS /var alias.
        var temp = Path.GetTempPath();
        if (OperatingSystem.IsMacOS() && temp.StartsWith("/var/", StringComparison.Ordinal))
            temp = "/private" + temp;
        var root=Path.Combine(temp,"tcg-pg-"+Guid.NewGuid());
        Directory.CreateDirectory(root);
        try {
            var repo=await store.RegisterAsync(root,ct);
            Assert.Equal(repo.Id,(await store.RegisterAsync(root,ct)).Id);
            var key="scip-dotnet nuget Fixture 1.0 A#M().";
            var a=Encoding.UTF8.GetBytes("M\n");
            var b=Encoding.UTF8.GetBytes("// call\nM\n");
            await File.WriteAllBytesAsync(Path.Combine(root,"A.cs"),a);
            await File.WriteAllBytesAsync(Path.Combine(root,"B.cs"),b);
            string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
            var graph=new GraphSnapshot(Guid.NewGuid(),repo.Id,"abc","test","def",
                [new("A.cs","csharp",Hash(a),a.LongLength,"Utf16CodeUnitOffsetFromLineStart"),new("B.cs","csharp",Hash(b),b.LongLength,"Utf16CodeUnitOffsetFromLineStart")],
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
            if (path==null) await Assert.ThrowsAsync<PostgresException>(()=>store.PublishAsync(invalid,ct));
            else
            {
                await Assert.ThrowsAsync<InvalidDataException>(()=>store.PublishAsync(invalid,ct));
                // Fail after inserting documents, then reuse the rolled-back ID.
                var duplicate = graph with { Id=Guid.NewGuid(), Symbols=[graph.Symbols[0],graph.Symbols[0]] };
                await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(()=>store.PublishAsync(duplicate,ct));
                Assert.Equal(graph.Id,(await store.StatusAsync(repo.Id,ct))!.SnapshotId);
                await store.PublishAsync(graph with {Id=duplicate.Id, Symbols=[new(key,"\u00c4pfel","Method","")]},ct);
                Assert.Single(await store.FindSymbolsAsync(repo.Id,"\u00e4pfel",10,ct));
                graph = graph with {Id=Guid.NewGuid()};
                await store.PublishAsync(graph,ct);
            }
            Assert.Equal(graph.Id,(await store.StatusAsync(repo.Id,ct))!.SnapshotId);
            Assert.NotNull(await store.SnapshotAsync(repo.Id,graph.Id,ct));
            Assert.Null(await store.SnapshotAsync(Guid.NewGuid(),graph.Id,ct));
            Assert.Single(await store.FindOccurrencesAtAsync(repo.Id,graph.Id,key,true,10,ct));
            Assert.Single(await store.FindOccurrencesAtAsync(repo.Id,graph.Id,key,false,10,ct));
            var newer=graph with { Id=Guid.NewGuid(), Occurrences=[graph.Occurrences[0]] };
            await store.PublishIfCurrentAsync(newer,graph.Id,ct);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.PublishIfCurrentAsync(graph with {Id=Guid.NewGuid()},graph.Id,ct));
            Assert.Equal(newer.Id,(await store.StatusAsync(repo.Id,ct))!.SnapshotId);
            Assert.Equal(2,(await store.FindOccurrencesAtAsync(repo.Id,graph.Id,key,null,10,ct)).Count);
            Assert.Single(await store.FindOccurrencesAsync(repo.Id,key,10,ct));
            await using var mcp=await McpSession.Start(repo.Id,path==null ? Environment.GetEnvironmentVariable("TCG_TEST_CONNECTION_STRING") : null,path);
            async Task<System.Text.Json.JsonElement> Explore(Guid id,Guid snapshot,string query,int maxChars=256)
            {
                var response=await mcp.Request("tools/call",new {name="explore_code",arguments=new {repositoryId=id,snapshotId=snapshot,query,maxChars}});
                return response.GetProperty("structuredContent");
            }
            Assert.Empty(await store.DocumentsAtAsync(Guid.NewGuid(),graph.Id,10,ct));
            Assert.Single(await store.DocumentsAtAsync(repo.Id,graph.Id,1,ct));
            Assert.Equal("unauthorized",(await Explore(Guid.NewGuid(),graph.Id,"call")).GetProperty("status").GetString());
            Assert.Equal("missing_index",(await Explore(repo.Id,Guid.NewGuid(),"call")).GetProperty("status").GetString());
            Assert.Equal("invalid_input",(await Explore(repo.Id,graph.Id,"call",int.MaxValue)).GetProperty("status").GetString());
            var evidence=await Explore(repo.Id,graph.Id,"call");
            Assert.Equal("ok",evidence.GetProperty("status").GetString());
            Assert.Equal(graph.Id,evidence.GetProperty("snapshotId").GetGuid());
            Assert.Contains("B.cs\n1 // call",evidence.GetProperty("results").GetString());
            var missing=await mcp.Request("tools/call",new{name="index_status",arguments=new{repositoryId=repo.Id,snapshotId=Guid.NewGuid()}});
            Assert.Equal("missing_index",missing.GetProperty("structuredContent").GetProperty("status").GetString());
            var readers=await Task.WhenAll(Enumerable.Range(0,8).Select(_ =>
                store.FindOccurrencesAtAsync(repo.Id,graph.Id,key,null,10,ct)));
            Assert.All(readers,rows=>Assert.Equal(2,rows.Count));
            using (var cancelled=new CancellationTokenSource())
            {
                cancelled.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>store.StatusAsync(repo.Id,cancelled.Token));
            }
            Assert.Equal(newer.Id,(await store.StatusAsync(repo.Id,ct))!.SnapshotId);
            var bounded=await mcp.Request("tools/call",new{name="get_code_context",arguments=new{repositoryId=repo.Id,symbolKey=key,maxChars=int.MaxValue}});
            Assert.Equal(12000,bounded.GetProperty("structuredContent").GetProperty("results").GetProperty("maxCharacters").GetInt32());
            var result=await mcp.Request("tools/call",new{name="find_references",arguments=new {repositoryId=repo.Id,snapshotId=graph.Id,symbolKey=key}});
            var structured=result.GetProperty("structuredContent");
            Assert.Equal("ok",structured.GetProperty("status").GetString());
            Assert.Equal(graph.Id,structured.GetProperty("snapshotId").GetGuid());
            Assert.Single(structured.GetProperty("results").EnumerateArray());
            var repositories=(await mcp.Request("tools/call",new{name="list_repositories",arguments=new{}})).GetProperty("structuredContent");
            Assert.Single(repositories.GetProperty("results").EnumerateArray());
            var statusTool=(await mcp.Request("tools/call",new{name="index_status",arguments=new{repositoryId=repo.Id}})).GetProperty("structuredContent");
            Assert.Equal(newer.Id,statusTool.GetProperty("snapshotId").GetGuid());
            var symbols=(await mcp.Request("tools/call",new{name="find_symbols",arguments=new{repositoryId=repo.Id,query="M"}})).GetProperty("structuredContent");
            Assert.Equal(key,Assert.Single(symbols.GetProperty("results").EnumerateArray()).GetProperty("key").GetString());
            var definition=(await mcp.Request("tools/call",new{name="get_definition",arguments=new{repositoryId=repo.Id,symbolKey=key}})).GetProperty("structuredContent");
            Assert.Equal("A.cs",Assert.Single(definition.GetProperty("results").EnumerateArray()).GetProperty("path").GetString());
            var context=(await mcp.Request("tools/call",new{name="get_code_context",arguments=new{repositoryId=repo.Id,symbolKey=key}})).GetProperty("structuredContent");
            Assert.Equal("M\n",Assert.Single(context.GetProperty("results").GetProperty("excerpts").EnumerateArray()).GetProperty("text").GetString());
            await File.AppendAllTextAsync(Path.Combine(root,"A.cs"),"changed");
            var changed=await Explore(repo.Id,newer.Id,"changed");
            Assert.Equal("partial",changed.GetProperty("status").GetString());
            Assert.Empty(changed.GetProperty("results").GetString()!);
            var stale=(await mcp.Request("tools/call",new{name="get_code_context",arguments=new{repositoryId=repo.Id,symbolKey=key}})).GetProperty("structuredContent");
            Assert.Equal("partial",stale.GetProperty("status").GetString());
            Assert.Equal("stale",Assert.Single(stale.GetProperty("results").GetProperty("excerpts").EnumerateArray()).GetProperty("status").GetString());
        } finally { Directory.Delete(root,true); }
    }
}
