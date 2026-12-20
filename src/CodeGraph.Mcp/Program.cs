using CodeGraph.Application;
using CodeGraph.Mcp;
using CodeGraph.Storage.Postgres;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using Npgsql;

try
{
    var connection = Environment.GetEnvironmentVariable("TCG_CONNECTION_STRING");
    if (string.IsNullOrWhiteSpace(connection)) throw new InvalidOperationException("Set TCG_CONNECTION_STRING.");
    var allowed = RepositoryAllowlist.Parse(Environment.GetEnvironmentVariable("TCG_MCP_REPOSITORIES"));
    var builder = Host.CreateApplicationBuilder(args);
    builder.Logging.ClearProviders();
    builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
    builder.Services.AddSingleton(allowed);
    builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connection));
    builder.Services.AddSingleton<ICodeGraphStore,PostgresGraphStore>();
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
