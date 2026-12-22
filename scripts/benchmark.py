#!/usr/bin/env python3
"""Pair observed benchmark runs; never estimate missing token values."""
import argparse
import json
import math

def report(rows):
    pairs = {}
    for row in rows:
        for field in ("task", "model", "settings", "revision"):
            if not isinstance(row.get(field), str) or not row[field].strip():
                raise ValueError("Invalid pairing field: " + field)
        if type(row.get("repetition")) is not int or row["repetition"] < 1:
            raise ValueError("Repetition must be a positive integer")
        key = tuple(row[k] for k in ("task", "repetition", "model", "settings", "revision"))
        arm = row["arm"]
        if arm not in ("baseline", "graph") or arm in pairs.setdefault(key, {}):
            raise ValueError("Invalid or duplicate arm")
        for field in ("input_tokens", "cached_input_tokens", "output_tokens", "tool_calls", "elapsed_seconds", "index_seconds"):
            value = row.get(field)
            if value is not None and (isinstance(value, bool) or not isinstance(value, (int, float)) or value < 0 or not math.isfinite(value)
                                      or field in ("input_tokens", "cached_input_tokens", "output_tokens", "tool_calls") and type(value) is not int):
                raise ValueError("Invalid metric: " + field)
        if not isinstance(row["correct"], bool) or not isinstance(row["tests_passed"], bool):
            raise ValueError("Correctness and test results must be boolean")
        total, cached = row.get("input_tokens"), row.get("cached_input_tokens")
        if cached is not None and total is not None and cached > total:
            raise ValueError("Cached input exceeds total input")
        uncached = total - cached if total is not None and cached is not None else None
        pairs[key][arm] = dict(row, uncached_input_tokens=uncached)
    if not pairs or any(len(pair) != 2 for pair in pairs.values()):
        raise ValueError("Every task/repetition/configuration requires both arms")
    out = {"pairs": len(pairs), "metrics": {}, "correctness": {}, "quota_savings": None, "paired_success": {}, "correctness_regression_pairs": 0}
    for metric in ("input_tokens", "cached_input_tokens", "uncached_input_tokens", "output_tokens", "tool_calls", "elapsed_seconds", "index_seconds"):
        available = [p for p in pairs.values() if all(p[a].get(metric) is not None for a in ("baseline", "graph"))]
        b = sum(p["baseline"][metric] for p in available)
        g = sum(p["graph"][metric] for p in available)
        out["metrics"][metric] = {"paired_samples": len(available), "baseline_total": b if available else None,
            "graph_total": g if available else None, "reduction_percent": (b-g)/b*100 if b else None}
    for arm in ("baseline", "graph"):
        out["correctness"][arm] = {"correct": sum(p[arm]["correct"] for p in pairs.values()),
                                   "tests_passed": sum(p[arm]["tests_passed"] for p in pairs.values())}
    for arm in ("baseline", "graph"):
        out["paired_success"][arm] = sum(p[arm]["correct"] and p[arm]["tests_passed"] for p in pairs.values())
    out["correctness_regression_pairs"] = sum(
        p["baseline"]["correct"] and p["baseline"]["tests_passed"] and
        not (p["graph"]["correct"] and p["graph"]["tests_passed"]) for p in pairs.values())
    return out

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("jsonl")
    args = parser.parse_args()
    with open(args.jsonl, encoding="utf-8") as f:
        print(json.dumps(report([json.loads(line) for line in f if line.strip()]), indent=2))
