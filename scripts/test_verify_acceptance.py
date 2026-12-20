"""Artificial events test rejection paths; never represent observed agent sessions."""
import hashlib
import json
import tempfile
import unittest
from pathlib import Path

from run_benchmark import parse_events
from verify_acceptance import verify_benchmark, verify_mcp


def trace(thread, *items):
    return [{"type": "thread.started", "thread_id": thread},
            *[{"type": "item.completed", "item": item} for item in items],
            {"type": "turn.completed", "usage": {"input_tokens": 100, "output_tokens": 10}}]


def call(repo, status, snapshot=None):
    return {"id": repo, "type": "mcp_tool_call", "server": "tainosoft-codegraph", "tool": "find_symbols" if snapshot else "index_status",
            "status": "completed", "arguments": {"repositoryId": repo}, "result": {"structured_content":
            {"status": status, "repositoryId": repo, "snapshotId": snapshot, "results": [{"symbolKey":"fixture"}] if snapshot else None}}}


def write_jsonl(path, events):
    path.write_text("".join(json.dumps(e)+"\n" for e in events), encoding="utf-8")


class AcceptanceTests(unittest.TestCase):
    def test_mcp_requires_real_tool_events_not_agent_claim(self):
        with tempfile.TemporaryDirectory() as tmp:
            p = Path(tmp)/"trace.jsonl"
            write_jsonl(p, trace("t", call("allowed","ok","snap"), call("denied","unauthorized")))
            self.assertTrue(verify_mcp(p,"allowed","denied")["passed"])
            write_jsonl(p, trace("t", {"id":"a","type":"agent_message","text":"unauthorized and ok"}))
            with self.assertRaises(ValueError):
                verify_mcp(p,"allowed","denied")

    def test_complete_pairs_and_tamper_detection(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            tasks = [{"id": str(i),"revision":"r","project":"VertexBPMN" if i < 5 else "Rust",
                      "repository_id":"allowed","snapshot_id":"snap"} for i in range(10)]
            (root/"manifest.json").write_text(json.dumps({"tasks":tasks,"model":"m","settings":"s","repetitions":1}))
            rows = []
            for t in tasks:
                for arm in ("baseline","graph"):
                    filename = t["id"]+"-"+arm+".jsonl"
                    p = root/filename
                    events = trace(filename, *([call("allowed","ok","snap")] if arm=="graph" else []))
                    write_jsonl(p, events)
                    rows.append(dict(task=t["id"],revision="r",model="m",settings="s",repetition=1,arm=arm,
                                     exit_code=0,trace=filename,trace_sha256=hashlib.sha256(p.read_bytes()).hexdigest(),
                                     elapsed_seconds=1,index_seconds=1 if arm=="graph" else 0,
                                     correct=True,tests_passed=True,**parse_events(map(json.dumps,events))))
            write_jsonl(root/"observed.jsonl",[dict(r,correct=None,tests_passed=None) for r in rows])
            graded = root/"graded.jsonl"
            write_jsonl(graded, rows)
            self.assertEqual(10,verify_benchmark(root,graded)["pairs"])
            rows[0]["elapsed_seconds"]=2
            write_jsonl(graded,rows)
            with self.assertRaisesRegex(ValueError,"Grading modified"):
                verify_benchmark(root,graded)
            rows[0]["elapsed_seconds"]=1
            write_jsonl(graded,rows)
            (root/rows[0]["trace"]).write_text("{}")
            with self.assertRaisesRegex(ValueError,"Trace hash mismatch"):
                verify_benchmark(root,graded)

    def test_mcp_rejects_failed_turn_and_wrong_repo(self):
        with tempfile.TemporaryDirectory() as tmp:
            p = Path(tmp)/"trace.jsonl"
            write_jsonl(p, trace("t",call("wrong","ok","snap"),call("denied","unauthorized")))
            with self.assertRaises(ValueError):
                verify_mcp(p,"allowed","denied")
            write_jsonl(p, trace("t",call("allowed","ok","snap"),call("denied","unauthorized"))+[{"type":"turn.failed"}])
            with self.assertRaises(ValueError):
                verify_mcp(p,"allowed","denied")
