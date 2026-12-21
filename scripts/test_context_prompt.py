"""Guard preloaded source against stale content, accidental duplication and mismatched tasks."""
import hashlib
import json
from pathlib import Path
from types import SimpleNamespace
import tempfile
import unittest
from unittest.mock import patch

from context_prompt import augment
from run_benchmark import run
from verify_acceptance import verify_preload


class ContextPromptTests(unittest.TestCase):
    def setUp(self):
        self.question = "Find validation"
        self.prompt = self.question + " in this checkout"
        self.args = dict(repositoryId="r", snapshotId="s", query=self.question, maxChars=256)
        self.data = dict(repositoryId="r", snapshotId="s", results="lib.rs\n2 fn validation()", status="ok")
        self.evidence = dict(tool="explore_code", arguments=self.args, response=self.data)
        self.task = dict(repository_id="r", snapshot_id="s",
                         prompt_sha256=hashlib.sha256(self.prompt.encode()).hexdigest())

    def test_scoped_bounded_single_copy(self):
        text = augment(self.prompt, self.evidence)
        self.assertEqual(text.count("fn validation()"), 1)
        self.assertTrue(text.startswith(self.prompt))
        for change in (dict(status="partial"), dict(repositoryId="x"), dict(snapshotId="x"),
                       dict(results=""), dict(results="x"*257)):
            with self.assertRaises(ValueError):
                augment(self.prompt, dict(self.evidence, response=dict(self.data, **change)))

    def test_input_and_live_evidence_replay(self):
        with tempfile.TemporaryDirectory() as root:
            trace = Path(root)/"case.jsonl"
            prompt = trace.with_suffix(".input")
            prompt.write_text(self.prompt, encoding="utf-8")
            verify_preload(trace,self.task,"baseline","host")
            trace.with_suffix(".evidence").write_text(json.dumps(self.evidence), encoding="utf-8")
            with patch("context_prompt.fetch", return_value=self.evidence) as read:
                with self.assertRaisesRegex(ValueError, "Graph input"):
                    verify_preload(trace,self.task,"graph","host")
                prompt.write_text(augment(self.prompt,self.evidence), encoding="utf-8")
                verify_preload(trace,self.task,"graph","host")
                read.assert_called_with("host","r",self.question,"s")
                read.return_value = dict(self.evidence, response=dict(self.data, results="different"))
                with self.assertRaisesRegex(ValueError,"fresh read"):
                    verify_preload(trace,self.task,"graph","host")
            prompt.write_text(self.prompt+" altered", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "Task input"):
                verify_preload(trace,self.task,"baseline","host")

    def test_runner_passes_unicode_to_codex_once_in_utf8(self):
        with tempfile.TemporaryDirectory() as root:
            tasks = Path(root)/"tasks.json"
            tasks.write_text(json.dumps([dict(self.task, id="a", revision="abc", repo=root,
                                             question=self.question, prompt=self.prompt)]), encoding="utf-8")
            args = SimpleNamespace(tasks=tasks, repetitions=1, max_runs=2, seed=2, timeout=1,
                                   settings_id="test", model="model", output=Path(root)/"out",
                                   prefetch_host="host", isolated_text_host=__file__, codex="codex")
            self.data["results"] += " 🦀 測試"
            with patch("run_benchmark.clean_revision", return_value="abc"), \
                    patch("context_prompt.fetch", return_value=self.evidence), \
                    patch("subprocess.check_output", return_value="test"), \
                    patch("subprocess.run", return_value=SimpleNamespace(returncode=0)) as invoke:
                run(args)
            calls = invoke.call_args_list
            self.assertEqual(len(calls), 2)
            self.assertEqual(calls[0].args, calls[1].args)
            self.assertIn("--ignore-user-config", calls[0].args[0])
            self.assertCountEqual([c.kwargs["input"] for c in calls],
                                  [self.prompt, augment(self.prompt, self.evidence)])
            for call in calls:
                self.assertEqual(call.kwargs["encoding"], "utf-8")
