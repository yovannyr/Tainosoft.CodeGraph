using CodeGraph.Application;
using CodeGraph.Mcp;
using CodeGraph.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

try
{
    var allowed = RepositoryAllowlist.Parse(Environment.GetEnvironmentVariable("TCG_MCP_REPOSITORIES"));
    var builder = Host.CreateApplicationBuilder(args);
    builder.Logging.ClearProviders();
    builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
    builder.Services.AddSingleton(allowed);
    await using var storage = GraphStorage.Open();
    builder.Services.AddSingleton(storage.Store);
    builder.Services.AddSingleton<GraphQueryService>();
    builder.Services.AddMcpServer(options =>
    {
        options.ServerInfo = new() { Name = "Tainosoft.CodeGraph", Version = "0.2.0-alpha" };
    }).WithStdioServerTransport().WithTools<GraphTools>();
    using var host = builder.Build();
    await host.RunAsync();
    return 0;
}
catch (Exception e)
{
    // Do not leak connection strings or local paths through MCP stdout/stderr.
    Console.Error.WriteLine($"CodeGraph MCP startup failed ({e.GetType().Name}). Check the connection and repository allowlist configuration.");
    return 1;
}
