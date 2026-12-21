using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CodeGraph.Domain;
using CodeGraph.Mcp;

namespace CodeGraph.UnitTests;

public sealed class McpTests
{
    [Fact]
    public void AllowlistRequiresExplicitRepositoryIds()
    {
        Assert.Throws<ArgumentException>(()=>RepositoryAllowlist.Parse(null));
        Assert.Throws<FormatException>(()=>RepositoryAllowlist.Parse("not-a-guid"));
        var id=Guid.NewGuid();
        var scope=RepositoryAllowlist.Parse($"{id},{id}");
        Assert.Single(scope.Ids);
        Assert.True(scope.Contains(id));
        Assert.False(scope.Contains(Guid.NewGuid()));
    }

    [Fact]
    public async Task ContextChecksHashAndBounds()
    {
        var temp=Path.GetTempPath();
        if (OperatingSystem.IsMacOS() && temp.StartsWith("/var/")) temp="/private"+temp;
        var root=Path.Combine(temp,"tcg-context-"+Guid.NewGuid());
        Directory.CreateDirectory(root);
        try {
            var code="class A {\r\n  string M()=>\"🚀\";\r\n}\r\n";
            var bytes=Encoding.UTF8.GetBytes(code);
            await File.WriteAllBytesAsync(Path.Combine(root,"A.cs"),bytes);
            var row=new OccurrenceHit("A.cs",new(1,9,1,10),1,"Utf16CodeUnitOffsetFromLineStart",Convert.ToHexString(SHA256.HashData(bytes)));
            var (full,truncated)=await GraphQueryService.ReadContextAsync(root,row,1000,default);
            Assert.Equal("ok",full.Status);
            Assert.Contains("🚀",full.Text);
            Assert.False(truncated);
            var (small,clipped)=await GraphQueryService.ReadContextAsync(root,row,10,default);
            Assert.True(clipped);
            Assert.True(small.Text!.Length<=10);
            await File.AppendAllTextAsync(Path.Combine(root,"A.cs"),"// changed");
            var (stale,_)=await GraphQueryService.ReadContextAsync(root,row,1000,default);
            Assert.Equal("stale",stale.Status);
            Assert.Null(stale.Text);
            var (unsafePath,_ignored)=await GraphQueryService.ReadContextAsync(root,row with {Path="../secret.cs"},1000,default);
            Assert.Equal("unavailable",unsafePath.Status);
            Assert.Null(unsafePath.Text);
        } finally {Directory.Delete(root,true);}
    }

    [Fact]
    public async Task StdioProtocolAdvertisesOnlyReadOnlyToolsAndDeniesUnauthorizedRepo()
    {
        var id=Guid.NewGuid();
        await using var session=await McpSession.Start(id,"Host=127.0.0.1;Port=1;Database=unreachable;Username=none;Timeout=1");
        var tools=await session.Request("tools/list",new{});
        var list=tools.GetProperty("tools").EnumerateArray().ToArray();
        Assert.Equal(new[]{"analyze_impact","explore_code","find_references","find_related_tests","find_symbols","get_callees","get_callers","get_code_context","get_definition","get_implementations","index_status","list_repositories"},list.Select(t=>t.GetProperty("name").GetString()).Order().ToArray());
        Assert.All(list,t=>Assert.True(t.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean()));
        var denied=await session.Request("tools/call",new {name="index_status",arguments=new{repositoryId=Guid.NewGuid()}});
        Assert.Equal("unauthorized",denied.GetProperty("structuredContent").GetProperty("status").GetString());
        var backend = await session.Request("tools/call",new {name="index_status",arguments=new{repositoryId=id}});
        var failure = backend.GetProperty("structuredContent");
        Assert.Equal("backend_error", failure.GetProperty("status").GetString());
        Assert.DoesNotContain("127.0.0.1", backend.GetRawText());
        Assert.DoesNotContain("unreachable", backend.GetRawText());
        var invalid = await session.Request("tools/call",new {name="index_status",arguments=new{repositoryId="bad-id"}});
        Assert.True(invalid.GetProperty("isError").GetBoolean());
        Assert.DoesNotContain(AppContext.BaseDirectory, invalid.ToString());
        var emptyKey = await session.Request("tools/call",new {name="get_definition",arguments=new{repositoryId=id,symbolKey=" "}});
        Assert.Equal("invalid_input",emptyKey.GetProperty("structuredContent").GetProperty("status").GetString());
    }
}

internal sealed class McpSession : IAsyncDisposable
{
    private readonly Process process;
    private readonly Task<string> errors;
    private readonly CancellationTokenSource timeout=new(TimeSpan.FromSeconds(30));
    private int id;
    private McpSession(Process p){process=p;errors=p.StandardError.ReadToEndAsync();}
    public static async Task<McpSession> Start(Guid repo,string? connection,string? tursoPath=null)
    {
        var dir=AppContext.BaseDirectory;
        var testAssembly=typeof(McpTests).Assembly.GetName().Name!;
        var start=new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH")??"dotnet"){
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false,CreateNoWindow=true};
        // Use the test dependency graph, which includes the referenced host and all dependencies.
        foreach(var arg in new[]{"exec","--runtimeconfig",Path.Combine(dir,testAssembly+".runtimeconfig.json"),"--depsfile",Path.Combine(dir,testAssembly+".deps.json"),Path.Combine(dir,"CodeGraph.Mcp.dll")}) start.ArgumentList.Add(arg);
        start.Environment.Remove("TCG_CONNECTION_STRING");
        start.Environment.Remove("TCG_TURSO_PATH");
        if(connection!=null) start.Environment["TCG_CONNECTION_STRING"]=connection;
        if(tursoPath!=null) start.Environment["TCG_TURSO_PATH"]=tursoPath;
        start.Environment["TCG_MCP_REPOSITORIES"]=repo.ToString();
        var session=new McpSession(Process.Start(start)??throw new InvalidOperationException("Failed to start MCP process."));
        try {
            var init=await session.Request("initialize",new {protocolVersion="2025-11-25",capabilities=new{},clientInfo=new{name="CodeGraph test",version="1.0"}});
            Assert.Equal("Tainosoft.CodeGraph",init.GetProperty("serverInfo").GetProperty("name").GetString());
            await session.Send(new{jsonrpc="2.0",method="notifications/initialized"});
            return session;
        }catch {await session.DisposeAsync();throw;}
    }
    private async Task Send(object message)
    {
        await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(),timeout.Token);
        await process.StandardInput.FlushAsync(timeout.Token);
    }
    public async Task<JsonElement> Request(string method,object args)
    {
        var requestId=++id;
        await Send(new{jsonrpc="2.0",id=requestId,method,@params=args});
        while(true)
        {
            var line=await process.StandardOutput.ReadLineAsync(timeout.Token);
            if(line is null) throw new InvalidOperationException("MCP process closed stdout.");
            using var json=JsonDocument.Parse(line); // also verifies that stdout contains only protocol JSON
            var root=json.RootElement;
            if(!root.TryGetProperty("id",out var returned)||returned.ValueKind!=JsonValueKind.Number||returned.GetInt32()!=requestId) continue;
            if(root.TryGetProperty("error",out var error)) throw new InvalidOperationException("MCP protocol error: "+error.GetRawText());
            return root.GetProperty("result").Clone();
        }
    }
    public async ValueTask DisposeAsync()
    {
        try {
            process.StandardInput.Close();
            using var exitTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try {await process.WaitForExitAsync(exitTimeout.Token);} catch(OperationCanceledException){process.Kill(entireProcessTree:true);await process.WaitForExitAsync();}
            await errors;
        } finally {process.Dispose();timeout.Dispose();}
    }
}
