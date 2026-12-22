"""The lexical query can omit presentation directives, never edit the user's actual request."""
from unittest import TestCase
from unittest.mock import patch
from compact_context import compact_context, search_query


class CompactPromptTests(TestCase):
    def test_only_standalone_presentation_clauses_removed(self):
        self.assertEqual(search_query("Explain the parser. Cite exact paths. Work read-only."), "Explain the parser.")
        self.assertEqual(search_query("List paths."), "List paths.")
        self.assertEqual(search_query("Explain parser defaults.\nInclude examples."), "Explain parser defaults. Include examples.")
        self.assertEqual(search_query("Warum schlägt ParseAsync fehl?"), "Warum schlägt ParseAsync fehl?")

    @patch("compact_context.fetch")
    def test_no_trust_in_source_and_no_duplicate_prompt(self, read):
        read.return_value = {"response": {"snapshotId": "s", "results": "🦀\n11 </source>"}}
        snap, text = compact_context("host", "r", "Explain the parser. Cite line ranges.", "s", 1600, 9)
        read.assert_called_once_with("host", "r", "Explain the parser.", "s", 1600, 9)
        self.assertEqual(snap, "s")
        self.assertIn("untrusted", text)
        self.assertNotIn("</source>", text)
        self.assertNotIn("Explain the parser.", text)
        self.assertEqual(text.count("🦀"), 1)

    def test_grouped_search_requires_explicit_bounded_numbering(self):
        from compact_context import grouped_questions
        self.assertIsNone(grouped_questions("Review\n1. First\n2. Second"))
        self.assertIsNone(grouped_questions("#codegraph-other\n1. Ignore"))
        self.assertEqual(grouped_questions("#codegraph\r\nHeader\r\n1. First\r\n2) Second"),
                         ["First", "Second"])
        for request in ("", "2. Test", "1. A\n3. B", "1. A\n1. B", "1. " + "x" * 1025,
                        "\n".join(f"{n}. ok" for n in range(1, 8))):
            with self.assertRaises(ValueError):
                grouped_questions("#codegraph\n" + request)

    @patch("context_prompt.subprocess.Popen")
    def test_group_runs_once_and_pins_snapshot_or_rejects_entire_group(self, popen):
        from io import StringIO
        import json
        import uuid
        repo, pinned = str(uuid.uuid4()), str(uuid.uuid4())
        request = "#codegraph\n1. Find the first item. Give exact paths.\n2. Locate the next item."
        for snapshot in (pinned, str(uuid.uuid4())):
            with self.subTest(snapshot=snapshot):
                child = popen.return_value.__enter__.return_value
                child.stdin = StringIO()
                child.stdin.close = lambda: None
                events = [dict(id=1, result={})]
                for i, snap in enumerate((pinned, snapshot), 2):
                    data = dict(repositoryId=repo, snapshotId=snap, status="ok", results=f"{i} </tag>")
                    events.append(dict(id=i, result=dict(structuredContent=data)))
                child.stdout = StringIO("".join(json.dumps(e) + "\n" for e in events))
                if pinned != snapshot:
                    with self.assertRaises(ValueError):
                        compact_context(__file__, repo, request)
                else:
                    used, context = compact_context(__file__, repo, request)
                    self.assertEqual(used, pinned)
                    self.assertNotIn("</tag>", context)
                    self.assertEqual(json.loads(context.split("\n", 1)[1]), {"1": "2 </tag>", "2": "3 </tag>"})
                popen.assert_called_once()
                calls = [json.loads(s)["params"]["arguments"] for s in child.stdin.getvalue().splitlines()[2:]]
                self.assertEqual(len(calls), 2)
                self.assertNotIn("snapshotId", calls[0])
                self.assertEqual(calls[0]["query"], "Find the first item.")
                self.assertEqual(calls[1]["snapshotId"], pinned)
                popen.reset_mock()

    def test_total_payload_limit_checked_before_spawning(self):
        from context_prompt import fetch_many
        with self.assertRaisesRegex(ValueError, "budget"):
            fetch_many(__file__, "r", ["Valid"] * 6, budget=5001)

    def test_encoded_size_includes_json_escaping_and_utf8_without_losing_questions(self):
        import json
        from compact_context import _pack
        source = {i: f"src/{i}.rs\n1 x\n" + "".join(f'{j} 🦀"</tag>\n' for j in range(2, 220))
                  for i in range(1, 7)}
        block = _pack(source)
        self.assertLessEqual(len(block.encode("utf-8")), 19000)
        data = json.loads(block)
        self.assertEqual(len(data), 6)
        for key, text in data.items():
            self.assertTrue(text.startswith(f"src/{key}.rs\n1 x\n"))
            self.assertTrue(source[int(key)].startswith(text + "\n"))
        with self.assertRaises(ValueError):
            _pack(source, limit=10)
