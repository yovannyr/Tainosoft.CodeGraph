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
