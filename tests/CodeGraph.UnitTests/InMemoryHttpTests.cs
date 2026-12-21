using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CodeGraph.Application;
using CodeGraph.Domain;
using CodeGraph.Mcp;
using CodeGraph.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace CodeGraph.UnitTests;

public sealed class InMemoryHttpTests
{
    [Fact]
    public async Task StreamableHttpAndRestRequireTokenAndEnforceScope()
    {
        var repo=Guid.NewGuid();
        var stub=new StubStore(repo);
        await Verify(repo,stub,stub.Snapshot.SnapshotId);
    }

    [Fact]
    public async Task TursoSupportsStreamableHttpAndRest()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new CodeGraph.Storage.Turso.TursoGraphStore(Path.Combine(dir.FullName,"graph.db"));
            await store.MigrateAsync(default);
            var repo = await store.RegisterAsync(dir.FullName,default);
            var snapshot = Guid.NewGuid();
            await store.PublishAsync(new(snapshot,repo.Id,"abc","test","def",[],[],[],[]),default);
            await Verify(repo.Id,store,snapshot);
        }
        finally { dir.Delete(true); }
    }

    private static async Task Verify(Guid repo, ICodeGraphStore store, Guid snapshot)
    {
        var denied=Guid.NewGuid();var token=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
        var builder=WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<ICodeGraphStore>(store);
        ServerHost.AddReadOnlyServices(builder,new RepositoryAllowlist([repo]));
        await using var app=builder.Build();
        // Simulates connection metadata of the trusted loopback listener without binding a socket.
        app.Use(async(ctx,next)=>{ctx.Connection.RemoteIpAddress=IPAddress.Loopback;await next(ctx);});
        ServerHost.MapReadOnlyEndpoints(app,new ServerToken(token));
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));var ct=timeout.Token;
        await app.StartAsync(ct);
        using var client=app.GetTestClient();
        client.DefaultRequestHeaders.Accept.Add(new("application/json"));
        client.DefaultRequestHeaders.Accept.Add(new("text/event-stream"));
        using(var unauthenticated=await client.GetAsync("/api/repositories",ct))
            Assert.Equal(HttpStatusCode.Unauthorized,unauthenticated.StatusCode);
        using(var unauthenticated=await client.PostAsJsonAsync("/mcp",new{jsonrpc="2.0",id=1,method="tools/list"},ct))
            Assert.Equal(HttpStatusCode.Unauthorized,unauthenticated.StatusCode);
        client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",token);
        using(var forbidden=await client.GetAsync($"/api/repositories/{denied}/status",ct))
            Assert.Equal(HttpStatusCode.Forbidden,forbidden.StatusCode);
        if (store is StubStore counter) Assert.Equal(0,counter.Reads);
        using(var allowed=await client.GetAsync($"/api/repositories/{repo}/status",ct))
        {
            Assert.Equal(HttpStatusCode.OK,allowed.StatusCode);
            using var json=JsonDocument.Parse(await allowed.Content.ReadAsStringAsync(ct));
            Assert.Equal("ok",json.RootElement.GetProperty("status").GetString());
        }
        client.DefaultRequestHeaders.Add("Origin","https://untrusted.example.invalid");
        using(var forbidden=await client.GetAsync("/api/repositories",ct))
            Assert.Equal(HttpStatusCode.Forbidden,forbidden.StatusCode);
        client.DefaultRequestHeaders.Remove("Origin");
        async Task<string> Rpc(object message)
        {
            using var response=await client.PostAsJsonAsync("/mcp",message,ct);
            var body=await response.Content.ReadAsStringAsync(ct);
            Assert.True(response.IsSuccessStatusCode,body);
            return body;
        }
        var init=await Rpc(new{jsonrpc="2.0",id=1,method="initialize",@params=new{protocolVersion="2025-11-25",capabilities=new{},clientInfo=new{name="CodeGraph test",version="1"}}});
        Assert.Contains("Tainosoft.CodeGraph",init);
        client.DefaultRequestHeaders.Add("MCP-Protocol-Version","2025-11-25");
        var list=await Rpc(new{jsonrpc="2.0",id=2,method="tools/list",@params=new{}});
        Assert.Contains("index_status",list);
        var stub=store as StubStore;
        var reads=stub?.Reads;
        var rejection=await Rpc(new{jsonrpc="2.0",id=3,method="tools/call",@params=new{name="index_status",arguments=new{repositoryId=denied}}});
        Assert.Contains("unauthorized",rejection);
        Assert.Equal(reads,stub?.Reads);
        var success=await Rpc(new{jsonrpc="2.0",id=4,method="tools/call",@params=new{name="index_status",arguments=new{repositoryId=repo}}});
        Assert.Contains(snapshot.ToString(),success,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(reads+1,stub?.Reads);
    }
    private sealed class StubStore(Guid allowed):ICodeGraphStore
    {
        public int Reads {get;private set;}
        public SnapshotStatus Snapshot {get;}=new(Guid.NewGuid(),"fixture","test",DateTime.UtcNow,1,1,1);
        public Task<SnapshotStatus?> StatusAsync(Guid id,CancellationToken ct){Reads++;if(id!=allowed)throw new InvalidOperationException("ACL bypass");return Task.FromResult<SnapshotStatus?>(Snapshot);}
        public Task<SnapshotStatus?> SnapshotAsync(Guid id,Guid snapshot,CancellationToken ct)=>StatusAsync(id,ct);
        public Task<IReadOnlyList<DocumentFact>> DocumentsAtAsync(Guid repo,Guid snapshot,int limit,CancellationToken ct)=>throw new NotSupportedException();
        public Task MigrateAsync(CancellationToken ct)=>throw new NotSupportedException();
        public Task<Repository> RegisterAsync(string root,CancellationToken ct)=>throw new NotSupportedException();
        public Task<Repository> GetRepositoryAsync(Guid id,CancellationToken ct)=>throw new NotSupportedException();
        public Task PublishAsync(GraphSnapshot s,CancellationToken ct)=>throw new NotSupportedException();
        public Task PublishIfCurrentAsync(GraphSnapshot s,Guid? expected,CancellationToken ct)=>throw new NotSupportedException();
        public Task<WorktreeManifest?> ManifestAsync(Guid repo,Guid snapshot,CancellationToken ct)=>throw new NotSupportedException();
        public Task<IReadOnlyList<string>> DefinitionKeysInPathsAsync(Guid repo,Guid snapshot,string[] paths,int limit,CancellationToken ct)=>throw new NotSupportedException();
        public Task<IReadOnlyList<RelationshipFact>> RelationshipsAtAsync(Guid repo,Guid snapshot,string key,bool reverse,string[] kinds,int limit,CancellationToken ct)=>throw new NotSupportedException();
        public Task<IReadOnlyList<SymbolHit>> FindSymbolsAtAsync(Guid repo,Guid snapshot,string query,int limit,CancellationToken ct)=>throw new NotSupportedException();
        public Task<IReadOnlyList<OccurrenceHit>> FindOccurrencesAtAsync(Guid repo,Guid snapshot,string key,bool? definitions,int limit,CancellationToken ct)=>throw new NotSupportedException();
        public Task<IReadOnlyList<SymbolHit>> FindSymbolsAsync(Guid repo,string query,int limit,CancellationToken ct)=>throw new NotSupportedException();
        public Task<IReadOnlyList<OccurrenceHit>> FindOccurrencesAsync(Guid repo,string key,int limit,CancellationToken ct)=>throw new NotSupportedException();
    }
}
