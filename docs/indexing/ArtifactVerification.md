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
