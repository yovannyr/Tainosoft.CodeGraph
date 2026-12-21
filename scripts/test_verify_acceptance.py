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
            with self.assertRaisesRegex(ValueError, "Missing fixture call"):
                verify_mcp(p, "allowed", "denied", "snap")
            with self.assertRaisesRegex(ValueError, "Unexpected repository or snapshot"):
                verify_mcp(p, "allowed", "denied", "other")
            leaked = call("denied", "unauthorized")
            leaked["result"]["structured_content"]["results"] = ["foreign data"]
            write_jsonl(p, trace("t", call("allowed","ok","snap"), leaked))
            with self.assertRaisesRegex(ValueError, "Denied response exposed data"):
                verify_mcp(p, "allowed", "denied", "snap")
            write_jsonl(p, trace("t", {"id":"a","type":"agent_message","text":"unauthorized and ok"}))
            with self.assertRaises(ValueError):
                verify_mcp(p,"allowed","denied")

    def test_full_fixture_checks_positions_budget_and_implementation(self):
        prefix = "scip-dotnet nuget . . Core/"
        keys = [prefix + "Calculator#Add().", prefix + "Calculator#Add(+1)."]
        items = [call("denied", "unauthorized")]

        def add(tool, results, **args):
            item = call("allowed", "ok", "snap")
            item.update(tool=tool, id=str(len(items)))
            item["arguments"].update(args)
            item["result"]["structured_content"]["results"] = results
            items.append(item)

        add("list_repositories", [{"id": "allowed", "current": {"snapshotId": "snap"}}])
        add("index_status", {"snapshotId": "snap"})
        add("find_symbols", [{"key": k} for k in keys])
        for line, col, key in [(4, 45, keys[0]), (5, 69, keys[1])]:
            for name, path, start, roles in [
                ("get_definition", "Core/Calculator.cs", 15 if line == 4 else 18, 1),
                ("find_references", "Consumer/Feature.cs", col, 0)
            ]:
                span = dict(startLine=line, endLine=line, startColumn=start, endColumn=start+3)
                add(name, [dict(path=path, range=span, roles=roles)], symbolKey=key)
        excerpt = dict(path="Core/Calculator.cs", text="int Add(")
        add("get_code_context", {"excerpts": [excerpt]}, symbolKey=keys[0], maxChars=500)
        implementation = dict(symbolKey=prefix + "Calculator#")
        add("get_implementations", [implementation], symbolKey=prefix + "ICalculator#")
        for tool in ("get_callers", "get_callees", "analyze_impact", "find_related_tests"):
            add(tool, [], symbolKey=keys[0])
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp)/"trace.jsonl"

            def verify():
                write_jsonl(path, trace("t", *items))
                return verify_mcp(path, "allowed", "denied", "snap")

            self.assertTrue(verify()["passed"])
            for obj, field, value, reason in [
                (span, "startColumn", 68, "position"),
                (excerpt, "text", "int Add(" + "🚀" * 247, "context"),
                (implementation, "symbolKey", "wrong", "implementation")
            ]:
                original = obj[field]
                obj[field] = value
                with self.assertRaisesRegex(ValueError, reason):
                    verify()
                obj[field] = original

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
                    if arm == "graph" and t["project"] == "Rust":
                        events[-1]["usage"]["input_tokens"] = 20
                    write_jsonl(p, events)
                    rows.append(dict(task=t["id"],revision="r",model="m",settings="s",repetition=1,arm=arm,
                                     exit_code=0,trace=filename,trace_sha256=hashlib.sha256(p.read_bytes()).hexdigest(),
                                     elapsed_seconds=1,index_seconds=1 if arm=="graph" else 0,
                                     correct=True,tests_passed=True,**parse_events(map(json.dumps,events))))
            write_jsonl(root/"observed.jsonl",[dict(r,correct=None,tests_passed=None) for r in rows])
            graded = root/"graded.jsonl"
            write_jsonl(graded, rows)
            result = verify_benchmark(root,graded)
            self.assertEqual(10,result["pairs"])
            self.assertTrue(result["total_input_reduction_target_met"])
            self.assertTrue(result["by_project"]["Rust"]["total_input_reduction_target_met"])
            self.assertFalse(result["by_project"]["VertexBPMN"]["total_input_reduction_target_met"])
            self.assertFalse(result["all_projects_target_met"])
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
