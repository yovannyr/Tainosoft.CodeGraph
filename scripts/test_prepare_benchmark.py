import tempfile
import unittest
from pathlib import Path

from prepare_benchmark import CATALOG, prepare

V = "33225ee8ba0b699a7a4642e4043e19ac69f5b4ab"
R = "29e3a42ed4b6aec6674f4c29db6774a223414f87"


class PrepareTests(unittest.TestCase):
    def test_pinned_catalog_and_bindings(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            for name in ("VertexBPMN", "Rust"):
                (root/name).mkdir()
            bindings = {
                n: dict(repo=str(root/n), repository_id=f"00000000-0000-0000-0000-{i:012d}",
                        snapshot_id=f"00000000-0000-0000-0001-{i:012d}", index_seconds=1.5)
                for i,n in enumerate(("VertexBPMN","Rust"),1)
            }
            def revision(p):
                return V if p.name == "VertexBPMN" else R
            tasks = prepare(CATALOG, bindings, revision)
            self.assertEqual(12, len(tasks))
            self.assertEqual(6, sum(t["project"] == "Rust" for t in tasks))
            self.assertTrue(all(t["index_seconds"] == 1.5 for t in tasks))
            with self.assertRaisesRegex(ValueError, "pinned revision"):
                prepare(CATALOG, bindings, lambda p: "other")
            bindings["Rust"]["index_seconds"] = float("nan")
            with self.assertRaisesRegex(ValueError, "measured"):
                prepare(CATALOG, bindings, revision)
