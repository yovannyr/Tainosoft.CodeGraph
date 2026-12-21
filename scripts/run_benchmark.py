#!/usr/bin/env python3
"""Run explicitly approved, read-only paired Codex sessions; store raw observed events."""
import argparse
import hashlib
import json
import random
import subprocess
import time
from pathlib import Path

TOOL_TYPES = {"command_execution", "mcp_tool_call", "web_search"}

def parse_events(lines):
    usage = []
    calls = {}
    failed = False
    threads = []
    for line in lines:
        if not line.strip():
            continue
        event = json.loads(line)
        if event.get("type") == "thread.started":
            threads.append(event.get("thread_id"))
        if event.get("type") == "turn.completed":
            usage.append(event.get("usage", {}))
        if event.get("type") in ("turn.failed", "error"):
            failed = True
        item = event.get("item", {})
        if event.get("type") == "item.completed" and item.get("type") in TOOL_TYPES:
            if "id" not in item:
                raise ValueError("Tool event is missing its identity")
            calls[item["id"]] = item
    def tokens(key):
        values = [u.get(key) for u in usage]
        return sum(values) if values and all(type(v) is int and v >= 0 for v in values) else None
    graph_calls = sum(item.get("type") == "mcp_tool_call" and item.get("server") == "tainosoft-codegraph" for item in calls.values())
    successful_graph_calls = sum(item.get("type") == "mcp_tool_call" and item.get("server") == "tainosoft-codegraph"
                                 and item.get("status") == "completed" and not item.get("error") and isinstance(item.get("result"), dict)
                                 for item in calls.values())
    return {"thread_id": threads[0] if len(threads) == 1 and isinstance(threads[0], str) else None,
            "successful_graph_tool_calls": successful_graph_calls, "input_tokens": tokens("input_tokens"), "output_tokens": tokens("output_tokens"),
            "cached_input_tokens": tokens("cached_input_tokens"), "tool_calls": len(calls),
            "graph_tool_calls": graph_calls, "completed_turns": len(usage), "turn_failed": failed}

def clean_revision(repo):
    revision = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=repo, text=True).strip()
    if subprocess.check_output(["git", "status", "--porcelain", "--untracked-files=all"], cwd=repo, text=True).strip():
        raise ValueError("Benchmark requires a clean checkout: " + str(repo))
    return revision

def run(args):
    tasks = json.loads(Path(args.tasks).read_text(encoding="utf-8"))
    if not isinstance(tasks, list) or not 1 <= len(tasks) <= 20:
        raise ValueError("Supply 1–20 reviewed task definitions")
    if len({t["id"] for t in tasks}) != len(tasks):
        raise ValueError("Duplicate task ID")
    count = len(tasks)*args.repetitions*2
    if count > args.max_runs or count > 120 or args.repetitions < 1:
        raise ValueError("Requested number of sessions exceeds the explicit run budget")
    if not args.model or not args.settings_id:
        raise ValueError("Supply exact model and reviewed configuration identifier")
    text_host = getattr(args, "isolated_text_host", None)
    if text_host and not getattr(args, "prefetch_host", None):
        raise ValueError("Isolated search requires prefetch mode")
    if getattr(args, "prefetch_host", None):
        for task in tasks:
            if not task.get("question") or not task["prompt"].startswith(task["question"]) or not task.get("snapshot_id"):
                raise ValueError("Prefetch requires a pinned snapshot and the literal question at the start of the prompt")
    out = Path(args.output).resolve()
    out.mkdir(parents=True, exist_ok=False)
    version = subprocess.check_output([args.codex, "--version"], text=True).strip()
    settings = hashlib.sha256(json.dumps({"cli":version,"settings":args.settings_id,"model":args.model,"sandbox":"read-only"},sort_keys=True).encode()).hexdigest()
    (out/"manifest.json").write_text(json.dumps({"cli":version,"model":args.model,"settings":settings,"seed":args.seed,
        "repetitions":args.repetitions,"tasks":[{"id":t["id"],"revision":t["revision"],"project":t.get("project"),"repository_id":t.get("repository_id"),"snapshot_id":t.get("snapshot_id"),
          "prompt_sha256":hashlib.sha256(t["prompt"].encode()).hexdigest()} for t in tasks]},indent=2),encoding="utf-8")
    rng = random.Random(args.seed)
    for task in tasks:
        repo = Path(task["repo"]).resolve()
        if clean_revision(repo) != task["revision"]:
            raise ValueError("Revision mismatch: " + task["id"])
        for rep in range(1,args.repetitions+1):
            arms = ["baseline","graph"];rng.shuffle(arms)
            for arm in arms:
                if clean_revision(repo) != task["revision"]:
                    raise ValueError("Revision changed")
                prefix = out / f"{tasks.index(task):02d}-{rep}-{arm}"
                trace = prefix.with_suffix(".jsonl")
                err = prefix.with_suffix(".stderr")
                host = getattr(args, "prefetch_host", None)
                prompt = task["prompt"]
                interactive_graph = arm == "graph" and not host
                cmd = [args.codex,"exec","--json","--ephemeral","--sandbox","read-only",
                       "--model",args.model,"-c",'approval_policy="never"',
                       "-c",f"mcp_servers.tainosoft-codegraph.enabled={'true' if interactive_graph else 'false'}","-"]
                started = time.monotonic()
                if host:
                    import context_prompt
                    if text_host:
                        cmd = context_prompt.isolated_command(args.codex, args.model, text_host, repo)
                    if arm == "graph":
                        evidence = context_prompt.fetch(host, task["repository_id"], task["question"], task["snapshot_id"])
                        prefix.with_suffix(".evidence").write_text(json.dumps(evidence), encoding="utf-8")
                        prompt = context_prompt.augment(prompt, evidence)
                    prefix.with_suffix(".input").write_text(prompt, encoding="utf-8")
                with trace.open("w",encoding="utf-8") as stdout, err.open("w",encoding="utf-8") as stderr:
                    result = subprocess.run(cmd, cwd=repo, input=prompt, text=True, encoding="utf-8",
                                            stdout=stdout, stderr=stderr, timeout=args.timeout, check=False)
                elapsed = time.monotonic()-started
                if clean_revision(repo) != task["revision"]:
                    raise ValueError("Read-only benchmark checkout changed")
                observed = parse_events(trace.read_text(encoding="utf-8").splitlines())
                row = dict(task=task["id"],repetition=rep,model=args.model,settings=settings,revision=task["revision"],
                           arm=arm,correct=None,tests_passed=None,elapsed_seconds=elapsed,index_seconds=task.get("index_seconds") if arm=="graph" else 0,
                           exit_code=result.returncode,trace=trace.name,trace_sha256=hashlib.sha256(trace.read_bytes()).hexdigest(),**observed)
                with (out/"observed.jsonl").open("a",encoding="utf-8") as file:
                    file.write(json.dumps(row,allow_nan=False)+"\n")
    return out

if __name__ == "__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--tasks",required=True);parser.add_argument("--output",required=True)
    parser.add_argument("--model",required=True);parser.add_argument("--settings-id",required=True)
    parser.add_argument("--max-runs",type=int,required=True)
    parser.add_argument("--codex",default="codex");parser.add_argument("--repetitions",type=int,default=1)
    parser.add_argument("--seed",type=int,default=42);parser.add_argument("--timeout",type=int,default=600)
    parser.add_argument("--prefetch-host", type=Path, help="Preload source via a trusted CodeGraph.Mcp.dll before the graph turn")
    parser.add_argument("--isolated-text-host", type=Path, help="Use only this trusted Python search_source MCP server in both arms")
    print(run(parser.parse_args()))
