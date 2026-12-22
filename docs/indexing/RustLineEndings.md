# Refreshing Rust snapshots after a checkout conversion

A Git checkout can change tracked Rust files from LF to CRLF or back.
The raw hashes change even when a newly generated rust-analyzer index
is byte-for-byte identical. The default refresh rejects that combination.

Regenerate the complete SCIP index with the approved toolchain and unchanged
configuration. Review the changed files with `tcg freshness --repo <id>`.
When only line endings changed, run this explicit verification.

```text
tcg sync --repo <id> --scip <newly-generated.scip> --verify-rust-line-endings
tcg freshness --repo <id>
```

For an unchanged artifact and a changed manifest, this option requires
the same rust-analyzer identity, the same tracked manifest paths and at
least one changed `.rs` file. All other tracked source and configuration
hashes in the manifest must match. Every changed file must contain valid
UTF-8 and uniform LF or CRLF endings. Both representations must fit the
4 MiB limit. The current raw digest must match the new manifest, and
reversing the line-ending conversion must reproduce the previous raw
digest. Mixed endings, missing files and content changes fail verification.

Import still validates source ranges and the before/after manifest.
Publication stores the new raw hashes and retains the concurrent snapshot
check. The option never runs an indexer or proves how the file was generated.
It cannot be combined with Roslyn enrichment.
