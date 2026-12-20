#!/usr/bin/env python3
"""Pair observed benchmark runs; never estimate missing token values."""
import argparse
import json
from statistics import mean

def report(rows):
    pairs = {}
    for row in rows:
        key = tuple(row[k] for k in ("task", "repetition", "model", "settings", "revision"))
        arm = row["arm"]
        if arm not in ("baseline", "graph") or arm in pairs.setdefault(key, {}):
            raise ValueError("Invalid or duplicate arm")
        for field in ("input_tokens", "output_tokens", "tool_calls", "elapsed_seconds", "index_seconds"):
            value = row.get(field)
            if value is not None and (isinstance(value, bool) or not isinstance(value, (int, float)) or value < 0):
                raise ValueError("Invalid metric: " + field)
        if not isinstance(row["correct"], bool) or not isinstance(row["tests_passed"], bool):
            raise ValueError("Correctness and test results must be boolean")
        pairs[key][arm] = row
    if not pairs or any(len(pair) != 2 for pair in pairs.values()):
        raise ValueError("Every task/repetition/configuration requires both arms")
    out = {"pairs": len(pairs), "metrics": {}, "correctness": {}, "quota_savings": None}
    for metric in ("input_tokens", "output_tokens", "tool_calls", "elapsed_seconds", "index_seconds"):
        available = [p for p in pairs.values() if all(p[a].get(metric) is not None for a in ("baseline", "graph"))]
        b = sum(p["baseline"][metric] for p in available)
        g = sum(p["graph"][metric] for p in available)
        out["metrics"][metric] = {"paired_samples": len(available), "baseline_total": b if available else None,
            "graph_total": g if available else None, "reduction_percent": (b-g)/b*100 if b else None}
    for arm in ("baseline", "graph"):
        out["correctness"][arm] = {"correct": sum(p[arm]["correct"] for p in pairs.values()),
                                   "tests_passed": sum(p[arm]["tests_passed"] for p in pairs.values())}
    return out

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("jsonl")
    args = parser.parse_args()
    with open(args.jsonl, encoding="utf-8") as f:
        print(json.dumps(report([json.loads(line) for line in f if line.strip()]), indent=2))
