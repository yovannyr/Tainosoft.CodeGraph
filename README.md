# Tainosoft CodeGraph
Local-first code intelligence for the Tainosoft Software Factory. **0.1 alpha / SPEC-01–02 in progress.** This implementation imports C# SCIP protobuf indexes into PostgreSQL and exposes a local CLI for repository registration, index publishing, symbols and references. No Google Cloud account or LLM API key required.

## Prerequisites
- .NET 11 SDK (11.0.100 used in development).
- Docker Compose / PostgreSQL 17.
- An independently generated SCIP artifact (e.g. scip-dotnet); the indexer itself is not bundled or executed by TCG. Review the external indexer, since build scripts and tooling can execute code.

## Quickstart (PowerShell on Windows; analogous environment exports on macOS/Linux)

```powershell
$env:TCG_DB_PASSWORD = "REPLACE_WITH_A_LOCAL_STRONG_PASSWORD"
docker compose up -d --wait
$env:TCG_CONNECTION_STRING = "Host=127.0.0.1;Port=54329;Database=codegraph;Username=codegraph;Password=$env:TCG_DB_PASSWORD"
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

All commands return JSON except help and errors. A reference result with roles bit 1 is a definition, not a usage. Ranges are half-open, zero-based, normalized to UTF-16 columns with source bounds checks; older C# SCIP indexes without a position encoding are interpreted as UTF-16. The published snapshot is immutable; its fingerprint covers imported file contents at import time, **not proof** that the indexer indexed those exact versions. Generate the artifact immediately before importing, without changing source. Freshness/Git tracking is SPEC-04. This is a local CLI, not an MCP server yet.

## Test
```sh
dotnet test Tainosoft.CodeGraph.slnx
dotnet test fixtures/dotnet/Fixture.slnx
# Optional: use ONLY a disposable PostgreSQL test database.
# Set TCG_TEST_CONNECTION_STRING to its connection string, then run tests again.
```
The database test verifies repeated migration, publishing, reference lookup and rollback of an invalid snapshot. CI defines an additional PostgreSQL service job.

The fixture contains two production projects plus a test project, overloaded methods, interface and Unicode. Unit tests use both constructed protobuf messages and an independent Roslyn compiler-derived SCIP fixture validating overloads and cross-project references. External scip-dotnet compatibility remains pending. Follow the [official scip-dotnet docs](https://github.com/sourcegraph/scip-dotnet) to generate SCIP on a trusted dev machine; artifact must be rooted at the registered directory.

## Limits
Local CLI with explicitly registered roots only; C# files only; artifact capped at 128 MiB and source files 4 MiB; in-memory parse (later streaming); no automatic indexer execution, no full Git ignore policy, no live freshness checks, no CALLS/test impact inference, no MCP/HTTP, no Rust yet. External symbols are inferred by absence of a local definition. Output limits are hit-count limits rather than token limits. The database is configured for local development; production authentication, ACL and resource controls are not yet implemented.

## Architecture / provenance
See [specification](docs/specs/Specification.md), [status](docs/specs/Status.md) and [decisions](docs/architecture/Decisions.md). The SCIP schema is redistributed under Apache-2.0 in src/CodeGraph.Indexing.Scip/Protocol; the message Descriptor was renamed SymbolDescriptor for C# generation (wire tags unchanged). Upstream: https://github.com/scip-code/scip/blob/main/scip.proto.
