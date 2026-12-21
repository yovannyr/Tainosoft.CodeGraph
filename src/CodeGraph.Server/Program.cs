using CodeGraph.Application;
using CodeGraph.Mcp;
using CodeGraph.Storage;
using CodeGraph.Server;

var scope=RepositoryAllowlist.Parse(Environment.GetEnvironmentVariable("TCG_MCP_REPOSITORIES"));
var token=new ServerToken(Environment.GetEnvironmentVariable("TCG_HTTP_TOKEN"));
var builder=WebApplication.CreateBuilder(args);
var port=int.TryParse(Environment.GetEnvironmentVariable("TCG_HTTP_PORT"),out var p)?p:5080;
builder.WebHost.ConfigureKestrel(o=>{o.ListenLocalhost(port);o.Limits.MaxRequestBodySize=65536;});
await using var storage = GraphStorage.Open();
builder.Services.AddSingleton(storage.Store);
ServerHost.AddReadOnlyServices(builder,scope);
var app=builder.Build();
ServerHost.MapReadOnlyEndpoints(app,token);
await app.RunAsync();
