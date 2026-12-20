#!/usr/bin/env python3
"""Bind a pinned task catalog to local reviewed checkouts and measured graph snapshots."""
import argparse
import json
import math
from pathlib import Path
from uuid import UUID

from run_benchmark import clean_revision

CATALOG = Path(__file__).resolve().parents[1] / "docs" / "benchmarks" / "RepresentativeTasks.json"


def prepare(catalog, bindings, revision_reader=clean_revision):
    tasks = json.loads(Path(catalog).read_text(encoding="utf-8"))
    if not 10 <= len(tasks) <= 20 or len({t["id"] for t in tasks}) != len(tasks):
        raise ValueError("Expected 10–20 unique catalog tasks")
    if set(t["project"] for t in tasks) != {"VertexBPMN", "Rust"}:
        raise ValueError("Both project categories required")
    ready = {}
    for project, b in bindings.items():
        root = Path(b["repo"]).resolve(strict=True)
        if not root.is_dir():
            raise ValueError("Checkout must be a directory")
        revision = revision_reader(root)
        repo = str(UUID(b["repository_id"]))
        snapshot = str(UUID(b["snapshot_id"]))
        cost = b["index_seconds"]
        if isinstance(cost, bool) or not isinstance(cost, (int, float)) or not math.isfinite(cost) or cost < 0:
            raise ValueError("Index cost must be measured and nonnegative")
        ready[project] = dict(repo=str(root), revision=revision, repository_id=repo, snapshot_id=snapshot, index_seconds=cost)
    if set(ready) != {"VertexBPMN", "Rust"} or len({b["repository_id"] for b in ready.values()}) != 2:
        raise ValueError("Distinct repository bindings required")
    result = []
    for task in tasks:
        binding = ready[task["project"]]
        if binding["revision"] != task["revision"]:
            raise ValueError(f"{task['project']} checkout does not match pinned revision")
        result.append(dict(task, **binding))
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bindings", required=True, help="Local JSON mapping of project category to checkout, repository ID, snapshot ID and measured index seconds.")
    parser.add_argument("--output", required=True)
    args = parser.parse_args()
    bindings = json.loads(Path(args.bindings).read_text(encoding="utf-8"))
    tasks = prepare(CATALOG, bindings)
    with Path(args.output).open("x", encoding="utf-8") as file:
        json.dump(tasks, file, indent=2, allow_nan=False)
        file.write("\n")
