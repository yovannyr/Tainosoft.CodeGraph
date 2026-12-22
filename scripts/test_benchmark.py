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

    def test_invalid_nonfinite_and_noninteger_metrics(self):
        base=dict(task="fixture",repetition=1,model="example",settings="same",revision="sha",correct=True,tests_passed=True)
        for metric,value in [("elapsed_seconds",float("nan")),("input_tokens",2.5),("tool_calls",True)]:
            with self.subTest(metric=metric),self.assertRaises(ValueError):
                report([dict(base,arm="baseline",**{metric:value}),dict(base,arm="graph")])
    def test_regression_is_not_hidden_by_aggregate(self):
        base=dict(task="fixture",repetition=1,model="example",settings="same",revision="sha",correct=True,tests_passed=True)
        result=report([dict(base,arm="baseline",input_tokens=100),dict(base,arm="graph",correct=False,input_tokens=20)])
        self.assertEqual(1,result["correctness_regression_pairs"])
        self.assertEqual(0,result["paired_success"]["graph"])

    def test_uncached_input_requires_both_observed_counters(self):
        base = dict(task="a", repetition=1, model="x", settings="x", revision="a", correct=True, tests_passed=True)
        a = dict(base, arm="baseline", input_tokens=200, cached_input_tokens=100)
        b = dict(base, arm="graph", input_tokens=90, cached_input_tokens=20, uncached_input_tokens=1)
        self.assertEqual(report([a, b])["metrics"]["uncached_input_tokens"]["reduction_percent"], 30)
        for invalid in [True, -1, 200.1, 201]:
            with self.assertRaises(ValueError):
                report([dict(a, cached_input_tokens=invalid), b])
        for absent in ["input_tokens", "cached_input_tokens"]:
            result = report([dict(a, **{absent: None}), b])
            self.assertEqual(result["metrics"]["uncached_input_tokens"]["paired_samples"], 0)
