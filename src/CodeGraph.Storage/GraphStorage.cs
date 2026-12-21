using CodeGraph.Application;
using CodeGraph.Storage.Postgres;
using CodeGraph.Storage.Turso;
using Npgsql;

namespace CodeGraph.Storage;

public sealed class GraphStorage : IAsyncDisposable
{
    private readonly NpgsqlDataSource? source;
    public ICodeGraphStore Store { get; }

    private GraphStorage(string? path, string? connection)
    {
        if (string.IsNullOrWhiteSpace(path) == string.IsNullOrWhiteSpace(connection))
            throw new InvalidOperationException("Set exactly one of TCG_TURSO_PATH or TCG_CONNECTION_STRING.");
        if (!string.IsNullOrWhiteSpace(path))
            Store = new TursoGraphStore(path);
        else
        {
            source = NpgsqlDataSource.Create(connection!);
            Store = new PostgresGraphStore(source);
        }
    }

    public static GraphStorage Open() => new(Environment.GetEnvironmentVariable("TCG_TURSO_PATH"),
        Environment.GetEnvironmentVariable("TCG_CONNECTION_STRING"));

    public ValueTask DisposeAsync() => source?.DisposeAsync() ?? ValueTask.CompletedTask;
}
