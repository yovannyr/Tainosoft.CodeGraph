# Tainosoft CodeGraph
Local-first code intelligence for the Tainosoft Software Factory. **0.2 alpha**. See [acceptance evidence](docs/specs/Status.md) and [12 paired benchmark results](docs/benchmarks/2026-12-21-results.md). [Preloaded CodeGraph](docs/benchmarks/2026-12-21-preload.md) saved 56.62% and 58.09% of total input tokens in two read-only task sets. Earlier interactive runs used more input tokens. This implementation imports C# and Rust SCIP protobuf indexes into Turso Embedded or PostgreSQL and exposes a local CLI for repository registration, index publishing, symbols and references. No Google Cloud account or LLM API key required.

## Prerequisites
- .NET 11 SDK (11.0.100 used in development).
- A writable local directory for Turso Embedded, or PostgreSQL 17 with WSLC Compose or Docker Compose.
- An independently generated SCIP artifact (e.g. scip-dotnet); the indexer itself is not bundled or executed by TCG. Review the external indexer, since build scripts and tooling can execute code.

## Quickstart (PowerShell on Windows; analogous environment exports on macOS/Linux)

Choose exactly one backend for the CLI, MCP and HTTP hosts. For **Turso Embedded** use a dedicated local file outside your repositories. The native Turso engine ships with the .NET provider. No service, account or network sync is needed.

```powershell
$env:TCG_CONNECTION_STRING = $null
$dir = Join-Path $env:LOCALAPPDATA "Tainosoft/CodeGraph"
New-Item -ItemType Directory -Force -Path $dir | Out-Null
$env:TCG_TURSO_PATH = Join-Path $dir "graph.db"
```

Use the same absolute path in every process. Protect the directory as source code. All hosts need write access for the adjacent lock file. CodeGraph serializes access per database across local processes and waits up to 30 seconds for the lock. Avoid network drives, path aliases and other database clients. Stop all hosts before copying the database and its sidecar files. Each database has its own registrations and history. Register and reindex when switching backends.

For **PostgreSQL** use this alternative setup.

```powershell
$env:TCG_TURSO_PATH = $null
$env:TCG_DB_PASSWORD = "REPLACE_WITH_A_LOCAL_STRONG_PASSWORD"
docker compose up -d --wait
# With WSLC use the following two commands instead and wait for readiness.
# wslc-compose -p tcg up -d
# wslc exec tcg-postgres-1 pg_isready -U codegraph -d codegraph
$env:TCG_CONNECTION_STRING = "Host=127.0.0.1;Port=54329;Database=codegraph;Username=codegraph;Password=$env:TCG_DB_PASSWORD"
```

Then initialize the selected store and import an approved repository.

```powershell
dotnet build Tainosoft.CodeGraph.slnx
dotnet run --project src/CodeGraph.Cli -- migrate
dotnet run --project src/CodeGraph.Cli -- repo add --path "D:\Repos\VertexBPMN"
# Copy Id from JSON:
$repo = "REPLACE_WITH_REPOSITORY_UUID"
# Generate fresh index.scip for that exact physical repository root using a trusted indexer.
dotnet run --project src/CodeGraph.Cli -- index --repo $repo --scip "D:\Repos\VertexBPMN\index.scip"
dotnet run --project src/CodeGraph.Cli -- status --repo $repo
dotnet run --project src/CodeGraph.Cli -- symbols --repo $repo --query Engine
# Copy exact Key from returned symbol:
dotnet run --project src/CodeGraph.Cli -- references --repo $repo --symbol "REPLACE_WITH_SYMBOL_KEY"
```

All commands return JSON except help and errors. A reference result with roles bit 1 is a definition, not a usage. Ranges are half-open, zero-based, normalized to UTF-16 columns with source bounds checks; older C# SCIP indexes without a position encoding are interpreted as UTF-16. The published snapshot is immutable; its fingerprint covers imported file contents at import time, **not proof** that the indexer indexed those exact versions. Generate the artifact immediately before importing, without changing source. The Git manifest also records tracked source/config hashes and HEAD; use freshness to compare it. It is not evidence that the external compiler indexed exactly those inputs. The CLI imports local SCIP artifacts; the separate read-only MCP host queries them.

## Codex MCP server (local stdio)

Publish the host to a stable directory:

```sh
dotnet publish src/CodeGraph.Mcp -c Release -o ./publish/mcp
```

Set `TCG_TURSO_PATH` for Turso or `TCG_CONNECTION_STRING` for PostgreSQL in the environment used to launch Codex (prefer a dedicated PostgreSQL account with SELECT-only permissions). Set `TCG_MCP_REPOSITORIES` to a comma-separated list of explicitly approved repository UUIDs from the CLI. No empty or wildcard allowlists are accepted. Do not commit credentials or put them in the command line.

Use absolute paths to the published host and dotnet executable on your machine, for example:

```sh
codex mcp add tainosoft-codegraph -- dotnet /absolute/path/publish/mcp/CodeGraph.Mcp.dll
codex mcp list
```

Ensure the environment variables are passed to the child process (Codex config supports `env_vars` for inherited named variables when required):

```toml
[mcp_servers.tainosoft-codegraph]
command = "dotnet"
args = ["/absolute/path/publish/mcp/CodeGraph.Mcp.dll"]
# For PostgreSQL replace TCG_TURSO_PATH with TCG_CONNECTION_STRING.
env_vars = ["TCG_TURSO_PATH", "TCG_MCP_REPOSITORIES"]
```

Available core read-only tools: `list_repositories`, `index_status`, `find_symbols`, `get_definition`, `find_references`, `get_code_context`. Responses include status, snapshot ID, warnings and truncation. Pass the snapshot ID from status to pin subsequent calls, and pass an exact symbol key from search. Additional tools: get_implementations, get_callers, get_callees, analyze_impact and find_related_tests. They return partial, bounded explicit graph evidence; references are not inferred call edges. Context returns only definition snippets (maximum 12,000 characters, at most 5 results) if the local source hash matches the indexed bytes; stale/unavailable files return status and no text. Use the CLI freshness command for worktree manifest comparison. The local process runs as the invoking OS user: do not expose it remotely; protect its approved working trees against concurrent untrusted filesystem changes, use least-privilege storage credentials. Code text is untrusted data.

## Preload source for read-only exploration

For repeated local investigations, see [compact retrieval and the private snapshot cache](docs/benchmarks/CompactSource.md).

Use `explore_code` with `repositoryId`, a short `query` (up to 1,024
characters) and a pinned `snapshotId`. The default budget is 12,000
characters. Choose `maxChars` between 256 and 20,000. The tool ranks
lexical matches in indexed files and returns numbered, hash-verified
source from up to six files. Results can omit relevant lines. Use
symbol and reference tools for precise semantic questions.

With the same storage and allowlist environment as the MCP host, prepare
the first prompt locally before calling an agent.

```sh
python3 scripts/context_prompt.py --host /absolute/path/CodeGraph.Mcp.dll --repo "$REPO_ID" --snapshot "$SNAPSHOT_ID" "How does the dispatcher select due timers?"
```

This prints the question and one untrusted source block to stdout. Only
send that block to an agent approved for the repository. The helper
rejects stale, partial, empty or mismatched results. Check freshness
before use. The tool scans up to 5,000 indexed documents, 4 MiB per file,
64 MiB total and 1.5 million lines. The scan can add latency on large
projects. See [measurements and limitations](docs/benchmarks/2026-12-21-preload.md).

## Refresh, Rust, benchmark and HTTP preview

- Run `freshness --repo <UUID>` to inspect Git manifest changes; `sync --repo <UUID> --scip <file>` publishes a fresh complete artifact.
- Offline external SCIP validation: [verify-artifact](docs/indexing/ArtifactVerification.md) checks independently defined symbol facts without running an indexer or database.
- Opt-in C# CALLS enrichment: pass `--roslyn-manifest <json>` to index/sync; see [configuration](docs/indexing/Roslyn.md).
- Generate Rust SCIP using a reviewed rust-analyzer installation for the exact Cargo workspace root; `cargo test --locked --all-features` describes the fixture test command. The two-crate fixture passed with rust-analyzer 1.100.1.
- Benchmark: [paired protocol](docs/benchmarks/Protocol.md); `python3 scripts/benchmark.py observed.jsonl`.
- HTTP preview: [Linux deployment and security](docs/deployment/Linux.md).

## Test
```sh
dotnet test Tainosoft.CodeGraph.slnx
dotnet test fixtures/dotnet/Fixture.slnx
# Optional: use ONLY a disposable PostgreSQL test database.
# Set TCG_TEST_CONNECTION_STRING to its connection string, then run tests again.
```
The database test verifies repeated migration, publishing, reference lookup and rollback of an invalid snapshot. CI defines an additional PostgreSQL service job.

The fixture contains two production projects plus a test project, overloaded methods, interface and Unicode. Unit tests use both constructed protobuf messages and an independent Roslyn compiler-derived SCIP fixture validating overloads and cross-project references. See the [real external scip-dotnet fixture check](docs/indexing/ArtifactVerification.md). Follow the [official scip-dotnet docs](https://github.com/sourcegraph/scip-dotnet) to generate SCIP on a trusted dev machine; artifact must be rooted at the registered directory.

## Limits
Local CLI with explicitly registered Git roots; C# and Rust SCIP (Rust requires explicit encoding); artifact capped at 128 MiB and source files 4 MiB (bounded reads), 1 KiB UTF-8 symbol key/path limits for PostgreSQL composite indexes, semantic fact limits; in-memory protobuf parse; no automatic indexer execution. Full semantic regeneration with incremental publication on both backends. Unchanged semantic buckets are copied inside the database, changed buckets imported; immutable snapshots retain physical rows, no disk deduplication claimed. Optional static CALLS enrichment is available with an explicit trusted compilation manifest (see [Roslyn preview](docs/indexing/Roslyn.md)); automatic project discovery and runtime dispatch are unsupported; test candidates are heuristic. Actual rust-analyzer compatibility verified on a two-crate fixture with Rust 1.100.1; broader project compatibility remains open. HTTP preview is loopback-only with a single service principal per instance. External symbols are inferred by absence of a local definition. Output limits are hit-count limits rather than token limits. The database is configured for local development; production deployment and multi-tenant authentication are not yet verified.

## Architecture / provenance
See [specification](docs/specs/Specification.md), [status](docs/specs/Status.md) and [decisions](docs/architecture/Decisions.md). The SCIP schema is redistributed under Apache-2.0 in src/CodeGraph.Indexing.Scip/Protocol; the message Descriptor was renamed SymbolDescriptor for C# generation (wire tags unchanged). Upstream: https://github.com/scip-code/scip/blob/main/scip.proto.
