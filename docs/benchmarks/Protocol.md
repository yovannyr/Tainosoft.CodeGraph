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
No real agent benchmark has yet been run; the unit tests use artificial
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
supports read-only investigation tasks, not code-edit/build tasks. Actual
VertexBPMN and Rust coding-agent runs remain unmeasured.
