using CodeGraph.Application;
using CodeGraph.Mcp;
using CodeGraph.Storage.Postgres;
using CodeGraph.Server;
using Npgsql;

var connection=Environment.GetEnvironmentVariable("TCG_CONNECTION_STRING") ?? throw new InvalidOperationException("Set TCG_CONNECTION_STRING.");
var scope=RepositoryAllowlist.Parse(Environment.GetEnvironmentVariable("TCG_MCP_REPOSITORIES"));
var token=new ServerToken(Environment.GetEnvironmentVariable("TCG_HTTP_TOKEN"));
var builder=WebApplication.CreateBuilder(args);
var port=int.TryParse(Environment.GetEnvironmentVariable("TCG_HTTP_PORT"),out var p)?p:5080;
builder.WebHost.ConfigureKestrel(o=>{o.ListenLocalhost(port);o.Limits.MaxRequestBodySize=65536;});
builder.Services.AddSingleton(_=>NpgsqlDataSource.Create(connection));
builder.Services.AddSingleton<ICodeGraphStore,PostgresGraphStore>();
ServerHost.AddReadOnlyServices(builder,scope);
var app=builder.Build();
ServerHost.MapReadOnlyEndpoints(app,token);
await app.RunAsync();
