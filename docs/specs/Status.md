# Verified status — 2026-12-20

## SPEC-01 Foundation — implemented, CI acceptance in progress
Created .NET 11 solution, separate domain/application/storage/import/CLI projects, PostgreSQL DDL and migrations, Docker Compose, CI on Linux/Windows/macOS, database integration test, architecture decisions and documentation.
- Verified on Debian: .NET SDK 11.0.100; restored pinned packages; complete build 0 errors, 0 warnings.
- PostgreSQL 17.12 initialization succeeded, but starting the local server was prevented by the execution environment (Unix socket creation: Operation not permitted). Integration test skipped; schema and transactional integration not yet runtime-verified. Docker Compose and hosted CI not run here.
- GitHub Actions run 50677253374: PostgreSQL test job logged 8 passed / 0 failed / 0 skipped (includes migration, publish, rollback, and queries). Linux and macOS jobs completed successfully. Full CI conclusion pending at update. See https://github.com/yovannyr/Tainossoft.CodeGraph/actions/runs/50677253374.

## SPEC-02 C# SCIP Import — implemented, acceptance pending
Implemented binary protobuf import with metadata/root validation, path/symlink checks, C# filtering, content SHA-256, local-symbol scoping, overloaded symbol keys preserved, definitions vs references, typed and legacy ranges, relationship types and snapshot data. CLI commands register/import/status/symbols/references; CLI help tested.
- Latest local tests: 12 passed / 0 failed / 1 PostgreSQL test skipped locally. Includes constructed SCIP cases, UTF-8/UTF-16/UTF-32 range normalization and bounds checks, plus independent Roslyn compiler-derived SCIP fixture. Two separate C# compilations resolve both Calculator.Add overloads and verify their exact definition and cross-project reference spans, with CRLF and emoji. This is not a scip-dotnet compatibility test.
- Real three-project fixture builds; 2 fixture tests passed / 0 failed.
- Actual scip-dotnet tool acquisition was blocked by the security review after unexpected cloud metadata access; no external tool execution or alternative bypass attempted. Need a fresh compiler-generated SCIP artifact from a reviewed, trusted toolchain, plus PostgreSQL integration and validation against ground truth.
- Current fingerprint covers source bytes at import, not Git or build config or proof that index and source match. Ranges normalize to UTF-16 and reject out-of-bounds positions or offsets splitting Unicode scalars.
- Security and correctness improvements remaining: Git tracked-file allowlist, streaming/limits for very large symbol values, exact freshness validation, broader range and malformed artifact coverage, and full external-indexer compatibility.

## Next steps
1. Verify the complete CI workflow for latest commit, including PostgreSQL integration.
2. Review external indexer, generate fresh SCIP for fixtures/dotnet; import and verify overload definitions and references, including Unicode ranges and CRLF.
3. Record evidence and finish SPEC-01/02 before starting SPEC-03 (MCP stdio).
4. Restore the full spec scope as written, including subsequent incremental indexing, impact analysis and Rust support.

Initial source import published, owner approved public visibility: https://github.com/yovannyr/Tainossoft.CodeGraph .
