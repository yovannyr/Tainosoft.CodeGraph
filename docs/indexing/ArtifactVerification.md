# Verify an externally generated SCIP artifact (no database or compiler execution)

Use a reviewed, trusted toolchain outside the server to produce a SCIP artifact
for the exact registered Git worktree root. The CLI will not install or run
scip-dotnet or rust-analyzer.

```sh
dotnet run --project src/CodeGraph.Cli -- verify-artifact --path /trusted/git/worktree --scip /trusted/index.scip --expect /trusted/expected.json
```

The expectation JSON contains independently established groups of definition and
reference positions (zero-based UTF-16, half-open). Each group must resolve to
one common exact SCIP symbol key, and different groups must use different keys.
Review the expected coordinates independently; the verifier does not guess
overload identity from names. Exit 0 means declared facts match, 2 means a
declared fact failed, 1 means an invalid input or import error.
The output includes artifact hash, Git commit and manifest fingerprint.

Example expectations for the C# fixture: `fixtures/dotnet/expected-scip.json`.
These paths are relative to the fixture root when checked out as a standalone
Git worktree; for a repository-root artifact prefix every path with
`fixtures/dotnet/`. Generate the artifact from that same root.
The fixture checks the two Calculator.Add overloads, including a reference
after an emoji. This tests exact declared facts only, not completeness.
No external compatibility acceptance is claimed until a real tool-generated
artifact passes independent verification.

Rust fixture expectations: `fixtures/rust/expected-scip.json` require
the trait, struct and feature-gated call to resolve exactly. Generate from
the same reviewed Cargo configuration with feature `extra` enabled and
record its lockfile and tool version. The current upstream Rust indexer
explicitly uses UTF-8 positions (see its
[SCIP implementation](https://github.com/rust-lang/rust-analyzer/blob/master/crates/rust-analyzer/src/cli/scip.rs));
the importer converts those positions to UTF-16 before comparison.
These are expected facts, not a confirmed rust-analyzer test run.

For the pinned rust-analyzer 1.100.1, a file-backed module has its definition
range spanning the module source file, not the identifier at the parent
`mod` statement. CI 50691113299 captured the exact calc module definition:
src/calc.rs, UTF-16 (0,0)–(5,0), and its matching reference at src/lib.rs
(2,8)–(2,12). The expectation uses that actual protocol representation while
still requiring the two exact positions to resolve to one common symbol.

For external acceptance, pin the independently obtained expected analyzer
metadata (name and version as printed by TCG), artifact SHA-256, and full Git
commit with `--require-analyzer`, `--require-artifact-sha256` and
`--require-commit`. The output also binds the expectation JSON by SHA-256.
A mismatch fails verification. These pins do not authenticate the generator:
the operator must separately verify artifact provenance. The C# expectations
now also distinguish an identical Add signature in another namespace.

## Windows acceptance, 2026-12-21

Use a disposable Git root containing the contents of fixtures/dotnet plus
Directory.Build.props and Directory.Packages.props from the repository root.
Check in the sources with CRLF preserved. Keep generated outputs untracked.
The reviewed generator was sourcegraph/scip-dotnet at
70ef63e2d98d12b8ad85e265a0c68513c44f4ca1. In that separate checkout we
added a direct System.Text.Json 10.0.16 reference to ScipDotnet.csproj
because 10.0.14 triggered NU1903. No generator code changed. Restore with
NuGetAuditMode=all and warnings as errors succeeded. The upstream compiler
reported obsolete protobuf API use and nullable warnings on a clean build.
Build the net10.0 Release target and run dotnet with its scip-dotnet.dll
and the index subcommand from the fixture root. Review the project before
running it as the generator invokes MSBuild and restore.

With the built CLI and TCG_TEST_CONNECTION_STRING pointing at an isolated
PostgreSQL database, supply pins recorded at generation time. The checker
migrates twice, registers the fixture, writes snapshots and queries them.

~~~powershell
python scripts/check_external_fixture.py --cli $cliDll --root $fixtureRoot --artifact $artifact --analyzer "scip-dotnet 0.1.0-SNAPSHOT" --commit $commit --sha256 $hash
~~~

On Windows with SDK 11.0.100 and WSLC PostgreSQL 17 the fixture commit
5d79e376899d4b7060a1e209f7408ae49012ee36 produced artifact SHA-256
9ad660d86c5b48d296d35adee41736fdaa6d295706000df4c1d940979d96848f.
The artifact embeds the root, so hashes depend on the generation environment.
All three exact definition/reference pairs passed, including the emoji and
alternate namespace. The stored graph had 5 documents, 40 symbols and 61
occurrences including 36 non-definitions. Freshness matched and sync was
unchanged. Malformed protobuf and reusing the same artifact after a source
edit failed without replacing the snapshot. Appending a valid unknown field
failed SHA-256 verification. Check identity before importing untrusted files.

Windows scip-dotnet and rust-analyzer emit native path separators. The
importer now converts them before matching tracked Git paths. Both Rust
workspace tests and all five real rust-analyzer 1.100.1 fixture groups passed.
