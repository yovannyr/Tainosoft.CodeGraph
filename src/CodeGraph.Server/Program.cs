using CodeGraph.Application;
using CodeGraph.Mcp;
using CodeGraph.Storage.Postgres;
using CodeGraph.Server;
using ModelContextProtocol.AspNetCore;
using Npgsql;
using System.Net;
using System.Threading.RateLimiting;

var connection=Environment.GetEnvironmentVariable("TCG_CONNECTION_STRING") ?? throw new InvalidOperationException("Set TCG_CONNECTION_STRING.");
var scope=RepositoryAllowlist.Parse(Environment.GetEnvironmentVariable("TCG_MCP_REPOSITORIES"));
var token=new ServerToken(Environment.GetEnvironmentVariable("TCG_HTTP_TOKEN"));
var builder=WebApplication.CreateBuilder(args);
var port=int.TryParse(Environment.GetEnvironmentVariable("TCG_HTTP_PORT"),out var p)?p:5080;
builder.WebHost.ConfigureKestrel(o=>{o.ListenLocalhost(port);o.Limits.MaxRequestBodySize=65536;});
builder.Services.AddSingleton(scope);
builder.Services.AddSingleton(_=>NpgsqlDataSource.Create(connection));
builder.Services.AddSingleton<ICodeGraphStore,PostgresGraphStore>();
builder.Services.AddSingleton<GraphQueryService>();
builder.Services.AddMcpServer(o=>o.ServerInfo=new(){Name="Tainosoft.CodeGraph",Version="0.3.0-alpha"})
    .WithHttpTransport(o=>o.SessionMode=HttpServerSessionMode.Stateless).WithTools<GraphTools>();
builder.Services.AddRateLimiter(o=>{o.RejectionStatusCode=429;o.GlobalLimiter=PartitionedRateLimiter.Create<HttpContext,string>(_=>RateLimitPartition.GetFixedWindowLimiter("principal",_=>new(){PermitLimit=120,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));});
var app=builder.Build();
app.Use(async (ctx,next)=>{
    if(ctx.Connection.RemoteIpAddress is not { } address || !IPAddress.IsLoopback(address) || ctx.Request.Headers.ContainsKey("Origin"))
    {ctx.Response.StatusCode=403;return;}
    if(!token.Matches(ctx.Request.Headers.Authorization.ToString()))
    {ctx.Response.StatusCode=401;ctx.Response.Headers.WWWAuthenticate="Bearer";return;}
    await next(ctx);
});
app.UseRateLimiter();
app.MapMcp("/mcp");
app.MapGet("/api/repositories",(GraphQueryService q,CancellationToken ct)=>q.ListRepositories(ct));
app.MapGet("/api/repositories/{repo:guid}/status",(Guid repo,Guid? snapshotId,GraphQueryService q,CancellationToken ct)=>q.Status(repo,snapshotId,ct));
app.MapGet("/api/repositories/{repo:guid}/symbols",(Guid repo,string query,int? limit,Guid? snapshotId,GraphQueryService q,CancellationToken ct)=>q.Symbols(repo,query,limit??10,snapshotId,ct));
await app.RunAsync();
