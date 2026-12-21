# Paired coding-agent benchmark protocol (SPEC-07)

Pre-register 10–20 tasks in VertexBPMN and a Rust project: locate definitions,
trace dependencies, change a signature, identify tests, diagnose defects.
Use identical checkout revisions, model versions, settings, task wording,
and tool permissions; randomly alternate arms in fresh sessions. Baseline
uses normal search; graph arm can use MCP. Repeat where practical. Record
wall time, index costs, actual input/output token counts when reported,
tool calls, independently verified correctness and build/test outcomes.
Missing metrics must be null rather than estimated.

One JSONL row per observed run: task, repetition, model, settings (stable
configuration identifier), revision, arm ("baseline" or "graph"), correct,
tests_passed, input_tokens, output_tokens, tool_calls, elapsed_seconds,
index_seconds. Use python3 scripts/benchmark.py observed.jsonl. Compare
correctness before interpreting reductions. No quota savings are inferred.
See [the 24 real sessions](2026-12-21-results.md). Unit tests use artificial
numbers solely to validate aggregation.

## Codex runner

`scripts/run_benchmark.py` invokes fresh ephemeral read-only Codex sessions,
alternating paired arms with a seeded order and enabling CodeGraph only for the
graph arm. It uses the official CLI JSON event trace; no token estimates.
The operator must review the target checkout, Codex configuration and MCP
registration, supply the same exact model and configuration ID, and independently
verify the graph snapshot and task correctness. The runner refuses dirty or
mismatched checkouts and requires an explicit session budget. It does not execute
build scripts or verification commands on its own.

Task JSON is an array of objects with id, repo (local checkout path), revision
(exact Git SHA), prompt (same prompt for each arm), and optional measured
index_seconds. Example invocation:
```sh
python3 scripts/run_benchmark.py --tasks approved-tasks.json --output private-results --model YOUR_MODEL --settings-id REVIEWED_CONFIG --max-runs 40
```
The raw observations and traces are private; never commit them automatically.
Correct and tests_passed are intentionally null until independently reviewed.
Grade them, verify graph_tool_calls and successful exits, and only then use
benchmark.py on the graded JSONL. Tool calls count unique completed command,
MCP and web-search events; this is not a quota counter. The runner currently
supports read-only investigation tasks, not code-edit/build tasks.

## External acceptance checks

The runner now saves a manifest with the task prompt hashes, exact revisions,
project category, repository and snapshot IDs, model and settings identifier.
For representative acceptance label tasks `project` as `VertexBPMN` or
`Rust` and set `repository_id`, `snapshot_id` and measured `index_seconds`
for each graph arm. Grade into a separate JSONL file, changing only
`correct` and `tests_passed`. Keep source and answer keys private.

```sh
python3 scripts/verify_acceptance.py benchmark private-results graded.jsonl
```

This checks 10–20 distinct tasks covering both projects, every paired arm,
trace SHA-256, fresh thread IDs, successful turns, raw reported token counts,
no graph calls in baseline and a successful graph response from the pinned
snapshot. It rejects altered observed metrics. The input-token reduction
target uses **total reported input**, not separately measured exploration
tokens; it is not a quota estimate. Trace consistency does not prove that the
model, index, timestamps, or grading are authentic; review their provenance.

## Pinned representative projects (2026-12-21)

The earlier missing Rust repository was located under its actual name,
[DrDJPro](https://github.com/yovannyr/DrDJPro), and its Cargo manifest confirms Rust.
The source-reviewed catalog `RepresentativeTasks.json` contains six concrete
VertexBPMN tasks at 33225ee8ba0b699a7a4642e4043e19ac69f5b4ab and six
DrDJPro tasks at 29e3a42ed4b6aec6674f4c29db6774a223414f87. The independent
answer key is kept private to prevent benchmark leakage.

After indexing the exact reviewed checkouts, create a private bindings JSON
with keys VertexBPMN and Rust, each containing repo (absolute local checkout),
repository_id, snapshot_id (actual published UUIDs), and index_seconds
(actual measured duration). Verify snapshot freshness and identity on the host.

```sh
python3 scripts/prepare_benchmark.py --bindings private-bindings.json --output private-tasks.json
python3 scripts/run_benchmark.py --tasks private-tasks.json --output private-results --model YOUR_MODEL --settings-id REVIEWED_CONFIG --max-runs 24
python3 scripts/verify_acceptance.py benchmark private-results graded.jsonl
```

Preparation validates clean pinned checkouts and distinct repository IDs;
it does not launch a compiler or prove that the provided snapshot is authentic.
Reproducing the benchmark requires an authorized working Codex installation,
actual graph snapshots, runtime metrics and independent grading.

## Prefetch comparison

Use `--prefetch-host` on both the runner and verifier to test the
[preloaded profile](2026-12-21-preload.md). Each approved task includes
a literal `question` at the start of its common `prompt` and a pinned
`snapshot_id`. The graph arm appends evidence to that prompt.
Both arms disable interactive CodeGraph. The baseline uses text search.
Protect all local `.input`, `.evidence` and trace files as repository source.

```sh
python3 scripts/run_benchmark.py --tasks approved-tasks.json --output private-results --model YOUR_MODEL --settings-id REVIEWED_CONFIG --max-runs 24 --prefetch-host "$MCP_DLL" --isolated-text-host "$TEXT_HOST"
# After independent grading
python3 scripts/verify_acceptance.py benchmark private-results graded.jsonl --prefetch-host "$MCP_DLL"
```

The optional isolated profile starts a trusted Python stdio MCP server
with the checkout path as its only argument. Supply an approved read-only
`search_source` server. Codex ignores user configuration and uses low
reasoning effort. Keep the host version, data and settings fixed in both
arms. Without this option, review the user's normal Codex configuration
and baseline search permissions before starting. The verifier performs
live reads through the supplied trusted DLL and checks each saved prompt.
Inspect `all_projects_target_met`, per-project correctness and tool traces
before interpreting total input reductions. The runner executes pairs
sequentially. The workstation study used two workers across pairs.
