#!/usr/bin/env python3
"""Check external Codex evidence as data; never launch a model or execute its output."""
import argparse
import hashlib
import json
from pathlib import Path

from benchmark import report
from run_benchmark import parse_events

SERVER = "tainosoft-codegraph"


def read_trace(path):
    raw = path.read_bytes()
    lines = raw.decode("utf-8").splitlines()
    return raw, lines, [json.loads(line) for line in lines if line.strip()]


def tool_results(events):
    for event in events:
        item = event.get("item", {})
        if (event.get("type") == "item.completed" and item.get("type") == "mcp_tool_call"
                and item.get("server") == SERVER and item.get("status") == "completed"
                and not item.get("error")):
            result = item.get("result")
            if isinstance(result, dict):
                content = result.get("structured_content")
                if isinstance(content, dict):
                    yield item, content


def require(condition, message):
    if not condition:
        raise ValueError(message)


def verify_mcp(path, allowed_repo, denied_repo):
    require(allowed_repo != denied_repo, "Repository IDs must differ")
    raw, lines, events = read_trace(path)
    observed = parse_events(lines)
    require(observed["thread_id"] and observed["completed_turns"] == 1 and not observed["turn_failed"],
            "Expected one completed fresh Codex turn")
    denied = False
    successful = False
    for item, content in tool_results(events):
        args = item.get("arguments")
        if not isinstance(args, dict):
            continue
        repo = args.get("repositoryId")
        if (item.get("tool") == "index_status" and repo == denied_repo and content.get("repositoryId") == denied_repo
                and content.get("status") == "unauthorized"):
            denied = True
        if (item.get("tool") == "find_symbols" and repo == allowed_repo and content.get("repositoryId") == allowed_repo
                and content.get("status") == "ok" and content.get("snapshotId")
                and isinstance(content.get("results"), list) and bool(content["results"])):
            successful = True
    require(denied and successful, "Need both unauthorized index_status and successful snapshot-scoped find_symbols result")
    return {"trace_sha256": hashlib.sha256(raw).hexdigest(), "thread_id": observed["thread_id"],
            "passed": True, "warning": "Trace consistency only; independent provenance review required."}


def verify_benchmark(directory, graded_file):
    directory = Path(directory)
    manifest = json.loads((directory / "manifest.json").read_text(encoding="utf-8"))
    tasks = manifest["tasks"]
    require(10 <= len(tasks) <= 20, "Representative acceptance requires 10–20 tasks")
    by_id = {t["id"]: t for t in tasks}
    require(len(by_id) == len(tasks), "Duplicate task IDs")
    require({t.get("project") for t in tasks} == {"VertexBPMN", "Rust"}, "Both project categories required")
    repetitions = manifest["repetitions"]
    require(type(repetitions) is int and repetitions >= 1, "Invalid repetitions")
    expected = {(t, r, arm) for t in by_id for r in range(1, repetitions + 1) for arm in ("baseline", "graph")}
    rows = [json.loads(line) for line in Path(graded_file).read_text(encoding="utf-8").splitlines() if line.strip()]
    require(len(rows) == len(expected), "Wrong number of graded sessions")
    recorded = [json.loads(line) for line in (directory/"observed.jsonl").read_text(encoding="utf-8").splitlines() if line.strip()]
    originals = {(r["task"], r["repetition"], r["arm"]): r for r in recorded}
    require(len(originals) == len(recorded) == len(rows), "Raw observations missing or duplicated")
    threads, hashes = set(), set()
    for row in rows:
        key = (row["task"], row["repetition"], row["arm"])
        require(key in expected, "Unexpected or duplicate session")
        expected.remove(key)
        require(key in originals and {k:v for k,v in row.items() if k not in ("correct","tests_passed")}
                == {k:v for k,v in originals[key].items() if k not in ("correct","tests_passed")},
                "Grading modified raw observations")
        task = by_id[row["task"]]
        require(row["revision"] == task["revision"] and row["model"] == manifest["model"]
                and row["settings"] == manifest["settings"], "Manifest mismatch")
        require(row["exit_code"] == 0, "Session failed")
        trace = row["trace"]
        require(isinstance(trace, str) and Path(trace).name == trace and trace.endswith(".jsonl"),
                "Invalid trace filename")
        path = directory / trace
        require(not path.is_symlink() and path.resolve().parent == directory.resolve(), "Trace outside result directory")
        raw, lines, events = read_trace(path)
        digest = hashlib.sha256(raw).hexdigest()
        require(row["trace_sha256"] == digest and digest not in hashes, "Trace hash mismatch or reuse")
        hashes.add(digest)
        observed = parse_events(lines)
        require(all(row.get(k) == v for k, v in observed.items()), "Observed metrics differ from raw trace")
        thread = observed["thread_id"]
        require(thread and thread not in threads and observed["completed_turns"] == 1 and not observed["turn_failed"],
                "Failed, missing or reused Codex session")
        threads.add(thread)
        if row["arm"] == "baseline":
            require(observed["graph_tool_calls"] == 0, "Baseline used graph")
        else:
            require(task.get("repository_id") and task.get("snapshot_id"), "Task must pin graph snapshot")
            require(any(c.get("status") == "ok" and c.get("repositoryId") == task["repository_id"]
                        and c.get("snapshotId") == task["snapshot_id"] and c.get("results") is not None
                        for _, c in tool_results(events)), "Graph arm has no successful result for the pinned snapshot")
            require(row.get("index_seconds") is not None, "Missing measured indexing cost")
        require(row.get("elapsed_seconds") is not None, "Missing measured elapsed time")
    result = report(rows)
    result["total_input_reduction_target_met"] = (result["correctness_regression_pairs"] == 0
                            and result["metrics"]["input_tokens"]["paired_samples"] == result["pairs"]
                            and (result["metrics"]["input_tokens"]["reduction_percent"] or 0) >= 30)
    result["warning"] = ("Trace consistency only; trusted provenance, snapshot identity, independently graded correctness "
                         "and elapsed/index costs still require review. Input-token target is not a quota or exploration-only measure.")
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="command", required=True)
    mcp = sub.add_parser("mcp")
    mcp.add_argument("trace", type=Path)
    mcp.add_argument("--allowed-repo", required=True)
    mcp.add_argument("--denied-repo", required=True)
    bench = sub.add_parser("benchmark")
    bench.add_argument("directory", type=Path)
    bench.add_argument("graded_file", type=Path)
    args = parser.parse_args()
    if args.command == "mcp":
        result = verify_mcp(args.trace, args.allowed_repo, args.denied_repo)
    else:
        result = verify_benchmark(args.directory, args.graded_file)
    print(json.dumps(result, indent=2))
