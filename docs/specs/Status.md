# Verified status — 2026-12-20

## SPEC-01 Foundation — accepted
.NET 11 solution, PostgreSQL schema/migrations, Docker Compose, CI on Linux/Windows/macOS and PostgreSQL integration.
- GitHub Actions runs 50677253374 and 50677407888 completed successfully on all platforms. Latest database job: 13 passed / 0 failed / 0 skipped, including migration, publish, rollback, queries, and compiler fixture.
- Evidence: https://github.com/yovannyr/Tainossoft.CodeGraph/actions/runs/50677407888.

## SPEC-02 C# SCIP Import — implemented, acceptance pending
Implemented binary protobuf import with metadata/root validation, path/symlink checks, C# filtering, content SHA-256, local-symbol scoping, overloaded symbol keys preserved, definitions vs references, typed and legacy ranges, relationship types and snapshot data. CLI commands register/import/status/symbols/references; CLI help tested.
- Latest local tests: 12 passed / 0 failed / 1 PostgreSQL test skipped locally. Includes constructed SCIP cases, UTF-8/UTF-16/UTF-32 range normalization and bounds checks, plus independent Roslyn compiler-derived SCIP fixture. Two separate C# compilations resolve both Calculator.Add overloads and verify their exact definition and cross-project reference spans, with CRLF and emoji. This is not a scip-dotnet compatibility test.
- Real three-project fixture builds; 2 fixture tests passed / 0 failed.
- Actual scip-dotnet tool acquisition was blocked by the security review after unexpected cloud metadata access; no external tool execution or alternative bypass attempted. Need a fresh compiler-generated SCIP artifact from a reviewed, trusted toolchain, plus PostgreSQL integration and validation against ground truth.
- Current fingerprint covers source bytes at import, not Git or build config or proof that index and source match. Ranges normalize to UTF-16 and reject out-of-bounds positions or offsets splitting Unicode scalars.
- Security and correctness improvements remaining: Git tracked-file allowlist, streaming/limits for very large symbol values, exact freshness validation, broader range and malformed artifact coverage, and full external-indexer compatibility.

## SPEC-03 MCP Server — implemented, acceptance pending
Owner explicitly approved parallel development while SPEC-02 external compatibility is open.
- Official ModelContextProtocol SDK 2.4.1 + Microsoft.Extensions.Hosting 11.0.0, local stdio host.
- Six read-only tools: list_repositories, index_status, find_symbols, get_definition, find_references, get_code_context.
- Explicit repository allowlist, immutable snapshot scoping, bounded result counts and code excerpts; SHA-256 verification before returning source. No shell, index writes, arbitrary file reads, or HTTP transport.
- Local .NET 11 build: 0 warnings / 0 errors. 15 tests passed, including a real subprocess MCP initialize/tools/list/tools/call test and stale/path denial tests; 1 PostgreSQL test skipped locally due socket restrictions.
- Database CI test extends snapshot isolation and all six MCP tools, including stale context. New CI result pending.
- Codex setup instructions in README. Actual Codex agent session on owner's machine remains unverified. Full source freshness, cross-repository auth and race-proof file opening beyond trusted local OS context remain future work.

## Next steps
1. Verify complete CI for SPEC-03 and its database-backed MCP calls.
2. Complete SPEC-02 compatibility with reviewed external scip-dotnet toolchain; do not mark it complete without evidence.
3. Verify Codex installation on owner's machine; close SPEC-03 after acceptance, then implement SPEC-04 incremental refresh.

Public repository: https://github.com/yovannyr/Tainossoft.CodeGraph .
