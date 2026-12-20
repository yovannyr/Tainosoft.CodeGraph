using System.Text.Json;
using CodeGraph.Indexing.Scip;
using CodeGraph.Storage.Postgres;
using Npgsql;

static void Print(object? value) => Console.WriteLine(JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
if (args.Length == 0 || args[0] is "-h" or "--help")
{
    Console.WriteLine("tcg migrate | repo add --path <root> | index --repo <uuid> --scip <file> | status --repo <uuid> | symbols --repo <uuid> --query <text> | references --repo <uuid> --symbol <key>");
    return 0;
}
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
var ct = cts.Token;
string Get(string option)
{
    var i = Array.IndexOf(args, option);
    if (i < 0 || i + 1 >= args.Length) throw new ArgumentException($"Missing {option}");
    return args[i+1];
}
Guid RepositoryId() => Guid.Parse(Get("--repo"));
try
{
    var connection = Environment.GetEnvironmentVariable("TCG_CONNECTION_STRING") ?? throw new InvalidOperationException("Set TCG_CONNECTION_STRING.");
    await using var source = NpgsqlDataSource.Create(connection);
    var store = new PostgresGraphStore(source);
    switch (args[0])
    {
        case "migrate": await store.MigrateAsync(ct); Print(new { status = "ok" }); break;
        case "repo" when args.Length > 1 && args[1] == "add":
            var repo = await store.RegisterAsync(Get("--path"), ct); Print(new { repo.Id }); break;
        case "index":
            var registered = await store.GetRepositoryAsync(RepositoryId(),ct);
            var snapshot = await ScipImporter.ImportAsync(registered, Get("--scip"),ct);
            await store.PublishAsync(snapshot,ct);
            Print(await store.StatusAsync(registered.Id,ct)); break;
        case "status":
            Print(await store.StatusAsync(RepositoryId(),ct) ?? throw new InvalidOperationException("No published index.")); break;
        case "symbols": Print(await store.FindSymbolsAsync(RepositoryId(),Get("--query"),20,ct)); break;
        case "references": Print(await store.FindOccurrencesAsync(RepositoryId(),Get("--symbol"),100,ct)); break;
        default: throw new ArgumentException("Unknown command. Run --help.");
    }
    return 0;
}
catch (OperationCanceledException) { Console.Error.WriteLine("Cancelled."); return 130; }
catch (Exception e) { Console.Error.WriteLine($"TCG error ({e.GetType().Name}): {e.Message}"); return 1; }
