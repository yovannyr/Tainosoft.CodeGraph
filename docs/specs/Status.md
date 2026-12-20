# Verified status — 2026-12-20

## SPEC-01 Foundation — implemented, acceptance pending
Created .NET 11 solution, separate domain/application/storage/import/CLI projects, PostgreSQL DDL and migrations, Docker Compose, CI on Linux/Windows/macOS, database integration test, architecture decisions and documentation.
- Verified on Debian: .NET SDK 11.0.100; restored pinned packages; complete build 0 errors, 0 warnings.
- PostgreSQL 17.12 initialization succeeded, but starting the local server was prevented by the execution environment (Unix socket creation: Operation not permitted). Integration test skipped; schema and transactional integration not yet runtime-verified. Docker Compose and hosted CI not run here.
- Acceptance requires a passing database integration test including migration and rollback and clean CI.

## SPEC-02 C# SCIP Import — implemented, acceptance pending
Implemented binary protobuf import with metadata/root validation, path/symlink checks, C# filtering, content SHA-256, local-symbol scoping, overloaded symbol keys preserved, definitions vs references, typed and legacy ranges, relationship types and snapshot data. CLI commands register/import/status/symbols/references; CLI help tested.
- Unit tests: 7 passed / 0 failed. Constructed SCIP test data includes overloaded identifiers, cross-file references, local symbol scoping, UTF-8/CRLF source and typed/legacy range decoding; it is not compiler-generated and does not prove complete range correctness.
- Real three-project fixture builds; 2 fixture tests passed / 0 failed.
- Actual scip-dotnet tool acquisition was blocked by the security review after unexpected cloud metadata access; no external tool execution or alternative bypass attempted. Need a fresh compiler-generated SCIP artifact from a reviewed, trusted toolchain, plus PostgreSQL integration and validation against ground truth.
- Current fingerprint covers source bytes at import, not Git or build config or proof that index and source match. Relative ranges retain the source index encoding; conversion to one normalized coordinate system and full bounds checking deferred.
- Security and correctness improvements remaining: Git tracked-file allowlist, streaming/limits for very large symbol values, exact freshness validation, comprehensive range validation, full integration suite and CI execution.

## Next steps
1. Run PostgreSQL in an isolated local Docker Compose setup and run the integration test with TCG_TEST_CONNECTION_STRING pointing at disposable test DB.
2. Review external indexer, generate fresh SCIP for fixtures/dotnet; import and verify overload definitions and references, including Unicode ranges and CRLF.
3. Record evidence and finish SPEC-01/02 before starting SPEC-03 (MCP stdio).
4. Restore the full spec scope as written, including subsequent incremental indexing, impact analysis and Rust support.

Initial source import prepared for the owner-approved public repository yovannyr/Tainossoft.CodeGraph. Remote CI results are pending.
