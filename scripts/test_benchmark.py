import unittest
from benchmark import report

class BenchmarkTests(unittest.TestCase):
    def test_pairs_and_missing_tokens(self):
        base=dict(task="fixture", repetition=1,model="example",settings="same",revision="sha",correct=True,tests_passed=True)
        result=report([dict(base,arm="baseline",tool_calls=10),dict(base,arm="graph",tool_calls=7)])
        self.assertEqual(30,result["metrics"]["tool_calls"]["reduction_percent"])
        self.assertIsNone(result["metrics"]["input_tokens"]["reduction_percent"])
        self.assertIsNone(result["quota_savings"])
    def test_unmatched(self):
        with self.assertRaises(ValueError):
            report([dict(task="a",repetition=1,model="x",settings="x",revision="a",arm="baseline",correct=True,tests_passed=True)])
