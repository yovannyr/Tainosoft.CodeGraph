# Verified status — 2026-12-21

## Turso Embedded — 2026-12-21

The local adapter uses Turso.Data.Sqlite.Provider 0.8.3 with the native Turso engine and pooling disabled. Set only TCG_TURSO_PATH for local operation. PostgreSQL remains available via TCG_CONNECTION_STRING. The earlier workstation figures below apply to PostgreSQL.

In the [Turso prefetch comparison](../benchmarks/2026-12-21-preload.md), both projects passed the 30% total input target with 12/12 correct responses per arm. The opt-in profile increased summed session time by 21.8%. The interactive lookup comparison used 38.34% more input.

Windows Release CLI processes imported the approved C# fixture (5 documents, 40 symbols, 61 occurrences) and Rust fixture (3, 23, 47) into one local file. Both manifests matched on reopen. Rust sync returned unchanged. Tests cover publication rollback, historical reads, semantic reuse, competing writers, Unicode search and stdio MCP. No large-project performance or cloud replication claim.

## Workstation acceptance

- SPEC-02 accepted for the external C# fixture. [Generator and evidence](../indexing/ArtifactVerification.md)
  cover the Windows path fix, pinned artifact, independent positions, real
  database queries and stale, malformed and tampered inputs.
- SPEC-03 accepted for the specified MCP clients on Windows. [Codex and Inspector evidence](../benchmarks/CodexAcceptance.md)
  covers the eleven-tool trace, scoped responses and limitations. The
  read-only server is still dependent on an available database.
- [CI 50802135667](https://github.com/yovannyr/Tainosoft.CodeGraph/actions/runs/50802135667)
  passed all five jobs for 420c5b9. The original Windows baseline passed
  28 .NET tests, three C# fixture tests and ten Python tests. A repeat
  exposed a PostgreSQL schema migration / reader deadlock. The two
  database test classes now share one collection. Three consecutive runs
  passed, followed by 30 tests with both native path cases. Run migrations
  before serving traffic. This test isolation does not guarantee online DDL.
- SPEC-06 passed both Rust tests and all five exact artifact groups on
  Windows. SPEC-08 backup and restore on WSLC PostgreSQL 17 matched eight
  table counts and content digests including 750,499 occurrences.

- SPEC-07 measurement completed. All 24 sessions passed trace verification.
  Both arms answered 12/12 correctly. The [paired benchmark](../benchmarks/2026-12-21-results.md)
  recorded 28.71% higher total input with the graph. The 30% savings target
  was unmet in that profile. No exploration-only token counter was available.
- Release verification on Windows build 26300, PowerShell 7.7.0, Git 2.56.1,
  .NET SDK 11.0.100, PostgreSQL 17.12 via wslc-compose 0.5.0, Python 3.11.9,
  Node 22.23.4 and npm 10.9.9 passed with zero compiler warnings or errors,
  30 .NET tests including PostgreSQL, three C# fixture tests, eleven Python
  tests and two Rust 1.100.1 fixture tests. No production rollout was tested.

## Earlier milestones and superseded blockers

## SPEC-01 Foundation — accepted
.NET 11 solution, PostgreSQL schema/migrations, Docker Compose, CI on Linux/Windows/macOS and PostgreSQL integration.
- GitHub Actions runs 50677253374 and 50677407888 completed successfully on all platforms. Latest database job: 13 passed / 0 failed / 0 skipped, including migration, publish, rollback, queries, and compiler fixture.
- Evidence: https://github.com/yovannyr/Tainosoft.CodeGraph/actions/runs/50677407888.

## SPEC-02 C# SCIP Import — implemented, acceptance pending
Implemented binary protobuf import with metadata/root validation, path/symlink checks, C# filtering, content SHA-256, local-symbol scoping, overloaded symbol keys preserved, definitions vs references, typed and legacy ranges, relationship types and snapshot data. CLI commands register/import/status/symbols/references; CLI help tested.
- Latest local tests: 12 passed / 0 failed / 1 PostgreSQL test skipped locally. Includes constructed SCIP cases, UTF-8/UTF-16/UTF-32 range normalization and bounds checks, plus independent Roslyn compiler-derived SCIP fixture. Two separate C# compilations resolve both Calculator.Add overloads and verify their exact definition and cross-project reference spans, with CRLF and emoji. This is not a scip-dotnet compatibility test.
- Real three-project fixture builds; 2 fixture tests passed / 0 failed.
- Actual scip-dotnet tool acquisition was blocked by the security review after unexpected cloud metadata access; no external tool execution or alternative bypass attempted. Need a fresh compiler-generated SCIP artifact from a reviewed, trusted toolchain. Added offline verify-artifact CLI, fixture expectations for exact overload definitions and references, including Unicode; verifier tests cover mismatched and duplicate keys. Actual external tool acceptance remains open. See docs/indexing/ArtifactVerification.md.
- Current fingerprint covers source bytes at import, not Git or build config or proof that index and source match. Ranges normalize to UTF-16 and reject out-of-bounds positions or offsets splitting Unicode scalars.
- Security and correctness improvements remaining: CLI tracked-file allowlist and freshness manifest are implemented. Bounded artifact/source reads, semantic fact counts and composite index-key constraints added; 14 focused importer/verifier tests passed locally after hardening; full CI 50691403278 succeeded on all 5 jobs (27 database-job tests, 0 failed, 0 skipped). Exact external toolchain compatibility remains open.

## SPEC-03 MCP Server — implemented, acceptance pending
Owner explicitly approved parallel development while SPEC-02 external compatibility is open.
- Official ModelContextProtocol SDK 2.4.1 + Microsoft.Extensions.Hosting 11.0.0, local stdio host.
- Six read-only tools: list_repositories, index_status, find_symbols, get_definition, find_references, get_code_context.
- Explicit repository allowlist, immutable snapshot scoping, bounded result counts and code excerpts; SHA-256 verification before returning source. No shell, index writes, arbitrary file reads, or HTTP transport.
- Local .NET 11 build: 0 warnings / 0 errors. 15 tests passed, including a real subprocess MCP initialize/tools/list/tools/call test and stale/path denial tests; 1 PostgreSQL test skipped locally due socket restrictions.
- Database CI test extends snapshot isolation and all six MCP tools, including stale context. CI 50678488264 passed, including 16 database-job tests and all three OS jobs.
- Codex setup instructions in README. Actual Codex agent session on owner's machine remains unverified. Local Codex CLI 0.172.0-alpha.2 was signed in, and MCP built successfully (0 warnings/errors), but codex exec could not initialize its in-process client because the filesystem was read-only; no credential copying or workaround attempted. Full source freshness, cross-repository auth and race-proof file opening beyond trusted local OS context remain future work.

## SPEC-04 Refresh — accepted for full semantic regeneration plus incremental publication
- Git worktree manifest includes tracked source/config SHA-256, HEAD and per-root identity. Freshness diff detects additions, modifications and deletions. Compare-and-swap guards concurrent publication; failed imports preserve last good snapshot.
- Real Git-worktree test added for tracked changes, rename, config and untracked exclusions. Follow-up CI passed on Linux/macOS, Windows fixture cleanup hit read-only Git objects; cleanup corrected and CI 50689929416 passed on all platforms. Semantic fact buckets now reuse equal rows server-side and COPY changed buckets only, including changed reference binding in an unchanged source file, deletion and concurrent CAS. CI 50690681490 PostgreSQL: 24 passed / 0 failed / 0 skipped. CI 50691113299 additionally passed Linux, Windows, macOS and PostgreSQL including changed-path impact, CAS, and restore. Full semantic regeneration still required; immutable snapshots materialize rows, so storage deduplication is not claimed. No automatic compiler launch.

## SPEC-05 Impact — accepted for bounded static evidence
- Added five read-only MCP tools: get_implementations, get_callers, get_callees, analyze_impact and find_related_tests. Depth 1–3, max 20 hops, cycle detection and reason paths. Candidate tests are heuristic path matches, not coverage.
- CALLS traversal only accepts explicit CALLS edges. Opt-in Roslyn enrichment API and manifest-based CLI integration added: static invocation binding, exact source-range/hash matching, explicit compilation references and conditional symbols, project dependency order, manifest/reference hash identity. Compiler-derived overload fixture extended. CI 50689929416 passed for manifest integration. Added compiler-proven interface and override relationships with source-hash validation, multiple symbol keys and changed paths, bounded traversal and test candidates with reason edges. CI 50691113299 passed supported-platform and PostgreSQL tests. Actual user project compilation configuration, dynamic dispatch and coverage remain unverified. Empty call results are partial.

## SPEC-06 Rust — accepted on verified two-crate workspace
- Import .rs with explicit position encoding, preserve SCIP implementation relationships, add Cargo feature fixture and unit test for Unicode and trait relationship. Missing encoding fails closed.
- Rust ground-truth expectation manifest added (trait, struct, feature-enabled function reference); upstream explicit UTF-8 positions confirmed by source review. CI 50690681490 verified two-crate Cargo workspace with locked dependencies and all features: 2 Rust tests passed. Actual rust-analyzer 1.100.1 generated SCIP; three independently specified groups (trait, struct, run cross-crate reference and feature-gated reference) passed. Artifact SHA-256 1e0a09e73ce7face2a115acc05175abd8c10744581933224abd4dcfaf63613cc. Version pinned. Impl method exact definition verified. File-backed module uses whole-file definition (src/calc.rs, (0,0)–(5,0)) and matching reference in src/lib.rs; diagnostic CI 50691113299 confirmed actual positions, expectation corrected; CI 50691302348 rust-scip passed all five exact groups and two Cargo tests with the pinned Rust 1.100.1 toolchain. Rust CALLS unsupported.

## SPEC-07 Benchmark — harness implemented, empirical evaluation pending
- Paired JSONL protocol and Python aggregator; reports actual paired counts and missing tokens as null. Six local Python tests passed, including finite/integer metric validation, paired correctness regression and Codex CLI event parser. Added explicit read-only paired Codex runner capturing usage and traces, plus 10 VertexBPMN candidate tasks and 4 Rust smoke tasks. VertexBPMN public repository located; DRDJPro-Rust repository not discoverable from connected search. No live agent benchmark sessions run. These are not agent benchmark results. Need 10–20 actual tasks on VertexBPMN and Rust, matched sessions and recorded measurements.

## SPEC-08 Central server — transport and backup acceptance verified; production rollout pending
- ASP.NET Core .NET 11 with SDK Streamable HTTP in stateless mode, bearer auth, loopback only, request/rate limits, REST queries and same repo allowlist. One principal per process; no multi-tenant identity provider. Linux/proxy and backup instructions provided. Authentication unit test passes; added in-memory ASP.NET Core integration for actual MCP HTTP/REST request pipeline and cross-repo denial (no socket or network). CI 50690989858 and 50691113299 passed in-memory transport, cross-repository denial and PostgreSQL. Backup and restore of all 8 tables compared exact row counts and stable table digests in disposable CI database. Production proxy/TLS, actual host networking and external rollout not performed. No public deployment.

Combined local build: 0 warnings, 0 errors; 19 tests passed, 1 PostgreSQL test skipped locally; 2 Python tests passed. CI 50684487027 succeeded (Linux, Windows, macOS and PostgreSQL). Owner explicitly authorized sequential development of all remaining specs with no further routine confirmations.

## Historical next steps
1. Verify new CI for incremental storage, extended Rust artifact expectations, Roslyn interface/override and in-memory HTTP.
2. Complete open external-tool and Codex acceptance gates; do not mark specs accepted without evidence.
3. Complete external C# indexer acceptance, real Codex installation/session and representative paired agent benchmark; maintain Rust acceptance regression coverage. Production rollout remains environment-specific.

Public repository: https://github.com/yovannyr/Tainosoft.CodeGraph .

Open external acceptance issues: [SPEC-02 external SCIP](https://github.com/yovannyr/Tainosoft.CodeGraph/issues/1), [SPEC-03 Codex](https://github.com/yovannyr/Tainosoft.CodeGraph/issues/2), [SPEC-07 representative benchmark](https://github.com/yovannyr/Tainosoft.CodeGraph/issues/3).

Final code verification: [CI 50691403278](https://github.com/yovannyr/Tainosoft.CodeGraph/actions/runs/50691403278), all five jobs passed, including 27 .NET/PostgreSQL tests, six Python tests per OS, two Rust crate tests, five exact real Rust SCIP groups, and restore digest equality for eight PostgreSQL tables. Tested code commit 586eb5ca89afbd17fd25d0e1bc40ac16ab694aae. External acceptance issues remain open; no production deployment or real token savings are claimed.

### External acceptance follow-up
- SPEC-02: added artifact identity pins (analyzer, SHA-256 and Git commit), expectation hash, and independent expected cross-namespace definition/reference group. No actual scip-dotnet binary artifact located in upstream releases/workflow outputs; external generator remains unverified.
- SPEC-03: Codex CLI still failed initialization with read-only filesystem even with documented separate writable SQLite and log directories. Empty writable profile is unauthenticated. No credentials copied. Added offline validation of a real Codex JSONL trace requiring an unauthorized index_status response and a successful nonempty find_symbols response from an allowed snapshot; artificial unit traces are only verifier tests.
- SPEC-07: runner now records task/prompt/revision/snapshot manifest, trace hashes and fresh-session identities; strict offline validation enforces 10–20 paired tasks over both projects, actual trace metrics, tool usage and separate grading. No live agent measurements or real savings are claimed.

### Representative project discovery — 2026-12-21
The Rust repository is available at https://github.com/yovannyr/DrDJPro
(pinned 29e3a42ed4b6aec6674f4c29db6774a223414f87). Its Cargo manifest confirms
a Rust/Slint workspace. Source-reviewed representative catalog now contains
six VertexBPMN and six DrDJPro read-only tasks at pinned revisions. Ground
truth was independently read from the pinned source, kept private; preparation
script checks clean revisions and binds real graph snapshot IDs and measured
index costs. Ten Python tests passed locally. This resolves the repository
discovery/task-definition blocker, not live measurement. The last full code
CI 50692069473 passed all 5 jobs. Actual scip-dotnet binary artifact, Codex
runtime and paired measurements remain outstanding.
