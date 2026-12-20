using CodeGraph.Application;
using CodeGraph.Mcp;
using ModelContextProtocol.AspNetCore;
using System.Net;
using System.Threading.RateLimiting;

namespace CodeGraph.Server;

public static class ServerHost
{
    public static void AddReadOnlyServices(WebApplicationBuilder builder,RepositoryAllowlist scope)
    {
        builder.Services.AddSingleton(scope);
        builder.Services.AddSingleton<GraphQueryService>();
        builder.Services.AddMcpServer(o=>o.ServerInfo=new(){Name="Tainosoft.CodeGraph",Version="0.3.0-alpha"})
            .WithHttpTransport(o=>o.SessionMode=HttpServerSessionMode.Stateless).WithTools<GraphTools>();
        builder.Services.AddRateLimiter(o=>{o.RejectionStatusCode=429;o.GlobalLimiter=PartitionedRateLimiter.Create<HttpContext,string>(_=>
            RateLimitPartition.GetFixedWindowLimiter("principal",_=>new(){PermitLimit=120,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));});
    }

    private static IResult ToHttp<T>(QueryResult<T> result) => Results.Json(result,statusCode:result.Status switch
    {
        "unauthorized"=>403,"invalid_input"=>400,"missing_index"=>404,_=>200
    });

    public static void MapReadOnlyEndpoints(WebApplication app,ServerToken token)
    {
        app.Use(async (ctx,next)=>{
            if(ctx.Connection.RemoteIpAddress is not { } address || !IPAddress.IsLoopback(address) || ctx.Request.Headers.ContainsKey("Origin"))
            {ctx.Response.StatusCode=403;return;}
            if(!token.Matches(ctx.Request.Headers.Authorization.ToString()))
            {ctx.Response.StatusCode=401;ctx.Response.Headers.WWWAuthenticate="Bearer";return;}
            await next(ctx);
        });
        app.UseRateLimiter();
        app.MapMcp("/mcp");
        app.MapGet("/api/repositories",async (GraphQueryService q,CancellationToken ct)=>ToHttp(await q.ListRepositories(ct)));
        app.MapGet("/api/repositories/{repo:guid}/status",async (Guid repo,Guid? snapshotId,GraphQueryService q,CancellationToken ct)=>ToHttp(await q.Status(repo,snapshotId,ct)));
        app.MapGet("/api/repositories/{repo:guid}/symbols",async (Guid repo,string query,int? limit,Guid? snapshotId,GraphQueryService q,CancellationToken ct)=>ToHttp(await q.Symbols(repo,query,limit??10,snapshotId,ct)));
    }
}
