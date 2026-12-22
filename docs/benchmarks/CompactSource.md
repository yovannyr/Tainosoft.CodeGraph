# Compact source retrieval

The existing `explore_code` tool has two independent, opt-in settings.
Set these on the read-only MCP host process. Neither setting changes the
database schema, the allowed projects, or how the snapshot is selected.

| Environment variable | Purpose |
|---|---|
| `TCG_SEARCH_CACHE_DIR` | Absolute path to an existing, private directory outside the source trees. |
| `TCG_COMPACT_SOURCE=1` | Rank C# and Rust declarations, guards and lexically related helpers. |

## Storage and trust

The cache **contains source code**. Use owner-only permissions for this
directory. Windows files inherit the directory ACL. The host checks the
location and rejects linked directories but the operator controls permissions.
Never put this directory under version control or in a shared sync folder.

With an empty cache the next lookup still has to read the worktree.
Warm it locally after publishing each index by making an ordinary authorized
`explore_code` request before serving time-sensitive prompts. A successful
scan can write one uncompressed file per repository. Its 16-byte snapshot
identifier and the order, lengths and SHA-256 digests of indexed documents
must all match before reuse. An obsolete or corrupt file triggers a fresh
scan. Concurrent readers can keep using the previous version while a new
file is prepared. Revoke access to the private cache and remove its contents
when retiring a project.

A scan is limited to 5,000 indexed documents, 4 MiB per file, 64 MiB total
and 1.5 million lines. A warm ranking pass reads the pack and verifies its
records. Compact retrieval may then open up to 12 selected files, limited
to another 24 MiB. It rechecks paths, lengths and hashes against the live
worktree before emitting any source lines. On a warm read, changes outside
the selected files need a separate CLI `freshness` check. For a full scan
of every file on every request, leave the cache variable unset.

## Prompt integration

Call `compact_context.compact_context(host, repo, prompt, snapshot)` from
a trusted client with `scripts` on its Python module path. Set the environment
on the child host as described above. The helper returns the selected
snapshot ID and a bounded evidence block. Pass this block once as
additional context and keep the original prompt intact. Only enable this
where sending excerpts to the configured model is permitted. An incomplete
or failed fetch should leave ordinary read-only exploration available.

This is lexical source ranking. It may show disjoint lines, omit declarations,
or select a same-named method in a different type. Qualified names and helper
matches do not prove call edges. Use exact symbol lookup or additional source
inspection for missing facts. The previous mode remains available by unsetting
`TCG_COMPACT_SOURCE`.

## Several questions for one checkout

A trusted prompt hook may pass a longer request to `compact_context` when
the first line is exactly `#codegraph`. Configure the caller to accept up to
7,168 characters for that explicit form. Normal single queries remain
limited to 1,024 characters. An example for a repository containing a parser
and a writer follows.

```text
#codegraph
Answer separately and cite source files and line numbers.

1. Where does the parser validate its input?
2. Which errors does the writer return on cancellation?
```

Number one to six questions consecutively, with each question starting on
its own line. Text before item 1 remains part of the original request but
does not contribute search terms. Each item must fit the normal query limit.
Choose at most 5,000 characters per search for a six-item request.

One host processes the searches sequentially under a shared deadline.
Every search after the first uses the same snapshot ID. A missing result or
a snapshot mismatch fails the group. The JSON source data for the hook is
limited to 19,000 UTF-8 bytes, including escapes. The helper trims trailing
lines from the largest sections as needed. The fixed instructions and the
outer hook envelope use additional space. Check the actual client delivery
before relying on the excerpts. Keep ordinary source reads available for
gaps. This mode does not silently combine separate prompts or change any
global Codex settings.

## Measurement

For each arm, compute uncached input as the observed input count minus
the observed cached input count. Pair only complete measurements, include
startup and failed retrieval attempts, and separate fresh threads from
conversations with follow-up questions. The benchmark reports missing
counters as unavailable and rejects cache counts above total input.
`all_projects_uncached_target_met` requires complete measurements, at
least 30% reduction in each project and no paired correctness regression.
Use independent answer review to check for omissions before drawing any
quality conclusions. Prices and quotas require separate evidence.
